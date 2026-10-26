# 实现计划：点云加载支持二进制 PLY 解析

## 背景与根因（已通过读码确认）

- 实际生效的加载节点是 `LoadPointCloudNode`，位于 `src/Sz3D.Plugins.Algorithms/IO/DataIONodes.cs`，namespace `Sz3D.Plugins.Algorithms.IO`。它的 `LoadXyz` 只做文本解析（`File.ReadLines` → 按空格/逗号/制表符 `Split` → `float.TryParse` 前三列），对二进制 PLY 负载逐行断行后全部解析失败 → 0 点 → 视图空白。
- `assets/text-pointcloud.ply` 实测确认：`format binary_little_endian 1.0`，头 **261 字节**（`end_header\n` 结束于第 261 字节），`element vertex 5000000`，property 顺序 `float x / float y / float z / uchar red / uchar green / uchar blue`，每点 **15 字节**，负载 **75,000,000 字节**，总 75,000,261 字节。首顶点实测 `x≈0.78 y≈0.18 z≈0.031 r=83 g=217 b=169`，坐标在 X∈约[-1.9,1.9]、Y∈约[-1.1,1.1]、Z∈约[-0.05,0.05]。
- `PointCloud` 模型（`src/Sz3D.Core.Infrastructure/Models/DataModels.cs`）：`sealed class`，`float[] X/Y/Z { get; init; }`（默认 `[]`），`byte[]? R/G/B { get; init; }`，`float[]? NX/NY/NZ { get; init; }`，`int Count => X.Length`。
- `INodeExecutionContext`（`src/Sz3D.Core.Infrastructure/Contracts/INodeExecutionContext.cs`）：`GetInput<T>` / `SetOutput<T>` / `LogInfo/LogWarning/LogError` / `Progress` / `LiveFrameSink?` / `LivePointCloudSink?`。

## 关键设计决策

1. **测试项目需新建**：经确认 `tests/` 下只有 `Sz3D.Core.Infrastructure.Tests`、`Sz3D.Core.Operators.Tests`、`Sz3D.Plugins.Cameras.Tests`、`Sz3D.Presentation.WPF.Tests` 四个项目，**不存在** `Sz3D.Plugins.Algorithms.Tests`。需新建该项目并加入 `Sz3D.sln`。csproj 完全镜像 `Sz3D.Plugins.Cameras.Tests.csproj`（同样的包版本、`<Using Include="Xunit"/>`、`IsPackable=false`），ProjectReference 指向 `src/Sz3D.Plugins.Algorithms`。
   - 理由：遵循"测试文件放在对应测试项目、目录镜像源码"的规范，且 Algorithms 当前无测试项目。
2. **Trait/Category 约定**：代码库现无任何 `[Trait("Category", ...)]` 用法；按任务要求采用 xUnit 标准 `[Trait("Category", "Integration")]`，过滤命令用 `--filter "Category!=Integration"` / `"Category=Integration"`，与 build-and-test 规范一致。
3. **解析器用 `BinaryReader` + 预分配数组**：对 binary_little_endian，`BinaryReader.ReadSingle/ReadByte` 在 little-endian 主机（x64/ARM64 Windows 均小端）上直接等价于小端读取，无需手工字节序转换；预分配 `float[N]`/`byte[N]` 避免 `List.Add` 增长。遇 `binary_big_endian` 直接抛异常（不实现字节反转），符合任务范围。
   - 理由：简单、正确、满足 500 万点性能；big_endian 工业场景极少且任务未要求。
4. **路由策略**：`LoadPointCloudNode` 按扩展名优先、文件头魔数兜底——`.ply` 或文件以 `ply` 魔数开头 → `PlyPointCloudReader`；否则走现有 `LoadXyz`（保留不删）。

## 实现步骤

