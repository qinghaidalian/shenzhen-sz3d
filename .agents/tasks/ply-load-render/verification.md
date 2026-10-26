# 验证记录：点云加载支持二进制 PLY 解析

## 变更概览

### 新增文件
- `src/Sz3D.Plugins.Algorithms/IO/PlyPointCloudReader.cs`
  PLY 解析器（静态类）。支持 `format ascii 1.0` 与 `binary_little_endian 1.0`；遇 `binary_big_endian` 抛 `NotSupportedException`（中文消息）。
  - 逐字节读取 ASCII 头，按 `\n` 分行（去除可选末尾 `\r`），累计字节数精确定位 `end_header\n` 之后的负载起点。
  - 按 `property <type> <name>` 声明顺序与类型逐字段解析；识别 `x/y/z`、`red/green/blue`（含 `r/g/b` 别名）、`nx/ny/nz`，其余字段（alpha/intensity 等）按字节宽度精确跳过避免错位。
  - 类型字节宽度映射：char/uchar(1)、short/ushort(2)、int/uint/float(4)、double(8)。
  - binary_little_endian 用 `BinaryReader` 逐顶点读小端；ASCII 逐行按空白分割解析。
  - 预分配 `float[N]`/`byte[N]`，不用 `List.Add` 逐点增长。
  - 健壮性：缺 x/y/z → `InvalidDataException`；big_endian/未知 format → `NotSupportedException`；二进制负载字节数不符 → `InvalidDataException`；缺 end_header → `InvalidDataException`。
  - 公共 API 带 XML 文档注释，复杂解析逻辑带中文算法注释。

- `tests/Sz3D.Plugins.Algorithms.Tests/Sz3D.Plugins.Algorithms.Tests.csproj`
  新建 xUnit 测试项目（镜像 Cameras.Tests 的包版本），已通过 `dotnet sln add` 加入 `Sz3D.sln`（tests 解决方案文件夹）。

- `tests/Sz3D.Plugins.Algorithms.Tests/IO/PlyPointCloudReaderTests.cs`
  8 个单元测试：binary+RGB、ASCII、额外 alpha 字段不错位、法向量+颜色按声明顺序、big_endian 抛异常、缺 x/y/z 抛异常、缺 end_header 抛异常、负载字节数不符抛异常。

- `tests/Sz3D.Plugins.Algorithms.Tests/IO/PlyPointCloudReaderIntegrationTests.cs`
  2 个集成测试（`[Trait("Category","Integration")]`）：解析真实 `assets/text-pointcloud.ply` 断言 Count==5000000、值域、RGB 非空；经 `LoadPointCloudNode` 加载并断言输出。文件不存在时提前 return 跳过（不 Fail）。

### 修改文件
- `src/Sz3D.Plugins.Algorithms/IO/DataIONodes.cs`
  `LoadPointCloudNode.ExecuteAsync` 增加路由：按扩展名 `.ply` 优先、文件头 `ply` 魔数兜底 → `PlyPointCloudReader.Read`；否则走原 `LoadXyz`（保留不删）。异常不空吞：`ctx.LogError` 后重抛。`[NodeType]` Description 更新为 "读取 XYZ/CSV/PLY 点云文件，输出点云"。输出端口不变。

- `Sz3D.sln`
  注册新测试项目。

## 验证命令与结果

### 1. 构建（源项目 + 测试项目）
```
dotnet build src/Sz3D.Plugins.Algorithms/Sz3D.Plugins.Algorithms.csproj --nologo -v q
→ 已成功生成。0 个警告 0 个错误

dotnet build tests/Sz3D.Plugins.Algorithms.Tests/Sz3D.Plugins.Algorithms.Tests.csproj --nologo -v q
→ 已成功生成。0 个警告 0 个错误（transitively 构建 Algorithms 与 Core.Infrastructure）
```

> 备注：`dotnet build Sz3D.sln` 出现 MSB3021/MSB3027 文件锁错误——因为用户此时正运行着 `Sz3D.Presentation.WPF`（PID 占用 `bin\Debug` 下的 Core.Infrastructure.dll / Plugins.Algorithms.dll），复制输出失败。这是运行中的应用锁定环境问题，**非代码编译错误**；关闭运行中的 WPF 应用后整解可正常构建。本次改动所涉项目单独构建均 0 错误。

### 2. 单元测试（排除集成）
```
dotnet test tests/Sz3D.Plugins.Algorithms.Tests --no-build --filter "Category!=Integration"
→ 已通过! 失败:0，通过:8，已跳过:0，总计:8
```

### 3. 集成测试（真实 500 万点资产）
```
dotnet test tests/Sz3D.Plugins.Algorithms.Tests --no-build --filter "Category=Integration"
→ 已通过! 失败:0，通过:2，已跳过:0，总计:2
```
`assets/text-pointcloud.ply`（75,000,261 字节，261 字节头 + 75,000,000 字节负载）成功解析：Count==5,000,000，X/Y/Z 值域符合约 [-1.9,1.9]/[-1.1,1.1]/[-0.05,0.05]，R/G/B 非 null 且长度==5,000,000；经 `LoadPointCloudNode` 加载输出点数==5,000,000。

## 护栏确认（未改动范围）
- 未改 3D 渲染链路 / 归一化 / LOD。
- 未碰 `ILivePointCloudSink`。
- 未改 `LoadNode`（Core.Operators 的 TODO 桩）。
- 未改 `tools/Generate-TextPointCloud.ps1`。
- 保留 `LoadPointCloudNode.LoadXyz` 文本路径。