- [ ] 1. 新建 PLY 解析器类 `PlyPointCloudReader`。
      创建 `src/Sz3D.Plugins.Algorithms/IO/PlyPointCloudReader.cs`，namespace `Sz3D.Plugins.Algorithms.IO`，一个文件一个类。公共 API：`public static PointCloud Read(string path)` 与 `public static PointCloud Read(Stream stream)`（供单测用内存流，`Read(path)` 内部 `File.OpenRead` 后委托给流重载）。两者首行均 `ArgumentNullException.ThrowIfNull`。
      **头解析算法**：从流起始逐字节读取，按 `\n` 分行（每行去除末尾可选 `\r`），累计已消费字节数以精确定位 `end_header\n` 之后的负载起点（用户文件为第 261 字节）。首行须为 `ply`。解析 `format <fmt> <ver>`（支持 `ascii`、`binary_little_endian`；遇 `binary_big_endian` 抛 `NotSupportedException`，中文消息"暂不支持 binary_big_endian 格式的 PLY 文件"）；`element vertex <N>` 记录顶点数（当前只支持单 vertex element，遇到 vertex 之后的其它 element property 一并按字段跳过/忽略）；`property <type> <name>` 按声明顺序收集为字段列表（类型映射字节宽度：`char/uchar/int8/uint8`=1，`short/ushort/int16/uint16`=2，`int/uint/int32/uint32/float/float32`=4，`double/float64`=8；识别 `x/y/z` 为坐标、`red/green/blue`（含 `r/g/b` 别名）为颜色、`nx/ny/nz` 为法向量，其余如 `alpha/intensity` 记录字节宽度用于跳过）；`end_header` 结束头。
      **负载解析**：预分配 `float[N] xs/ys/zs`，若声明了颜色则 `byte[N] rs/gs/bs`，若声明法向量则 `float[N] nxs/nys/nzs`。
      - binary_little_endian：`BinaryReader` 按字段顺序逐顶点读取——坐标/法向量字段按其声明类型读取并转 `float`（`ReadSingle`/`ReadDouble`/整型按宽度），颜色字段按声明类型读取转 `byte`，不关心的 property 按其字节宽度 `BaseStream.Seek(width, Current)` 或 `ReadBytes(width)` 跳过，避免错位。
      - ascii：从负载起点起按行读取，每行按空白 `Split`，按 property 声明顺序逐 token 解析（`float.TryParse`/`byte` 解析，`CultureInfo.InvariantCulture`），忽略不关心字段的 token。
      **健壮性**：缺 `x/y/z` 任一 → 抛 `InvalidDataException`（"PLY 文件缺少 x/y/z 坐标属性"）；`format` 不支持 → `NotSupportedException`；binary 负载字节数与 `N×每点字节` 不符 → `InvalidDataException`（含期望/实际字节数中文说明）；无 `end_header` → `InvalidDataException`。构造并返回 `PointCloud`（`X/Y/Z` 必填，有颜色则填 `R/G/B` 否则 `null`，有法向量则填 `NX/NY/NZ`）。
      公共方法与类加 XML 文档注释（`<summary>/<param>/<returns>`），头解析与小端逐点解析加中文算法注释。
      Files: `src/Sz3D.Plugins.Algorithms/IO/PlyPointCloudReader.cs`
      Verify: `dotnet build src/Sz3D.Plugins.Algorithms/Sz3D.Plugins.Algorithms.csproj --nologo` 输出 0 错误（此步仅编译，测试在第 4 步）。

- [ ] 2. 改造 `LoadPointCloudNode` 路由到新解析器。
      修改 `src/Sz3D.Plugins.Algorithms/IO/DataIONodes.cs` 的 `ExecuteAsync`：保留现有文件存在性检查；新增路由——取 `Path.GetExtension(FilePath)` 小写，若为 `.ply` 则调 `PlyPointCloudReader.Read(FilePath)`，否则（`.xyz/.csv/其它`）调现有 `LoadXyz`（保留该私有方法不删）。可选增强：无扩展名时读取文件前 3~4 字节探测 `ply` 魔数再决定。解析后 `ctx.SetOutput("PointCloud", cloud)` 并 `ctx.LogInfo($"已加载点云 {Path.GetFileName(FilePath)}（{cloud.Count} 点）")`。保持输出端口 `new("PointCloud", typeof(PointCloud), PortDirection.Output)` 不变。更新 `[NodeType(... Description="读取 XYZ/CSV/PLY 点云文件，输出点云")]`。解析异常不空吞：沿用现有模式让异常冒泡（引擎会记录），或 `ctx.LogError` 后重抛。
      Files: `src/Sz3D.Plugins.Algorithms/IO/DataIONodes.cs`
      Verify: `dotnet build src/Sz3D.Plugins.Algorithms/Sz3D.Plugins.Algorithms.csproj --nologo` 输出 0 错误。

- [ ] 3. 新建测试项目 `Sz3D.Plugins.Algorithms.Tests` 并注册到解决方案。
      创建 `tests/Sz3D.Plugins.Algorithms.Tests/Sz3D.Plugins.Algorithms.Tests.csproj`，内容镜像 `tests/Sz3D.Plugins.Cameras.Tests/Sz3D.Plugins.Cameras.Tests.csproj`：`TargetFramework net10.0-windows`、`Nullable enable`、`ImplicitUsings enable`、`IsPackable=false`；PackageReference：`coverlet.collector 6.0.2`、`Microsoft.NET.Test.Sdk 17.12.0`、`xunit 2.9.2`、`xunit.runner.visualstudio 2.8.2`；`<Using Include="Xunit" />`；ProjectReference 指向 `..\..\src\Sz3D.Plugins.Algorithms\Sz3D.Plugins.Algorithms.csproj`。
      用 `dotnet sln d:\kiro\Sz3D\Sz3D.sln add tests/Sz3D.Plugins.Algorithms.Tests/Sz3D.Plugins.Algorithms.Tests.csproj` 加入解决方案（置于 tests 解决方案文件夹）。
      Files: `tests/Sz3D.Plugins.Algorithms.Tests/Sz3D.Plugins.Algorithms.Tests.csproj`、`Sz3D.sln`
      Verify: `dotnet build tests/Sz3D.Plugins.Algorithms.Tests/Sz3D.Plugins.Algorithms.Tests.csproj --nologo` 输出 0 错误（此时无测试文件，仅验证项目可编译并正确引用源项目）。

- [ ] 4. 编写 `PlyPointCloudReader` 单元测试（镜像源码目录 `IO/`）。
      创建 `tests/Sz3D.Plugins.Algorithms.Tests/IO/PlyPointCloudReaderTests.cs`，namespace `Sz3D.Plugins.Algorithms.Tests.IO`。用内存 `MemoryStream` 构造 PLY 字节（辅助方法：写 ASCII 头 + 追加二进制/文本负载）。用例清单：
      - `BinaryLittleEndian_WithRgb_ParsesHeaderAndPointsAndColors`：构造 2~3 点 binary_little_endian（x/y/z float + red/green/blue uchar），断言 `Count`、`X/Y/Z` 值（含容差）、`R/G/B` 非 null 且长度==顶点数、颜色值正确。
      - `Ascii_SmallSample_ParsesCoordinates`：`format ascii 1.0` 小样本，断言坐标正确、无 RGB 时 `R==null`。
      - `BinaryLittleEndian_ExtraProperties_NoFieldMisalignment`：property 顺序含额外字段两种布局——(a) `x/y/z/alpha(uchar)`，(b) `x/y/z/nx/ny/nz(float)/red/green/blue(uchar)`——断言坐标与颜色按偏移正确读出不错位，法向量正确填充。
      - `BigEndianFormat_Throws`：`binary_big_endian` → `Assert.Throws<NotSupportedException>`。
      - `MissingXyz_Throws`：property 只有 `red/green/blue` 无坐标 → `Assert.Throws<InvalidDataException>`。
      - `MissingEndHeader_Throws`：头无 `end_header` → `Assert.Throws<InvalidDataException>`。
      - （可选）`BinaryPayloadByteCountMismatch_Throws`：声明顶点数与实际负载字节不符 → `InvalidDataException`。
      Files: `tests/Sz3D.Plugins.Algorithms.Tests/IO/PlyPointCloudReaderTests.cs`
      Verify: `dotnet test tests/Sz3D.Plugins.Algorithms.Tests --filter "Category!=Integration"` 全部通过。

- [ ] 5. 编写集成测试（解析真实 500 万点资产文件）。
      在 `tests/Sz3D.Plugins.Algorithms.Tests/IO/` 新增集成测试类 `PlyPointCloudReaderIntegrationTests.cs`（或并入同目录单独文件），每个测试标 `[Trait("Category", "Integration")]`。用例：
      - `ParsesRealAssetFile_WhenPresent`：定位 `assets/text-pointcloud.ply`（从测试运行目录向上回溯仓库根，或用相对 `../../../../../assets/text-pointcloud.ply` 结合 `File.Exists` 探测）；**文件不存在则 `Assert.Skip`（xunit v2 用 `Skip.IfNot(File.Exists(path))` 或条件提前 return 并不失败）——绝不 Fail**。文件存在时：`var cloud = PlyPointCloudReader.Read(path)`，断言 `cloud.Count == 5_000_000`，`X/Y/Z.Length == 5_000_000`，X 值域约 [-1.9,1.9]、Y 约 [-1.1,1.1]、Z 约 [-0.05,0.05]（用 `Min/Max` 加合理容差），`R/G/B` 非 null 且长度 == 5_000_000。
      - （可选）`LoadPointCloudNode_LoadsRealPly_SetsOutput`：用镜像 `Camera2DConnectNodeTests` 的手写 `FakeContext : INodeExecutionContext`（实现 `SetOutput` 存字典、日志记列表、`GetInput` 抛 `NotSupportedException`、`LiveFrameSink/LivePointCloudSink` 返回 null、`Progress` 用 `new Progress<NodeProgress>(_=>{})`），`new LoadPointCloudNode { FilePath = assetPath }`，`await node.ExecuteAsync(ctx, CancellationToken.None)`，断言 `Outputs["PointCloud"]` 为 `PointCloud` 且 `Count==5_000_000`；文件不存在则 Skip。
      Files: `tests/Sz3D.Plugins.Algorithms.Tests/IO/PlyPointCloudReaderIntegrationTests.cs`
      Verify: `dotnet test tests/Sz3D.Plugins.Algorithms.Tests --filter "Category=Integration"`——资产文件存在时通过并断言 Count==5000000；不存在时该测试被跳过而非失败。

- [ ] 6. 全量构建与测试回归。
      确认解决方案整体可构建、新旧测试全绿。
      Files: 无（验证步）
      Verify:
      - `dotnet build Sz3D.sln --nologo` → 0 错误；
      - `dotnet test tests/Sz3D.Plugins.Algorithms.Tests --filter "Category!=Integration"` → 全绿；
      - `dotnet test tests/Sz3D.Plugins.Algorithms.Tests --filter "Category=Integration"` → 资产文件存在则通过、否则跳过。

## 构建 / 测试命令汇总

```powershell
# 还原 + 构建解决方案
dotnet restore Sz3D.sln
dotnet build Sz3D.sln --nologo

# 单测（排除集成）
dotnet test tests/Sz3D.Plugins.Algorithms.Tests --filter "Category!=Integration"

# 集成测试（解析真实 500 万点资产）
dotnet test tests/Sz3D.Plugins.Algorithms.Tests --filter "Category=Integration"

# 把新测试项目加入解决方案
dotnet sln Sz3D.sln add tests/Sz3D.Plugins.Algorithms.Tests/Sz3D.Plugins.Algorithms.Tests.csproj
```

## 不改动的范围（护栏）

- 不改 3D 渲染链路 / 归一化 / LOD。
- 不碰实时相机 `ILivePointCloudSink` 通道。
- 不改 `LoadNode`（`src/Sz3D.Core.Operators/Basic/LoadNode.cs` 的 TODO 桩）。
- 不修改 `tools/Generate-TextPointCloud.ps1`。
- 保留 `LoadPointCloudNode.LoadXyz` 文本解析路径不删。

## 已知缺口与假设

- 任务未要求 big_endian，故 `binary_big_endian` 仅抛异常不解析——若后续需要，可在 `ReadSingle` 后手工反转字节序扩展。
- 集成测试的坐标值域为经验容差（基于实测首顶点与脚本语义），若断言偏紧可放宽为"X 绝对值 < 2.0"等宽松边界，优先保证 `Count`、数组长度、RGB 非空这几条强断言。
- xUnit v2 无原生 `Assert.Skip`，采用社区惯用的条件跳过（`Skip.IfNot` 需 `Xunit.SkippableFact` 包，或用普通 `[Fact]` + 文件不存在时提前 `return` 不断言）——实现时若不引入额外包，用后者避免 Fail。
