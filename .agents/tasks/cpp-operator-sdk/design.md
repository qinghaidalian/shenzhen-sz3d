# C++ 算子 SDK 与统一参数面板 —— 需求与技术设计

> 任务：`cpp-operator-sdk`　分支：`feature-Dev`　版本：v4（v2 按第一轮评审 24 条意见修订；v3 按第二轮评审 13 条意见修订；v4 按第三轮评审 8 条意见修订，逐条回应见文末“评审意见回应（第三轮）”）
> 依据：已阅读 `NodeBase.cs`、`Contracts/INodePlugin.cs`、`Contracts/INodeExecutionContext.cs`、`Models/DataModels.cs`、`Models/ProjectDtos.cs`、`Plugins/PluginLoader.cs`、`Common/Result.cs`、`Execution/ExecutionEngine.cs`、`Graph/GraphModel.cs`、WPF 的 `NodeLibrary.cs`、`NodeEditorViewModel.cs`、`ParameterViewModel.cs`、`MainViewModel.cs`、`IFileDialogService.cs`/`FileDialogService.cs`、`ProjectSerializer.cs`、`ThemeManager.cs`、`App.xaml`、`MainWindow.xaml`（属性面板段 L508–561）、`Themes/Dark.xaml`（隐式样式）、`Image2DNodeRunner.cs`、`ImageProcessingNodes.cs`、`DataIONodes.cs`、各插件 csproj、`Directory.Build.props`、全部测试 csproj，以及 `docs/算子调用流程.md`、`docs/技术栈一览.md`、`.agents/tasks/rvs-architecture-assessment/report.md`。
> 本机已确认：CMake 4.4.0（`C:\Program Files\CMake\bin\cmake.exe`），支持 `Visual Studio 18 2026` 生成器。
> 受保护文件：`src/Sz3D.Presentation.WPF/MainWindow.xaml`（未提交改动在 L8、L325–329、L336–340，`git diff -U0` 下为 3 个 hunk，均不在属性面板段）、`src/Sz3D.Presentation.WPF/Views/AxisGizmo.cs`、`assets/text-pointcloud.ply`（后两者为**未跟踪**文件，用 SHA256 核验）。见 §D13。

---

# 第一部分：需求

## R1. 概要

用户希望：

1. 新增一个独立的 `Sz3D.*` 命名的 C++ 工程，专门用来写 C++ 算子；
2. C++ 算子的参数通过“自描述”映射到 WPF 算子控件的参数区（属性面板）；
3. 参数来源因此有两种：C# 算子的 `[NodeParameter]` 属性，和 C++ 算子自描述的参数。WPF 要同时支持这两种，并且用同一套编辑控件显示。

交付物：一个只有头文件的 C++ SDK（`Sz3D.Native.Sdk`），一个用 CMake 构建的示例 C++ 算子库（`Sz3D.Native.Algorithms`，4 个示例算子），一个 C# 桥接插件（`Sz3D.Plugins.Native`），用来加载 C++ DLL 并把其中的算子注册成普通节点。另外，WPF 属性面板改成由统一的参数描述符驱动，C# 参数和 C++ 参数走同一套编辑模板。

## R2. 功能需求

**FR-1 C++ SDK（头文件库）**
- FR-1.1 提供算子基类、注册宏和插件导出宏。算子作者只写算子类和一行注册宏，不需要手写任何 `extern "C"` 函数。
- FR-1.2 参数自描述包括：名称、显示名、类型（int / double / bool / string / enum / filePath）、默认值、最小值、最大值、步长、单位、枚举选项、说明、分组、文件过滤器。参数和成员变量绑定后，SDK 负责解析、校验、赋值。
- FR-1.3 提供数据类型：点云只读视图和可写输出缓冲（SOA 布局，与 C# `PointCloud` 一致），8 位图像只读视图和输出缓冲（GRAY8 / BGR8 / BGRA8），标量 double / int64 / bool / string。
- FR-1.4 提供稳定的 C ABI 导出层：自描述 JSON、创建、设参、执行、取输出、销毁、取最后错误、ABI 版本号。
- FR-1.5 C++ 异常不得跨越 ABI 边界。SDK 生成的导出按 D5 的逐导出表包装：会执行算子代码的导出由 try/catch 把异常转换成错误码加最后错误字符串；`sz3d_abi_version`、`sz3d_last_error` 为 `noexcept` 且不修改最后错误。
- FR-1.6 支持协作式取消：执行时把取消标志传给算子，算子可以查询或抛出“已取消”。

**FR-2 示例 C++ 算子库**
- FR-2.1 用 CMake 构建 x64 Debug / Release 两种配置，产物为 `Sz3D.Native.Algorithms.dll`。
- FR-2.2 包含 4 个算子，合起来覆盖全部 6 种参数类型和点云、图像两种端口类型：体素降采样、直通滤波、图像二值化、读取 XYZ 点云文件。
- FR-2.3 另有一个仅供测试的算子库 `Sz3D.Native.TestOperators.dll`（回显、抛异常、等待取消）。它不会被复制进应用的 `plugins/native`。

**FR-3 构建集成**
- FR-3.1 `dotnet build Sz3D.sln` 会自动调用 CMake 构建 C++ 库，并把 DLL（Debug 时连同 PDB）复制到 WPF 输出目录的 `plugins\native\`。`dotnet publish` 时同样会带上。
- FR-3.2 找不到 CMake 或 CMake 配置失败（例如没装 MSVC）时，只给出 MSBuild 警告并跳过，`dotnet build` 照常成功（退出码 0、错误数 0）。CMake 子进程输出中即使含有 `error MSBxxxx:` 这类规范格式行，也不得被记为 MSBuild 错误（D12）。设置 `/p:Sz3DSkipNativeBuild=true` 时也跳过。
- FR-3.3 工具链齐全但 C++ 编译失败时，默认报 MSBuild 错误，让 C++ 开发者能看到（原始 MSVC 错误可点击定位，外加一条 SZ3D003）。设置 `/p:Sz3DNativeBuildErrorsAsWarnings=true` 可以降级为警告：此时构建退出码为 0、错误数为 0。

**FR-4 C# 桥接（加载与执行）**
- FR-4.1 启动时扫描 `{AppContext.BaseDirectory}\plugins\native\Sz3D.Native.*.dll`，只扫顶层目录。逐个加载并校验 ABI 版本和描述符。
- FR-4.2 每个描述的算子都注册成普通算子：出现在算子列表里，可以拖到画布、连线、运行、保存、加载。TypeId 为 `"{pluginId}:{typeName}"`。
- FR-4.3 在后台线程执行原生调用（`Task.Run`），UI 不卡顿；节点输出写回现有的端口数据（图像为编码 `byte[]`，点云为 `PointCloud`），可以直接接入现有的 C# 算子，2D / 3D 视图也能直接显示。
- FR-4.4 任何一个原生 DLL 加载失败、描述符不合法或 ABI 不匹配，都只记日志（进日志面板）并跳过该 DLL，不影响启动，也不影响其他 DLL 和 C# 算子。
- FR-4.5 原生执行出错时，节点状态变成 Error，日志面板记一条带错误码和 C++ 错误信息的 error。这与现有 C# 节点失败时的行为一致。

**FR-5 统一参数描述与 WPF 显示**
- FR-5.1 在 Core 中新增统一的 `ParameterDescriptor` 和 `INodeParameterSource`。C# 节点通过反射适配器提供参数，原生节点通过描述符提供参数。
- FR-5.2 WPF 属性面板按 `ParameterViewModel.EditorKind` 选择编辑模板：文本框、带范围的数值（文本框加滑条）、复选框、下拉框（枚举）、文件路径（文本框加“…”浏览按钮）。两种来源用同一套模板。
- FR-5.3 C# 参数不回归：参数名、顺序、显示文本、可接受的输入、非法输入时的 warning 文案、持久化值都与现在一致（例外见 FR-5.6）。
- FR-5.4 C++ 参数被编辑后，先由 C# 按描述符预校验，存入节点的参数缓存；每次执行前，把变化过的值通过 `sz3d_set_param` 推送给原生实例。
- FR-5.5 C++ 参数和 C# 参数一样写进 `.sz3d` 的 `NodeDto.Parameters`（参数名 → 字符串值），加载后能正确还原。
- FR-5.6 C# 枚举参数（目前只有 `Camera2DConnectNode.Pattern`）从文本框改为下拉框，持久化值不变（枚举名）。这是统一编辑器带来的有意改动，见 §D9.4。

## R3. 非功能需求

- NFR-1 性能：输入点云零拷贝，直接固定（pin）托管数组后传指针；输出点云只做一次拷贝。对 300 万点的输出，桥接层的额外开销目标是 ≤ 50 ms（不含算法本身）。在集成测试里记录这个数据，但不做断言，避免测试不稳定。
- NFR-2 稳定性：原生代码里的 C++ 异常不会导致进程崩溃。访问冲突这类硬崩溃在进程内无法防护，属于已知风险，见 §D16。
- NFR-3 兼容性：`.sz3d` 格式不变，`FormatVersion` 仍是 `"1.0"`，已有工程文件不受影响。
- NFR-4 部署：C++ DLL 静态链接 CRT（`/MT`），不额外依赖 VC++ 运行库；只支持 x64。
- NFR-5 可访问性：新增的编辑控件都设置 `AutomationProperties.Name`，浏览按钮可以用键盘聚焦和触发。
- NFR-6 编码规范：遵循仓库 C# 规范（XML 注释、`Result<T>`、不空吞异常、一个文件一个类、MVVM）。C++ 部分使用 C++20、`/W4 /permissive- /utf-8 /EHsc`。

## R4. 验收标准

1. `dotnet build Sz3D.sln`（Debug）在装有 CMake 4.4 和 VS 18 C++ 工具的本机成功，并生成 `src\Sz3D.Presentation.WPF\bin\Debug\net10.0-windows\plugins\native\Sz3D.Native.Algorithms.dll` 和 `.pdb`。
2. `dotnet build Sz3D.sln /p:Sz3DSkipNativeBuild=true` 成功、不调用 CMake。如果 `artifacts\native\bin\Debug\` 下已有 DLL，照样复制。
3. `dotnet build Sz3D.sln /p:Sz3DCMakeExe=C:\nonexistent\cmake.exe` 成功（退出码 0、`0 个错误`），输出一条 `SZ3D001` 警告。
4. C++ 源码里人为加入编译错误时，`dotnet build` 失败，输出中同时有原始 MSVC 错误（如 `error C2065`，至少一条）和 `SZ3D003` 错误（恰好一次；依赖 D12 构建 `Exec` 的 `ContinueOnError="ErrorAndContinue"`）；加上 `/p:Sz3DNativeBuildErrorsAsWarnings=true` 后构建退出码为 0、错误数为 0，`SZ3D003` 以警告出现，MSVC 原始输出仍作为普通消息可见。
5. 启动应用后，算子列表出现分类“C++ 算子”，其中有 4 个算子：体素降采样 (C++)、直通滤波 (C++)、图像二值化 (C++)、读取 XYZ 点云 (C++)。日志面板有一条 info，内容以“C++ 算子库 sz3d.native.algorithms 1.0.0 已加载，算子数量=4”开头（`Contains` 匹配；完整文案见 D10.3）。
6. 选中“体素降采样 (C++)”节点后，属性面板显示：“体素尺寸 (mm)”为文本框加滑条，范围 0.001–10000，步长 0.5；“方法”为下拉框，选项 Centroid / First；“保留颜色”为复选框。悬停标签时显示参数说明和范围。
7. 选中“读取 XYZ 点云 (C++)”节点后，“文件路径”有“…”按钮，点击后弹出带过滤器的打开文件对话框，选中的路径会写回文本框。
8. “加载点云 → 体素降采样 (C++)”运行后 3D 视图显示降采样后的点云。对 10×10×10 的格点（间距 1）、体素尺寸 2 的输入，输出 125 点，每点是所在体素的质心（集成测试断言）。
9. “加载图片 → 图像二值化 (C++)”运行后 2D 视图显示二值图。输出 PNG 解码后是单通道图，像素值只有 0 和 MaxValue（集成测试断言）。
10. 在体素尺寸文本框里输入 `abc` 或 `0`（低于最小值）时，值保留原值，日志面板记 warning：“参数「VoxelDownsample.LeafSize」输入值「0」无法设置为 Double，已保留原值：超出范围 [0.001, 10000]”（min/max 按 Invariant `R` 格式化，与系统区域无关）。拖动滑条得到的值始终是 Step 的整数倍并落在范围内（例如步长 0.5 时为 5，不是 5.001）。
11. 保存含 C++ 节点的工程后，`.sz3d` 里节点 `TypeId` 为 `sz3d.native.algorithms:VoxelDownsample`，`Parameters` 包含 `LeafSize`、`Method`、`KeepColor`。重新加载后，属性面板的值与保存前一致，运行结果也一致。
12. 所有现有 C# 算子（例如高斯滤波的 `KernelSize`、加载图片的 `FilePath`、TCP 相机的 `SimMode`）在属性面板的标签、编辑控件类型（文本框或复选框）、顺序、取值、非法输入 warning 文案与改动前一致。`Camera2DConnectNode.Pattern` 显示为下拉框，选项为 4 个枚举名。现有测试全部通过。
13. 在 `plugins\native\` 放一个改名为 `Sz3D.Native.Bad.dll` 的文本文件，应用照常启动，日志面板有一条 error，说明该文件加载失败。其他 C++ 算子和 C# 算子都正常可用。
14. 测试算子 `Throw`（C++ 抛 `std::runtime_error("boom")`）执行时，节点变成 Error，日志里有 `执行失败: [SZ3D_E_EXECUTION_FAILED] boom`（状态名由 `NativeStatusNames.ToAbiName` 产生，见 D5），进程不崩溃。
15. 测试算子 `WaitForCancel` 在 `CancellationToken` 取消后 2 秒内返回，并抛 `OperationCanceledException`（集成测试断言）。
16. `sizeof(sz3d_value) == 88`，C 头文件里用 `SZ3D_STATIC_ASSERT`（C++ 为 `static_assert`，C 为 `_Static_assert`）检查，C# 侧用测试检查 `Unsafe.SizeOf<NativeValue>() == 88`，各字段偏移一致。
17. 在没有构建原生库的环境里，原生集成测试显示为 Skipped（原因：未构建 C++ 算子），不算失败。其余测试通过。
18. `Views/AxisGizmo.cs` 与 `assets/text-pointcloud.ply` 的 SHA256 与 D13 记录的基线值一致；`git diff -U0 src/Sz3D.Presentation.WPF/MainWindow.xaml` 中原有的 3 个新增块（`@@ -7,0 +8 @@`、`@@ -323,0 +325,5 @@`、`@@ -329,0 +336,5 @@`，它们都在属性面板之前，行号不会因本次改动而移动）逐字保留，除此之外唯一的差异是属性面板 `ItemsControl` 一块。

## R5. 不做的内容

- 原生 DLL 的热重载和卸载，“重新扫描插件”的入口。
- 进程外隔离执行（防护原生硬崩溃）。
- 让 `PluginLoader` / `ExecutionEngine` 接入 UI，以及修改 UI 线程执行模型。只在原生节点内部用 `Task.Run` 把计算挪到后台。
- 改动现有 C# 算子的 TypeId 规则（仍是 `{程序集名}:{类名}`）、给现有 C# 参数补元数据、改图像端口类型（仍是编码 `byte[]`）。
- 位姿（Pose）、列表、Mesh 这类原生端口类型（ABI 留有扩展空间，见 §D4.4）。
- 16 位图像或深度图输入，以及 C++ 侧的 OpenCV / PCL 依赖。
- 原生 SDK 打包成 NuGet 或 vcpkg 包；Linux 构建。
- 修复已有问题：C# double 参数按当前区域性 `ToString()`，de-DE 下会出现 `0,5`。（`RunCommand` 重入**不在**此列：原生节点的 `Task.Run` 让 UI 在执行期间可交互，重入因此变得可以实际触发，本次用 `MainViewModel._isRunning` 防护，见 D6“图级重入防护”。）`TcpCameraNode` 非模拟模式下在 `ConfigureAwait(false)` 之后于线程池调用 `ctx.SetOutput`，属于既有问题，本次不修；`_isRunning` 防护保证该期间不会有第二次运行并发访问 store。

## R6. 假设

- A1 “WPF 算子控件的参数位置”指右侧属性面板（`MainWindow.xaml` 中 `Editor.SelectedNode.Parameters` 的 `ItemsControl`）。画布上的节点控件目前不显示参数，本设计不在画布上增加参数编辑。
- A2 “后台执行引擎”指当前实际运行的 `NodeEditorViewModel.ExecuteAsync`。Core 里的 `ExecutionEngine` 未接入，不在本次范围（见 R5）。原生节点自己把计算放到线程池，以满足“后台执行”。
- A3 现有 C# 参数“完全一致”按 FR-5.3 理解：参数语义、输入行为、持久化值都不变。唯一的可见变化是枚举改为下拉框（FR-5.6）。
- A4 `NativeLibrary.Load(绝对路径)` 在 Windows 上使用 `LOAD_WITH_ALTERED_SEARCH_PATH`，因此与 DLL 同目录的依赖可以被解析。示例库没有第三方依赖，这一点在集成测试 §D15 中验证。

# 第二部分：技术设计

## D0. 概览

设计分为四层：

```
┌────────────── Sz3D.Presentation.WPF ──────────────┐
│ NodeLibrary ─(反射发现)→ IDynamicOperatorProvider  │
│ NodeEditorViewModel → ParameterViewModel(统一)    │
│ Views/Parameters/ParameterEditors.xaml + Selector │
└───────────────┬───────────────────────────────────┘
                │ INodeParameterSource / ParameterDescriptor (Core)
┌───────────────┴──────── Sz3D.Core.Infrastructure ─┐
│ Contracts: ParameterKind, ParameterDescriptor,     │
│   INodeParameterSource, IDynamicOperatorProvider    │
│ Parameters: ReflectionParameterSource,             │
│   NodeParameterSources, ParameterValueCodec        │
└───────────────┬───────────────────────────────────┘
┌───────────────┴──────── Sz3D.Plugins.Native (C#) ─┐
│ NativeOperatorProvider → NativePluginLibrary       │
│   (NativeLibrary + unmanaged 函数指针)              │
│ NativeOperatorNode : NodeBase, INodeParameterSource│
│ Marshalling: 点云 pin / 图像 OpenCvSharp 解码编码   │
└───────────────┬───────── C ABI (abi.h, v1) ────────┘
┌───────────────┴──────── Sz3D.Native.Algorithms.dll ┐
│ 由 Sz3D.Native.Sdk（头文件库）生成全部导出函数     │
│ VoxelDownsample / PassThroughFilter /              │
│ ImageThreshold / XyzFileReader                     │
└────────────────────────────────────────────────────┘
```

核心选择如下。

元数据用 JSON 自描述：一次性、低频，便于向前兼容，由 System.Text.Json 解析。数据面用定长 C 结构体传指针：高频、大数据，零拷贝。

参数值在 ABI 上一律用 UTF-8 字符串传递，与 `.sz3d` 现有的“字符串通道”（`NodeDto.Parameters: Dictionary<string,string>`）完全同构，持久化不需要任何新格式。

C# 侧新增统一的参数抽象 `INodeParameterSource`。C# 节点通过反射适配，原生节点自己实现。WPF 只认这个抽象。

## D1. 工程命名与目录布局（已定）

```
src/
  Sz3D.Native.Sdk/                       # C++ 头文件 SDK（CMake INTERFACE 库 sz3d::sdk）
    CMakeLists.txt
    cmake/Sz3DOperatorLibrary.cmake      # sz3d_add_operator_library() 辅助函数
    include/sz3d/abi.h                   # 纯 C ABI（唯一的跨语言契约）
    include/sz3d/sdk.hpp                 # 总头文件
    include/sz3d/status.hpp              # sz3d::Error / sz3d::Cancelled
    include/sz3d/types.hpp               # PointCloudView/Buffer, ImageView/Buffer, ImageFormat
    include/sz3d/param_spec.hpp          # ParamKind, ParamSpec 构建器
    include/sz3d/operator.hpp            # OperatorBase, Operator<D>, Spec<D>, ExecContext
    include/sz3d/registry.hpp            # Registry, SZ3D_REGISTER_OPERATOR
    include/sz3d/plugin.hpp              # SZ3D_DEFINE_PLUGIN（生成全部 extern "C" 导出）
    include/sz3d/utf8.hpp                # utf8_path() 等
    include/sz3d/detail/json_writer.hpp  # 内置最小 JSON 写出器（无第三方依赖）
    include/sz3d/detail/parse.hpp        # 与区域无关的数值解析（std::from_chars）
    tests/sdk_selftest.cpp               # CTest 自测（JSON 转义、解析、注册表）
  Sz3D.Native.Algorithms/                # 示例 C++ 算子库（CMake 顶层工程）
    CMakeLists.txt
    CMakePresets.json                    # x64-debug / x64-release（便于 VS“打开文件夹”）
    src/Plugin.cpp                       # SZ3D_DEFINE_PLUGIN(...)，全库唯一
    src/VoxelDownsample.hpp/.cpp
    src/PassThroughFilter.hpp/.cpp
    src/ImageThreshold.hpp/.cpp
    src/XyzFileReader.hpp/.cpp
    testops/TestOperators.cpp            # 生成 Sz3D.Native.TestOperators.dll（仅测试）
  Sz3D.Plugins.Native/                   # C# 桥接插件（net10.0-windows 类库）
    Sz3D.Plugins.Native.csproj
    build/Sz3D.Native.props              # 路径/开关属性（桥接与测试 csproj 共同导入）
    build/Sz3D.Native.targets            # CMake 构建与 DLL 复制目标（仅桥接 csproj 导入）
    NativeOperatorProvider.cs
    NativeOperatorNode.cs
    NativeOperatorException.cs
    NativeAbiConstants.cs
    Interop/NativeStatus.cs  NativeStatusNames.cs  NativeCallResult.cs
    Interop/NativeValueType.cs  NativeImageFormat.cs
    Interop/NativeValue.cs  NativePointCloud.cs  NativeImage.cs
    Interop/INativeOperatorLibrary.cs  NativePluginLibrary.cs  NativeOperatorHandle.cs
    Interop/Utf8Buffer.cs
    Descriptors/NativePluginDescriptorDto.cs  NativeOperatorDescriptorDto.cs
    Descriptors/NativePortDescriptorDto.cs  NativeParameterDescriptorDto.cs
    Descriptors/NativeOperatorType.cs        # 校验后的运行时类型信息
    Descriptors/NativeDescriptorParser.cs
    Marshalling/NativeImageCodec.cs  NativeInputMarshaller.cs  NativeOutputReader.cs
    Marshalling/PinnedInputs.cs
tests/
  Sz3D.Plugins.Native.Tests/             # 新 xUnit 项目（镜像 src 结构）
    NativeFactAttribute.cs               # DLL 不存在时 Skip（D15）
  Sz3D.Presentation.WPF.Tests/
    NativeFactAttribute.cs               # 同名同实现的独立副本（两个测试项目互不引用，副本约 20 行，不值得为此建共享项目）
    StaTestHelper.cs                     # 在专用 STA 线程上运行委托并回传异常（D15）
artifacts/native/                        # CMake 构建目录与产物（加入 .gitignore）
```

命名理由如下。

`Sz3D.Native.*` 表示原生 C++ 部分，`Sz3D.Plugins.Native` 沿用现有 `Sz3D.Plugins.*` 前缀，这样 `NodeLibrary.ScanPlugins` 现有的 `Sz3D.Plugins.*.dll` 加载规则可以直接加载它，不需要额外改动。

原生 DLL 的命名约定是 `Sz3D.Native.*.dll`。桥接只加载匹配这个模式的文件，原因是同目录里可能放着 C++ 算子的第三方依赖（例如以后的 `opencv_world*.dll`），不应该为了探测而逐个加载这些依赖 DLL（加载会执行它们的 DllMain）。

C# 桥接放在新项目而不是现有插件项目里，有三个原因：插件之间互不引用是现有约定；桥接依赖 OpenCvSharp 和 unsafe 互操作，独立出来职责更清楚；将来做 ALC 隔离时，它也是一个独立的单元。

## D2. C ABI（`include/sz3d/abi.h`，ABI 版本 1）

纯 C 头文件，`extern "C"`，x64 默认调用约定。导出符号由 `SZ3D_EXPORT` 定义（`__declspec(dllexport)`）。这是 C++ 与 C# 之间唯一的契约。

### D2.1 值类型

```c
#define SZ3D_ABI_VERSION 1u

typedef enum sz3d_status {           /* int32_t */
  SZ3D_OK = 0,
  SZ3D_E_INVALID_ARGUMENT = 1,       /* 空指针、索引越界、input_count 不符 */
  SZ3D_E_UNKNOWN_TYPE = 2,           /* sz3d_create 的 type_name 未注册 */
  SZ3D_E_UNKNOWN_PARAM = 3,
  SZ3D_E_INVALID_PARAM_VALUE = 4,    /* 解析失败 / 越界 / 非法枚举 / 参数间约束不满足 */
  SZ3D_E_MISSING_INPUT = 5,
  SZ3D_E_INPUT_TYPE_MISMATCH = 6,
  SZ3D_E_CANCELLED = 7,
  SZ3D_E_EXECUTION_FAILED = 8,       /* 算子逻辑错误、std::exception */
  SZ3D_E_OUT_OF_MEMORY = 9,          /* std::bad_alloc */
  SZ3D_E_INTERNAL = 10               /* catch(...) 未知异常 / SDK 内部错误 */
} sz3d_status;

typedef enum sz3d_value_type {       /* int32_t */
  SZ3D_VALUE_NONE = 0, SZ3D_VALUE_POINT_CLOUD = 1, SZ3D_VALUE_IMAGE = 2,
  SZ3D_VALUE_DOUBLE = 3, SZ3D_VALUE_INT = 4, SZ3D_VALUE_BOOL = 5, SZ3D_VALUE_STRING = 6
} sz3d_value_type;

typedef enum sz3d_image_format { SZ3D_IMAGE_GRAY8 = 1, SZ3D_IMAGE_BGR8 = 2, SZ3D_IMAGE_BGRA8 = 3 } sz3d_image_format;

typedef struct sz3d_point_cloud {    /* SOA，与 C# PointCloud 一一对应；80 字节 */
  int64_t count;
  const float* x; const float* y; const float* z;           /* 必需 */
  const uint8_t* r; const uint8_t* g; const uint8_t* b;     /* 可选：三者同时为空或同时非空 */
  const float* nx; const float* ny; const float* nz;        /* 可选：三者同时为空或同时非空 */
} sz3d_point_cloud;

typedef struct sz3d_image {          /* 24 字节 */
  int32_t width; int32_t height;
  int32_t stride_bytes;              /* >= width * channels */
  int32_t format;                    /* sz3d_image_format */
  const uint8_t* data;
} sz3d_image;

typedef struct sz3d_value {          /* 88 字节，union 偏移 8 */
  int32_t type;                      /* sz3d_value_type */
  int32_t reserved;                  /* 必须为 0 */
  union {
    sz3d_point_cloud cloud; sz3d_image image;
    double f64; int64_t i64; int32_t boolean; const char* str;   /* str: UTF-8，以 NUL 结尾 */
  } u;
} sz3d_value;

typedef struct sz3d_operator sz3d_operator;  /* 不透明句柄 */
```

`abi.h` 末尾定义并使用一个兼容 C/C++ 的断言宏，检查 `sizeof(sz3d_point_cloud)==80`、`sizeof(sz3d_image)==24`、`sizeof(sz3d_value)==88`、`offsetof(sz3d_value,u)==8`：

```c
#ifdef __cplusplus
#  define SZ3D_STATIC_ASSERT(cond, msg) static_assert(cond, msg)
#else
#  define SZ3D_STATIC_ASSERT(cond, msg) _Static_assert(cond, msg)   /* C11；MSVC 需 /std:c11 及以上 */
#endif
```

`offsetof` 需要 `<stddef.h>`，`abi.h` 自行包含 `<stdint.h>` 与 `<stddef.h>`。SDK 自测（`sdk_selftest.cpp`）在 C++ 下编译时会触发这些断言；仓库内没有 C 编译单元，C 分支只为第三方 C 作者保留。

### D2.2 导出函数

```c
SZ3D_EXPORT uint32_t    sz3d_abi_version(void);
SZ3D_EXPORT const char* sz3d_describe(void);                     /* 失败返回 NULL，并设置 last_error */
SZ3D_EXPORT const char* sz3d_last_error(void);                   /* 永不为 NULL，无错误时为 ""；只读，不清空 last_error（D5） */
SZ3D_EXPORT int32_t     sz3d_create(const char* type_name, sz3d_operator** out_op);
SZ3D_EXPORT void        sz3d_destroy(sz3d_operator* op);          /* 接受 NULL */
SZ3D_EXPORT int32_t     sz3d_set_param(sz3d_operator* op, const char* name, const char* value);
SZ3D_EXPORT int32_t     sz3d_execute(sz3d_operator* op, const sz3d_value* inputs, int32_t input_count,
                                     const int32_t* cancel_flag);   /* cancel_flag 可为 NULL */
SZ3D_EXPORT int32_t     sz3d_get_output(sz3d_operator* op, int32_t index, sz3d_value* out_value);
```

- `inputs[i]` 按描述符里 `inputs` 的声明顺序排列，`input_count` 必须等于声明的输入数，否则返回 `SZ3D_E_INVALID_ARGUMENT`。可选输入未连线时，对应项为 `SZ3D_VALUE_NONE`。
- `input_count == 0` 时 `inputs` 可以为 NULL（C# 对空 span 做 `fixed` 得到的就是空指针）；SDK 在这种情况下不得解引用 `inputs`。`input_count > 0` 而 `inputs == NULL` 返回 `SZ3D_E_INVALID_ARGUMENT`。
- `cancel_flag`：宿主写入、DLL 只读的 4 字节对齐 `int32_t`，非 0 表示已请求取消。不使用 `volatile`：跨线程可见性由双方的原子操作保证（宿主 `Volatile.Write`，SDK `std::atomic_ref<int32_t>` acquire 读，见 D6）。ABI v1 尚未发布，可以直接定为此签名。
- `sz3d_get_output` 的 `index` 按描述符里 `outputs` 的顺序。算子本次没有产出某个输出时，返回 `SZ3D_OK`，`type = SZ3D_VALUE_NONE`。宿主把 NONE 映射为 `null` 并**照样写入**该输出端口（覆盖同名输入键，见 D10.2 第 4 步）。
- 参数值字符串格式（与区域设置无关）：int 为十进制整数；double 为 `R` 往返格式（接受科学计数法）；bool 为 `True` / `False`（SDK 不区分大小写，也接受 `1` / `0`）；enum 为选项原文；string / filePath 为原始 UTF-8。

### D2.3 选型：JSON 描述符 + C 结构体数据面

候选方案有两种：（a）全部用 C 结构体描述（参数数组、端口数组）；（b）元数据用 JSON，数据用 C 结构体。

选 **(b)**。元数据字段多，而且会增长（单位、分组、文件过滤器、以后的条件可见性）。用 C 结构体描述的话，每加一个字段就要升 ABI 版本，还得处理嵌套数组和字符串的生命周期。JSON 只在启动时解析一次，开销可以忽略；System.Text.Json 本来就是项目选型，C++ 侧也只需要一个约 150 行的写出器，不引入第三方依赖。

数据面每次执行都要传，而且是大数组，所以必须用结构体加指针，做到零拷贝。

### D2.4 描述符 JSON 结构

```json
{
  "abiVersion": 1,
  "pluginId": "sz3d.native.algorithms",
  "pluginName": "Sz3D C++ 示例算子库",
  "version": "1.0.0",
  "operators": [{
    "typeName": "VoxelDownsample",
    "displayName": "体素降采样 (C++)",
    "category": "C++ 算子",
    "description": "按立方体体素合并点云，降低点数",
    "version": "1.0.0",
    "inputs":  [{ "name": "PointCloud", "type": "PointCloud", "optional": false }],
    "outputs": [{ "name": "PointCloud", "type": "PointCloud" }],
    "parameters": [
      { "name": "LeafSize", "displayName": "体素尺寸", "kind": "double", "default": "5",
        "min": 0.001, "max": 10000, "step": 0.5, "unit": "mm", "group": "基本",
        "description": "体素立方体边长" },
      { "name": "Method", "displayName": "方法", "kind": "enum", "default": "Centroid",
        "options": ["Centroid", "First"], "group": "基本", "description": "体素内代表点的取法" },
      { "name": "KeepColor", "displayName": "保留颜色", "kind": "bool", "default": "True", "group": "高级" }
    ]
  }]
}
```

端口 `type` 的取值：`PointCloud | Image | Double | Int | Bool | String`。参数 `kind` 的取值：`int | double | bool | string | enum | filePath`。`filePath` 可以带 `"fileFilter": "XYZ 点云 (*.xyz)|*.xyz|所有文件 (*.*)|*.*"`（WPF 过滤器语法）。`default` 一律是字符串，格式按 D2.2；`min` / `max` / `step` 是 JSON 数字。C# 解析时忽略未知字段（向前兼容）。

## D3. 内存所有权（已定）

原则是**谁分配谁释放，任何内存都不跨边界释放**。因此 DLL 和宿主各自使用自己的 CRT 不会出问题。

| 对象 | 分配方 | 有效期 | 释放方 |
|---|---|---|---|
| `sz3d_describe()` 返回的字符串 | DLL（函数内 static，线程安全初始化） | DLL 生命周期（宿主从不卸载） | DLL |
| `sz3d_last_error()` 返回的字符串 | DLL（`thread_local std::string`） | 到**同一线程**下一次调用**除 `sz3d_last_error`、`sz3d_abi_version` 以外**的任意 `sz3d_*` 为止（这两个导出不修改 last_error，见 D5） | DLL |
| `sz3d_operator*` | `sz3d_create` | 到 `sz3d_destroy` | 宿主调用 `sz3d_destroy`，恰好一次（`SafeHandle` 保证） |
| `type_name` / `name` / `value` 入参字符串 | 宿主 | 仅在本次调用期间 | 宿主；DLL 需要保留时自行拷贝（SDK 存为 `std::string`） |
| `inputs` 数组及其指向的点云 / 图像缓冲 | 宿主（固定的托管数组 / OpenCV `Mat`） | 仅在 `sz3d_execute` 期间 | 宿主；DLL 不得在返回后持有指针 |
| `sz3d_get_output` 返回的视图指针（点云数组、图像像素、输出字符串） | DLL（算子实例内的 `std::vector` / `std::string`，跨次执行复用） | 到该实例下一次 `sz3d_execute` 或 `sz3d_destroy` | DLL；宿主在实例锁内立即拷贝 |

库生命周期：只要某个库**注册了至少一个算子**，`NativeLibrary.Load` 得到的句柄就在进程生命周期内不释放（不做卸载），因此所有 `SafeHandle` 的终结器调用 `sz3d_destroy` 时，函数指针始终有效。**未注册任何算子的库一律 `NativeLibrary.Free`**：包括导出缺失、ABI 不符、自描述失败、描述符插件级无效、所有算子都被逐个跳过、pluginId 与已加载插件重复。这些情况下没有任何 `NativeOperatorType` 或句柄引用该库，释放是安全的。判定点在 `NativeOperatorProvider` 完成该文件的注册之后（D10.3）。

## D4. 数据映射（C# ↔ 原生）

| 描述符端口类型 | C# 端口 `DataType` | 输入（C# → C++） | 输出（C++ → C#） |
|---|---|---|---|
| `PointCloud` | `Sz3D.Core.Infrastructure.Models.PointCloud` | **零拷贝**：用 `GCHandle.Alloc(arr, Pinned)` 固定 X / Y / Z 以及可选的 R / G / B、NX / NY / NZ，直接传指针 | **一次拷贝**：`new ReadOnlySpan<float>(ptr, n).ToArray()`，构造新的不可变 `PointCloud` |
| `Image` | `byte[]`（编码的 PNG / JPG / BMP，现有约定） | 用 `Cv2.ImDecode(bytes, ImreadModes.Unchanged)` 解码为 `Mat`，然后把 `Mat.Data` 和 `Mat.Step()` 直接传给原生（不再拷贝） | 用 `Mat.FromPixelData(h, w, type, ptr, stride)` 包装原生缓冲（不拷贝），再 `Cv2.ImEncode(".png")` 得到 `byte[]` |
| `Double` / `Int` / `Bool` / `String` | `double` / `int` / `bool` / `string` | 直接赋值到 union；string 转成 UTF-8 加 NUL，放进固定的缓冲 | 读 union；`Int` 输出超出 `int` 范围时报错（D10） |

### D4.1 图像

图像端口现在用编码 `byte[]`。这是现有 C# 算子之间的约定（见报告 A2），所以本次在桥接层做编解码，以便和现有算子直接连线。

ABI 本身传的是原始像素（宽、高、步长、格式）。以后仓库按报告 A2 把图像端口改成原始像素类型时，只需要改 `NativeImageCodec` 这一处，ABI、SDK 和 C++ 算子都不用动。

输入支持 8 位、1 / 3 / 4 通道，分别对应 GRAY8 / BGR8 / BGRA8。其他深度或通道数在执行时报错：“C++ 算子仅支持 8 位 1/3/4 通道图像（实际：{depth}/{channels}）”。

### D4.2 点云

输入点云的 X / Y / Z 长度必须相同。可选数组如果非空，长度必须等于 `Count`，否则报错：“点云数组长度不一致”。`Count == 0` 是合法输入。

**可选组按组判定**（C# `PointCloud` 的 `R/G/B/NX/NY/NZ` 是各自独立的可空属性，上游可能只设了其中一部分，而 ABI 要求三者同时为空或同时非空）：
- 颜色组：`R`、`G`、`B` 三者全部非 null 视为有颜色；全部 null 视为无颜色；**只有部分非 null** 时抛 `NativeOperatorException(SZ3D_E_INPUT_TYPE_MISMATCH, "点云颜色数组不完整（R/G/B 必须同时提供）")`。
- 法向组：`NX`、`NY`、`NZ` 规则相同，文案为“点云法向数组不完整（NX/NY/NZ 必须同时提供）”。
- `NativeInputMarshaller` 只在整组有效时固定该组三个数组并传指针，否则该组三个指针都为 NULL。这一检查在固定任何数组、调用任何原生函数之前完成（发生在 `RunNative` 的输入构建阶段），失败时 `sz3d_execute` 不会被调用。
- 不变量归属：“传给原生的可选组要么全空要么全非空”由**宿主 marshaller** 负责，因为只有宿主能看到托管对象的实际形态；SDK 的 `has_color()` / `has_normals()` 只检查 `r` / `nx` 一个指针，依赖这一前提。

输出点云的校验见 D10.3“执行：输出不合法”一行（`NativeOutputReader` 负责）。

### D4.3 为什么输出要拷贝一次

`PointCloud` 持有托管 `float[]`，而原生输出缓冲会在下一次执行时被复用。如果直接让托管对象引用原生内存，就违反了“不可变数据流”（下游节点或 3D 视图可能持有旧帧）。

另一种做法是让原生侧回调宿主分配托管数组，但这会增加 ABI 的复杂度，还要求固定生命周期跨越整个执行过程。收益只是省一次 memcpy（300 万点约 36 MB，大约 10 ms），不值得。

### D4.4 扩展

新增端口类型（例如 Pose）的做法是：增加 `sz3d_value_type` 枚举值，在 union 里加成员。union 已有 80 字节，可以容纳 16 个 double 的 4×4 矩阵指针结构。只要不改变已有成员的布局，就保持 ABI v1 兼容；宿主遇到未知类型，跳过对应算子。

## D5. 错误报告

**C++ 侧**：`SZ3D_DEFINE_PLUGIN` 生成的 8 个导出**按返回类型分别包装**，逐个规定如下。下文“catch 链”指：

```cpp
catch (const sz3d::Cancelled&)     { set_last_error("已取消");   return SZ3D_E_CANCELLED; }
catch (const sz3d::Error& e)       { set_last_error(e.what());   return e.status(); }
catch (const std::bad_alloc&)      { set_last_error("内存不足"); return SZ3D_E_OUT_OF_MEMORY; }
catch (const std::exception& e)    { set_last_error(e.what());   return SZ3D_E_EXECUTION_FAILED; }
catch (...)                        { set_last_error("未知 C++ 异常"); return SZ3D_E_INTERNAL; }
```

| 导出 | 入口是否清空 last_error | 异常处理 | 失败返回 |
|---|---|---|---|
| `sz3d_abi_version` | **否** | `noexcept`，函数体只有 `return SZ3D_ABI_VERSION;`，无 try | — |
| `sz3d_last_error` | **否**（只读，不改变 last_error） | `noexcept`，函数体只有 `return tl_last_error.c_str();`，无 try；`tl_last_error` 是 `thread_local std::string`，默认空串，因此永不为 NULL | — |
| `sz3d_describe` | 是 | `try { clear_last_error(); return cached_json().c_str(); }` + catch 链的变体：每个分支 `set_last_error(...)` 后 `return nullptr;` | NULL |
| `sz3d_create` / `sz3d_set_param` / `sz3d_execute` / `sz3d_get_output` | 是 | `try { clear_last_error(); ...; return SZ3D_OK; }` + catch 链 | 状态码 |
| `sz3d_destroy` | 是 | 整个函数 `noexcept`：`clear_last_error(); try { delete op; } catch (...) { set_last_error("析构异常"); }`（`clear_last_error` 只对 `std::string::clear()`，不会抛） | —（宿主不读） |

`set_last_error` 自身的 `std::string` 赋值可能 `bad_alloc`：它内部 `try { tl_last_error = msg; } catch (...) { tl_last_error.clear(); }`，标记 `noexcept`，因此 catch 分支内不会再抛出异常。

**C# 侧**：`INativeOperatorLibrary` 的每个方法返回 `NativeCallResult`（`readonly record struct NativeCallResult(NativeStatus Status, string Error)`）。错误字符串在**同一线程**、紧接着失败调用之后读取 `sz3d_last_error`。

`NativeOperatorNode.ExecuteAsync` 把失败结果转换成异常，这与 `NodeBase` 现有的“失败即抛异常”约定一致。转换规则：`SZ3D_E_CANCELLED` 转为 `OperationCanceledException(cancellationToken)`；其他状态转为 `NativeOperatorException(status, message)`，`Message = $"[{NativeStatusNames.ToAbiName(status)}] {message}"`。

**状态名**：`NativeStatus` 的成员按 C# 规范用 PascalCase（`Ok`、`InvalidArgument`、`UnknownType`、`UnknownParam`、`InvalidParamValue`、`MissingInput`、`InputTypeMismatch`、`Cancelled`、`ExecutionFailed`、`OutOfMemory`、`Internal`，值与 C 枚举一一对应）。日志中出现的名称**不**用 `ToString()`，而是由 `Interop/NativeStatusNames.cs` 中的静态方法产生：

```csharp
/// <summary>把 <see cref="NativeStatus"/> 映射为 abi.h 中的 C 枚举名，用于日志与异常消息。</summary>
internal static class NativeStatusNames
{
    public static string ToAbiName(NativeStatus status) => status switch
    {
        NativeStatus.Ok => "SZ3D_OK",
        NativeStatus.InvalidArgument => "SZ3D_E_INVALID_ARGUMENT",
        NativeStatus.UnknownType => "SZ3D_E_UNKNOWN_TYPE",
        NativeStatus.UnknownParam => "SZ3D_E_UNKNOWN_PARAM",
        NativeStatus.InvalidParamValue => "SZ3D_E_INVALID_PARAM_VALUE",
        NativeStatus.MissingInput => "SZ3D_E_MISSING_INPUT",
        NativeStatus.InputTypeMismatch => "SZ3D_E_INPUT_TYPE_MISMATCH",
        NativeStatus.Cancelled => "SZ3D_E_CANCELLED",
        NativeStatus.ExecutionFailed => "SZ3D_E_EXECUTION_FAILED",
        NativeStatus.OutOfMemory => "SZ3D_E_OUT_OF_MEMORY",
        NativeStatus.Internal => "SZ3D_E_INTERNAL",
        _ => $"SZ3D_STATUS_{(int)status}",   // 第三方 DLL 返回的自定义码
    };
}
```

`Sz3dError` 可以携带任意 `int32_t` 码（测试算子 Throw 的 `Sz3dError` 模式用 1000），宿主把它原样转成 `(NativeStatus)code`，名称为 `SZ3D_STATUS_1000`。`NativeCallResult` 放在 `Interop/NativeCallResult.cs`。

设参（`SetValue`）、发现（`DiscoverOperators`）这类业务路径返回 `Result` / `Result<T>`，不抛异常。

## D6. 线程模型

- **描述**：`sz3d_describe` 用函数内 static 惰性生成，C++11 起保证线程安全。宿主只在启动扫描时、在 UI 线程上调用一次。
- **实例**：单个 `sz3d_operator` **不保证线程安全**。宿主保证对同一实例的 `set_param` / `execute` / `get_output` / `destroy` 串行调用（`NativeOperatorNode` 内用 `System.Threading.Lock _gate`）。不同实例可以在不同线程上并发执行，SDK 和示例算子不使用可变全局状态。
- **执行线程**：`NativeOperatorNode.ExecuteAsync` 在调用线程（UI 线程）上读取输入（`ctx.GetInput<object>`），然后 `await Task.Run(() => RunNative(...), cancellationToken)`。图像解码、固定、原生执行、输出拷贝、PNG 编码都在线程池线程上进行。`await` **不使用** `ConfigureAwait(false)`，这样 `ctx.SetOutput` 会回到调用方上下文执行（`UiContext` 的 store 是普通 `Dictionary`，只能在 UI 线程访问）。这样 UI 在 C++ 计算期间不会卡住。
- **图级重入防护**（`MainViewModel`）：现有 C# 算子除 `TcpCameraNode`（`SimMode = false` 时对真实网络 I/O 做 `await …ConfigureAwait(false)`，`TcpCameraNode.cs` L64、L67）外都同步执行（`src/Sz3D.Plugins.*` 中没有 `Task.Run`），`NodeEditorViewModel.ExecuteAsync` 在 UI 线程上逐个 `await`，所以今天大多数情况下执行期间 UI 卡住；TCP 相机非模拟模式下今天已经可以偶发重入。原生节点的 `Task.Run` 让重入从“偶发”变成“每次运行 C++ 算子都会发生”：UI 在执行期间可以响应，于是用户可以再次点击运行（两次 `ExecuteAsync` 交错，节点状态与 `ImageOutput`/`CloudOutput` 互相覆盖），或新建/打开工程（旧运行继续遍历它捕获的 `order`，最后由 `ExtractOutputs` 把旧图结果写进新工程视图）。实例锁 `_gate` 只保护原生实例，不保护图级状态。防护如下，不改执行模型：

  ```csharp
  private bool _isRunning;   // 仅在 UI 线程读写，无需同步

  internal async Task RunGraphAsync()          // private → internal，供 WPF.Tests 直接 await（InternalsVisibleTo，见 D12）
  {
      if (_isRunning) { StatusText = RunningBusyText; return; }
      _isRunning = true;
      try { /* 现有逻辑原样：StatusText = "运行中"; try { await Editor.ExecuteAsync(...) } catch (Exception ex) { Logs.Add(...) } */ }
      finally { _isRunning = false; }
      UpdateLiveStatus();      // 保持现有位置：finally 之后
  }
  private const string RunningBusyText = "正在运行，请等待本次运行结束";
  ```

  `NewProject()` 和 `LoadProject()` 的第一行加 `if (_isRunning) { StatusText = RunningBusyText; return; }`（在 `StopAll()` 和弹出对话框之前），这是仓库中仅有的两个清空或替换画布的入口（已 grep `Editor.Clear(` 与 `LoadProjectFile(`）。`RunCommand`、`RunOnceCommand` 不改，二者都经 `RunGraphAsync` 进入防护。删除节点不受限制，由 D10.2 的 Dispose 竞态设计覆盖。保存工程不受限制（只读图状态）。不加 `CanExecute` 联动：`RelayCommand` 的 `CanExecuteChanged` 需要额外通知机制，状态栏提示已足够，留作后续。`_isRunning` 防护对 TCP 相机与原生节点两种异步来源都生效，顺带修好了前者的既有问题。
- **取消**：每次执行用 `NativeMemory.AllocZeroed(sizeof(int))` 分配一个 `int` 作为取消标志，`cancellationToken.Register(() => Volatile.Write(ref *flag, 1))`。原生返回后先 `Dispose` 注册（会等待正在执行的回调结束），再 `NativeMemory.Free`。`NativeMemory.AllocZeroed` 返回的内存至少按 8 字节对齐，满足 `std::atomic_ref<int32_t>::required_alignment`（4 字节）。SDK 侧的读取写法（`cancel_flag` 在 ABI 上是 `const int32_t*`，`atomic_ref` 需要非 const 引用，`const_cast` 只为构造 `atomic_ref`，SDK 只做 load、从不写入）：

  ```cpp
  bool cancelled() const noexcept {
    return flag_ && std::atomic_ref<int32_t>(*const_cast<int32_t*>(flag_))
                        .load(std::memory_order_acquire) != 0;
  }
  ```

  示例算子每处理 65536 个点检查一次。当前 UI 传的是 `CancellationToken.None`，但实现是完整的。
- **参数编辑与执行并发**：`SetValue` 只写托管缓存（另一把小锁 `_paramsGate`），不调用原生代码，所以 UI 永远不会因为原生执行而阻塞。执行开始时，**在持有 `_gate` 的情况下，再短暂获取 `_paramsGate`，把 `_values` 拷贝成快照后立即释放 `_paramsGate`**，然后用快照与 `_pushed` 做差异比较，只推送变化的项（D9.3）。锁顺序固定为 `_gate` → `_paramsGate`；`SetValue` 只取 `_paramsGate`，因此不会死锁。
- **释放**：`NativeOperatorHandle : SafeHandle`。所有使用 `sz3d_operator*` 的原生调用（`set_param`、`execute`、`get_output`）都必须在 `DangerousAddRef` 成功之后、`DangerousRelease` 之前进行；唯一例外是 `sz3d_create` 本身（此时句柄尚未对外可见）。`Dispose()` 不取 `_gate`、不阻塞：置 `_disposed`，用 `Interlocked.Exchange` 取出句柄后 `Dispose` 它。如果执行正在进行，引用计数不为 0，真正的 `sz3d_destroy` 推迟到最后一次 `DangerousRelease`。完整次序见 D10.2。

## D7. C++ SDK API（`Sz3D.Native.Sdk`）

语言标准 C++20，只依赖标准库。命名空间 `sz3d`。

### D7.1 写一个算子的样子（这就是 SDK 的目标形态）

```cpp
// VoxelDownsample.hpp
#include <sz3d/sdk.hpp>
class VoxelDownsample final : public sz3d::Operator<VoxelDownsample> {
public:
  static void define(sz3d::Spec<VoxelDownsample>& s) {
    s.type("VoxelDownsample").display("体素降采样 (C++)").category("C++ 算子")
     .description("按立方体体素合并点云，降低点数").version("1.0.0");
    s.input_point_cloud("PointCloud");
    s.output_point_cloud("PointCloud");
    s.param_double("LeafSize", &VoxelDownsample::leaf_size_).display("体素尺寸")
     .default_value(5.0).range(0.001, 10000).step(0.5).unit("mm").group("基本")
     .description("体素立方体边长");
    s.param_enum("Method", &VoxelDownsample::method_, {"Centroid", "First"})
     .display("方法").default_value("Centroid").group("基本");
    s.param_bool("KeepColor", &VoxelDownsample::keep_color_).display("保留颜色")
     .default_value(true).group("高级");
  }
  void execute(sz3d::ExecContext& ctx) override;
private:
  double leaf_size_ = 0; int method_ = 0; bool keep_color_ = false;  // 初值由 Spec 默认值覆盖
};
// VoxelDownsample.cpp 末尾：
SZ3D_REGISTER_OPERATOR(VoxelDownsample)
// Plugin.cpp（全库唯一）：
SZ3D_DEFINE_PLUGIN("sz3d.native.algorithms", "Sz3D C++ 示例算子库", "1.0.0")
```

### D7.2 组成

- **`Spec<D>`**：链式构建器，记录类型元数据、端口列表、参数列表。参数项是 `ParamSpec`：kind、名称、元数据，再加一个类型擦除的 setter（`std::function<void(D&, std::string_view)>`，内部调用解析与校验）、一个 getter（用于把默认值写入新实例）和默认值字符串。

  可用方法：`param_int(name, int64_t D::*)`、`param_double(name, double D::*)`、`param_bool(name, bool D::*)`、`param_string(name, std::string D::*)`、`param_file_path(name, std::string D::*).file_filter("...")`、`param_enum(name, int D::*, {options})`（成员存选项索引）。元数据方法：`display`、`description`、`group`、`unit`、`default_value`、`range(min, max)`、`step`。

  构建期检查：名称重复、默认值越界、enum 默认值不在选项内、`range` 的 min > max、名称不符合 `[A-Za-z_][A-Za-z0-9_]{0,63}`。检查失败时，`Registry` 在首次 `describe` 时抛 `sz3d::Error(SZ3D_E_INTERNAL)`，于是 `sz3d_describe` 返回 NULL，宿主记 error 并跳过整个 DLL。这让作者在第一次运行时就能发现问题。

- **`OperatorBase`**（非模板）：持有各输出端口的缓冲（`PointCloudBuffer`、`ImageBuffer`、标量、字符串）。提供虚函数 `execute(ExecContext&)`、`set_param(name, value)` 和 `get_output(index, sz3d_value*)`。
- **`Operator<D>`**（CRTP）：通过静态的 `Spec<D>` 实现 `set_param`（按名称查找 ParamSpec，未知名称抛 `Error(SZ3D_E_UNKNOWN_PARAM)`，解析或越界抛 `Error(SZ3D_E_INVALID_PARAM_VALUE, "LeafSize 超出范围 [0.001, 10000]：0")`）。enum 参数的匹配规则与 C# `ParameterValueCodec` 一致：**不区分 ASCII 大小写**地在选项中查找，成员存匹配到的选项索引；找不到时抛 `Error(SZ3D_E_INVALID_PARAM_VALUE, "Method 不是有效选项（可选：Centroid/First）：xxx")`。新实例创建后，SDK 按 Spec 把所有默认值写进成员。宿主**不依赖**“成员初值 == 描述符 default”这一点（首次执行总是推送全部参数，见 D9.3），SDK 写默认值只是为了让算子在不经宿主直接调用时（如 CTest）也有确定的初值。
- **`ExecContext`**：
  - 输入：`const PointCloudView& point_cloud(std::string_view port)`、`const ImageView& image(port)`、`double number(port)`、`int64_t integer(port)`、`bool boolean(port)`、`std::string_view text(port)`。对应输入缺失（NONE）时抛 `Error(SZ3D_E_MISSING_INPUT, "输入端口 'X' 没有数据")`，类型不符时抛 `Error(SZ3D_E_INPUT_TYPE_MISMATCH)`。另有 `bool has_input(port)`。
  - 输出：`PointCloudBuffer& output_point_cloud(port)`（clear 后复用容量）、`ImageBuffer& output_image(port)`、`set_output(port, double / int64_t / bool / std::string)`。执行开始时 SDK 把所有输出标记为 NONE，算子写过的端口才会输出。
  - 取消：`bool cancelled() const`、`void throw_if_cancelled() const`（抛 `sz3d::Cancelled`）。
- **`types.hpp`**：
  - `PointCloudView`：`size()`、`x()` / `y()` / `z()`（返回 `std::span<const float>`）、`has_color()`、`has_normals()`。
  - `PointCloudBuffer`：`std::vector<float> x, y, z, nx, ny, nz`，`std::vector<uint8_t> r, g, b`；`reserve(n)`、`push_back(...)`、`clear()`。
  - `ImageView`：`width`、`height`、`stride`、`format`、`channels()`、`row(y)`。
  - `ImageBuffer`：`resize(w, h, format)`，紧凑步长。
- **`Registry`**：Meyers 单例，内部是 `std::vector<Entry{type_name, factory, describe_fn}>`。`SZ3D_REGISTER_OPERATOR(T)` 展开为匿名命名空间里的 static 注册对象。类型名重复时在 describe 阶段报错。

  注意：算子 `.cpp` 必须直接编进 DLL，不能先打成静态库再链接（否则注册对象可能被链接器裁掉）。`sz3d_add_operator_library()` 只接受源文件列表，从而避免这种用法。

- **`plugin.hpp`**：`SZ3D_DEFINE_PLUGIN(id, name, version)` 展开为 D2.2 的全部 8 个 `extern "C"` 函数，按 D5 的逐导出表包装。`sz3d_describe` 使用 `detail::JsonWriter` 输出描述（字符串做 JSON 转义：`"`、`\`、控制字符转 `\u00XX`，非 ASCII 的 UTF-8 原样输出）。
- **`detail/parse.hpp`**：`parse_int64`、`parse_double`（`std::from_chars`，不受 locale 影响；拒绝 NaN / Inf，要求整串完全被消费，允许前后空白）、`parse_bool`（不区分大小写的 true / false / 1 / 0）。
- **`utf8.hpp`**：`std::filesystem::path utf8_path(std::string_view)`（经 `char8_t` 构造），保证中文路径可以打开。

### D7.3 CMake

`Sz3D.Native.Sdk/CMakeLists.txt` 定义 `add_library(sz3d_sdk INTERFACE)`、`add_library(sz3d::sdk ALIAS sz3d_sdk)`、`target_include_directories(... INTERFACE include)`、`target_compile_features(... INTERFACE cxx_std_20)`，并 `include(cmake/Sz3DOperatorLibrary.cmake)`。`option(SZ3D_BUILD_SDK_TESTS ON)` 控制是否 `add_executable(sz3d_sdk_selftest)` 和 `add_test`。

`sz3d_add_operator_library(<name> SOURCES ...)` 做以下几件事：
- `add_library(<name> SHARED ...)`，链接 `sz3d::sdk`；
- 编译选项 `/W4 /permissive- /utf-8 /EHsc /Zc:__cplusplus`；
- `MSVC_RUNTIME_LIBRARY "MultiThreaded$<$<CONFIG:Debug>:Debug>"`（静态 CRT）；
- `RUNTIME_OUTPUT_DIRECTORY "${SZ3D_OUTPUT_ROOT}/$<CONFIG>"`、`PDB_OUTPUT_DIRECTORY` 同上；
- `OUTPUT_NAME <name>`；
- 非 x64（`CMAKE_SIZEOF_VOID_P` 不等于 8）时 `message(FATAL_ERROR)`。

`SZ3D_OUTPUT_ROOT` 默认 `${CMAKE_BINARY_DIR}/bin`，由 MSBuild 传入 `artifacts/native/bin`。

`Sz3D.Native.Algorithms/CMakeLists.txt`，命令顺序固定如下：

```cmake
cmake_minimum_required(VERSION 3.25)
project(Sz3D.Native.Algorithms LANGUAGES CXX)
enable_testing()                                   # 必须紧跟 project()、早于 add_subdirectory
add_subdirectory(../Sz3D.Native.Sdk sdk)           # SDK 的 add_test(sz3d_sdk_selftest) 因此被 CTest 收集
sz3d_add_operator_library(Sz3D.Native.Algorithms
  SOURCES src/Plugin.cpp src/VoxelDownsample.cpp src/PassThroughFilter.cpp
          src/ImageThreshold.cpp src/XyzFileReader.cpp)
sz3d_add_operator_library(Sz3D.Native.TestOperators SOURCES testops/TestOperators.cpp)
```

`enable_testing()` 放在 `add_subdirectory` 之后时，CMake 不为子目录生成 `CTestTestfile.cmake`，`ctest` 只会打印 “No tests were found” 且退出码为 0，自测会被悄悄跳过。因此 D15 的 ctest 命令一律带 `--no-tests=error`，没有收集到测试时直接失败。

## D8. 示例算子（分类“C++ 算子”）

| typeName | 显示名 | 端口 | 参数（name：kind，默认，范围 / 选项） |
|---|---|---|---|
| `VoxelDownsample` | 体素降采样 (C++) | in `PointCloud` → out `PointCloud` | LeafSize：double，5，[0.001, 10000] 步长 0.5，mm；Method：enum，Centroid，{Centroid, First}；KeepColor：bool，True |
| `PassThroughFilter` | 直通滤波 (C++) | in `PointCloud` → out `PointCloud` | Axis：enum，Z，{X, Y, Z}；Min：double，-1000，[-1e6, 1e6]，mm；Max：double，1000，[-1e6, 1e6]，mm；Negative：bool，False |
| `ImageThreshold` | 图像二值化 (C++) | in `Image` → out `Image` | Threshold：int，128，[0, 255] 步长 1；MaxValue：int，255，[0, 255] 步长 1；Invert：bool，False |
| `XyzFileReader` | 读取 XYZ 点云 (C++) | 无输入 → out `PointCloud` | FilePath：filePath，""，过滤器 `点云文本 (*.xyz;*.txt;*.csv)\|*.xyz;*.txt;*.csv\|所有文件 (*.*)\|*.*`；SkipHeaderLines：int，0，[0, 1000]；CommentPrefix：string，"#"；Scale：double，1，[1e-6, 1e6] |

**VoxelDownsample 算法**：

1. 先跳过非有限点（NaN / Inf），求包围盒最小值 `min`。
2. 计算体素坐标 `i = floor((p - min) / leaf)`。如果任一轴的体素数超过 2²¹，报错“体素尺寸过小，体素数超出范围”（`SZ3D_E_INVALID_PARAM_VALUE`）。
3. 把三个轴的体素坐标各取 21 位，打包成 63 位键。
4. 用 `std::unordered_map<uint64_t, uint32_t>`（键 → 输出槽位，提前 `reserve`）按**首次出现顺序**分配槽位，保证输出顺序确定，便于测试。
5. Centroid 方法：累加 xyz（double）、颜色和法向，最后求平均；法向重新归一化，长度为 0 时置 0。First 方法：取体素内第一个点。
6. 输入有颜色且 KeepColor 为 true 时输出颜色；输入有法向时总是输出法向。
7. 每处理 65536 个点检查一次取消。

**PassThroughFilter**：执行时检查 Min ≤ Max，否则报 `SZ3D_E_INVALID_PARAM_VALUE`“Min 不能大于 Max”。这是参数之间的约束，描述符表达不了，所以由原生执行时负责。保留 `Min ≤ v ≤ Max` 的点，Negative 为 true 时取反。非有限值的点总是剔除。

**ImageThreshold**：灰度换算 `gray = (29·B + 150·G + 77·R + 128) >> 8`（BT.601 近似；GRAY8 输入直接使用）。输出 GRAY8：`v > T ? Max : 0`，与 OpenCV `THRESH_BINARY` 的严格大于一致；Invert 为 true 时两种结果互换。

**XyzFileReader**：通过 `utf8_path` 打开文件。文件不存在时报 `SZ3D_E_EXECUTION_FAILED`“点云文件不存在：{path}”。跳过前 SkipHeaderLines 行、空行和以 CommentPrefix 开头的行。分隔符可以是空格、逗号或制表符，取前三列，用 `from_chars` 解析，解析失败的行跳过。坐标乘以 Scale。

**TestOperators**（`pluginId = "sz3d.native.testops"`，分类“C++ 测试”）：
- `Echo`：每种端口类型各一对输入和输出，原样回显（Image 直接复制像素）；参数覆盖全部 6 种 kind，每个参数的当前值写到 String 输出 `ParamsDump`（`name=value;...`）。
- `Throw`：参数 Mode 为 enum {StdException, Sz3dError, Unknown, BadAlloc}。
- `WaitForCancel`：参数 TimeoutMs 为 int，默认 10000；每 10 ms 调一次 `throw_if_cancelled()`。

## D9. 统一参数抽象（Core）与 WPF 显示

### D9.1 Core 新增类型（`Sz3D.Core.Infrastructure`，一个文件一个类型）

**可见性**：本节所有新类型都是 **public**，并且每个类型及其公共成员都带 XML 文档注释（`<summary>`，方法另有 `<param>`/`<returns>`），满足编码规范对公共 API 的要求。它们会被另一个程序集使用（`ParameterValueCodec`、`ParameterDescriptor`、`INodeParameterSource` 被 `Sz3D.Plugins.Native` 使用；`NodeParameterSources`、`IDynamicOperatorProvider` 等被 WPF 使用），因此不能是 internal：

| 类型 | 声明 |
|---|---|
| `ParameterKind` | `public enum` |
| `ParameterDescriptor` | `public sealed record` |
| `INodeParameterSource` | `public interface` |
| `IDynamicOperatorProvider` | `public interface` |
| `OperatorDiscoveryContext` | `public sealed record` |
| `OperatorDiagnostic` | `public sealed record` |
| `ParameterValueCodec` | `public static class` |
| `ReflectionParameterSource` | `public sealed class` |
| `NodeParameterSources` | `public static class` |

下面的代码片段为简洁省略了部分 XML 注释，实现时须补全。

`Contracts/ParameterKind.cs`：

```csharp
/// <summary>参数编辑类型。</summary>
public enum ParameterKind { String, Int, Double, Bool, Enum, FilePath }
```

`Contracts/ParameterDescriptor.cs`：

```csharp
/// <summary>统一参数描述符——C# [NodeParameter] 与 C++ 自描述参数的共同形态。</summary>
public sealed record ParameterDescriptor(
    string Name,                   // 持久化键（NodeDto.Parameters 的 key），节点内唯一
    string DisplayName,            // 面板标签；缺省 = Name
    ParameterKind Kind,
    string ValueTypeName,          // 用于 warning 文案：C# = PropertyType.Name；原生 = "Int"/"Double"/...
    string? DefaultValue = null,   // 原生：解析器保证非 null（描述符给出或按 D10.4 推导，均已规范化）；C#：null
    double? Minimum = null, double? Maximum = null, double? Step = null,
    string? Unit = null,
    IReadOnlyList<string>? Options = null,   // 仅 Enum
    string? Description = null, string? Group = null,
    string? FileFilter = null);    // 仅 FilePath，WPF 过滤器语法
```

`Contracts/INodeParameterSource.cs`：

```csharp
/// <summary>节点参数源：属性面板与项目序列化只通过此接口读写参数。</summary>
public interface INodeParameterSource
{
    string OwnerName { get; }                                   // warning 文案中的「{Owner}.{Name}」
    IReadOnlyList<ParameterDescriptor> Descriptors { get; }     // 顺序即面板顺序
    string GetValue(string name);                               // 未知名称返回 ""
    Result SetValue(string name, string? value);                // 失败时值不变，Error 为原因；value 为 null → Fail("值不能为空")，不抛
}
```

`Contracts/IDynamicOperatorProvider.cs`、`Contracts/OperatorDiscoveryContext.cs`、`Contracts/OperatorDiagnostic.cs`：

```csharp
public interface IDynamicOperatorProvider
{
    /// <summary>发现运行时算子（如 C++ 原生算子）。实现不得抛出；单项失败通过 context.Report 上报。</summary>
    IReadOnlyList<NodeTypeDescriptor> DiscoverOperators(OperatorDiscoveryContext context);
}
public sealed record OperatorDiscoveryContext(string BaseDirectory, Action<OperatorDiagnostic> Report);
public sealed record OperatorDiagnostic(string Level, string Message);   // Level: "info"|"warning"|"error"
```

`NodeParameterAttribute`（在 `Contracts/INodePlugin.cs` 原位扩展，保持无参构造可用，**纯增量**）：增加可选的命名属性 `DisplayName`、`Description`、`Group`、`Unit`、`Minimum` / `Maximum` / `Step`（double，默认 `double.NaN` 表示未设置，因为特性参数不能是可空类型）、`IsFilePath`（bool）、`FileFilter`。现有的 `[NodeParameter]` 用法语义不变。

`Parameters/ParameterValueCodec.cs`（`public static class`）提供 `Result<string> Normalize(ParameterDescriptor d, string? raw)`，返回规范化后的字符串。入口先做两项检查：`ArgumentNullException.ThrowIfNull(d)`（描述符为 null 是调用方 bug，属真正异常）；`raw is null` 时返回 `Result<string>.Fail("值不能为空")`（业务错误，不抛）。之后按 kind：
- Int：`long.TryParse(raw.Trim(), NumberStyles.Integer, Invariant)`，检查范围；
- Double：`double.TryParse(raw.Trim(), NumberStyles.Float, Invariant)`，必须是有限值，检查范围，输出 `ToString("R", Invariant)`；
- Bool：`bool.TryParse`，或 `1` / `0`，输出 `True` / `False`；
- Enum：在 Options 中不区分大小写匹配，输出选项原文；
- String / FilePath：长度不超过 4096，不能含 `\0`，原样输出。

错误文案统一为：“值不能为空”、“超出范围 [{min}, {max}]”（`{min}`、`{max}` 一律 `value.ToString("R", CultureInfo.InvariantCulture)`，例如 `0.001`、`10000`，不受当前区域性影响）、“不是有效的整数”、“不是有效的数值”、“不是有效的布尔值”、“不是有效选项（可选：A/B）”、“包含非法字符 NUL”、“长度超过 4096”。原生桥接的预校验和反射源的范围检查都用这个类。**它是“值是否符合描述符”这一规则在 C# 侧的唯一实现。**

`Parameters/ReflectionParameterSource.cs`：C# 节点的适配器。
- 描述符按节点 `Type` 缓存（`ConcurrentDictionary<Type, Entry[]>`），顺序与 `GetType().GetProperties()` 一致，也就是和今天一样。
- Kind 推断：`bool` → Bool；枚举 → Enum（`Options = Enum.GetNames`）；整数类型 → Int；`float` / `double` / `decimal` → Double；`string` → `IsFilePath ? FilePath : String`；其他类型 → String。
- `DisplayName = attr.DisplayName ?? prop.Name`，`ValueTypeName = prop.PropertyType.Name`，`OwnerName = target.GetType().Name`。
- `GetValue`：`prop.GetValue(target)?.ToString() ?? ""`（**与现有实现逐字相同**）。
- `SetValue`：`value is null` 时直接返回 `Result.Fail("值不能为空")`，不进入转换（避免 `Enum.Parse(type, null)` 抛 `ArgumentNullException` 再被当作 `ArgumentException` 捕获）。否则**沿用现有转换逻辑**（`Enum.Parse(type, value, ignoreCase: true)` / `Convert.ChangeType(value, type, InvariantCulture)`），捕获的异常类型相同（`FormatException`、`InvalidCastException`、`OverflowException`、`ArgumentException`、`TargetInvocationException`，后者取内层异常消息）。返回 `Result.Fail(reason)`，不记日志（由 VM 记）。只有特性显式设置了 Minimum / Maximum 时，才在转换成功后额外做范围检查。由于现有算子都没有设置范围，现有行为不变。

`Parameters/NodeParameterSources.cs`：`static INodeParameterSource For(NodeBase node)`。如果节点自己实现了 `INodeParameterSource`（原生节点）就直接返回它，否则返回 `new ReflectionParameterSource(node)`。

### D9.2 WPF：`ParameterViewModel` 重构（公共属性只增不减；构造函数替换为 `(INodeParameterSource, ParameterDescriptor, log, dialogs)`）

新的构造函数：`ParameterViewModel(INodeParameterSource source, ParameterDescriptor descriptor, Action<string,string>? log = null, IFileDialogService? dialogs = null)`，**替换**旧的 `(NodeBase, PropertyInfo, log)` 构造函数（旧构造函数删除）。唯一的调用方是 `NodeEditorViewModel`；测试里没有直接构造它（已用 grep 确认）。除构造函数外，现有公共属性全部保留、语义不变。

| 成员 | 说明 |
|---|---|
| `Name` | `descriptor.Name`（持久化键，不变） |
| `DisplayName` / `Label` | `Label = Unit 为空 ? DisplayName : $"{DisplayName} ({Unit})"`。现有 C# 参数的 Label 就是 Name，和今天一致 |
| `ToolTip` | Description 加上范围（`范围 [min, max]，步长 s`，数值同样用 `ToString("R", InvariantCulture)`）；都没有时为 `null`，不显示提示（与今天一致） |
| `Kind`、`EditorKind` | `EditorKind` 的取值：Bool → `Bool`；Enum → `Enum`；FilePath → `FilePath`；Int / Double 且 Min、Max 都有值 → `NumericRange`；其余 → `Text` |
| `IsBool` | 保留（`Kind == Bool`） |
| `Text` / `SerializedValue` | get：`source.GetValue(Name)`；set：`TrySet(value)`，之后通知 `Text`、`SerializedValue`、`BoolValue`、`SelectedOption`、`NumericValue` |
| `BoolValue` | 保留现有语义：非 bool 参数读到 false、写入时忽略；bool 参数写入 `"True"` / `"False"` |
| `Options`、`SelectedOption` | Enum 用。get：在 Options 中不区分大小写匹配当前值，匹配不到时返回 null；set：**`if (value is null) return;`**（不调用 `TrySet`、不记日志、不发通知）——WPF `ComboBox` 在 `SelectedItem` 先于 `ItemsSource` 求值、模板拆除或 `ItemsSource` 变化时会把 null 回写到源，这不是用户操作；非 null 时 `TrySet(value)` |
| `Minimum` / `Maximum` / `Step` / `NumericValue` | Slider 用（仅 `EditorKind == NumericRange` 时有意义，此时 Min/Max 必有值）。`NumericValue` get：先按 Invariant 解析当前值，失败再按当前区域性解析，都失败返回 Minimum。set 的算法见下方“NumericValue 写入” |
| `BrowseCommand` | `RelayCommand<object>`，`dialogs?.OpenFile(DisplayName, FileFilter ?? "所有文件 (*.*)\|*.*", 当前值)` 返回非 null 时写入 `Text`。`dialogs` 为 null 时 `CanExecute = false` |
| `Group` | `descriptor.Group`（可为 null）；分组标题 `TextBlock` 的文字来源（D9.4） |
| `ShowGroupHeader` | 声明固定为 `public bool ShowGroupHeader { get => _showGroupHeader; internal set => Set(ref _showGroupHeader, value); }`（`ViewModelBase.Set` 会触发 `PropertyChanged`；`NodeEditorViewModel` 在同一程序集，可访问 `internal set`）。由 `NodeEditorViewModel` 在 `new ParameterViewModel(...)` 之后设置：当前项 `Group` 非空（`!string.IsNullOrEmpty`）、且与上一项的 `Group` 不同（序数比较）时为 true；否则 false。现有 C# 参数都没有 Group，因此恒为 false |

`TrySet(value)`：调用 `source.SetValue(Name, value)`。`Text`/`SerializedValue` 的 setter 收到 null 时**照常**调用 `TrySet`：两种参数源都返回 `Fail("值不能为空")`，VM 记 warning、值不变。TextBox 不会回写 null，这条路径只会由损坏的工程文件（`"Parameters": {"X": null}`）触发，此时给出 warning 是正确的反馈。与今天的差异：今天 string 参数遇到 null 会被静默设为 null，其他类型记 warning；新行为统一为“保留原值并记 warning”，属于修正，不影响任何有效工程。只有 `SelectedOption` 的 null 被静默忽略（见上表），因为那来自 ComboBox 自身而非数据。失败时记 warning，文案与现有逐字相同：`$"参数「{source.OwnerName}.{Name}」输入值「{value}」无法设置为 {descriptor.ValueTypeName}，已保留原值：{result.Error}"`。成功或失败都通知界面刷新，这样界面会回显真实值。

**NumericValue 写入**（滑条唯一的写入口，解决吸附刻度从 Minimum 起算、以及绑定次序导致强制修正值被写回的问题）：

1. 输入 `v` 非有限值时直接 return。
2. 量化：`Step is { } s` 时 `q = Math.Round(v / s, MidpointRounding.AwayFromZero) * s`，再 `q = Math.Round(q, Decimals(s))` 消除二进制浮点噪声（`Decimals(s)` 为 `s.ToString("R", Invariant)` 小数点后的位数，上限 15；例如步长 0.1 时 0.30000000000000004 → 0.3）；无 Step 时 `q = v`。Int 参数随后再 `Math.Round(q, MidpointRounding.AwayFromZero)` 取整。
3. 限制：`q = Math.Clamp(q, Minimum, Maximum)`。
4. 幂等保护：把当前值按 Invariant 解析为 `cur`，如果解析成功且 `cur == q`，**不调用 `TrySet`、不记日志**，只 `OnPropertyChanged(nameof(NumericValue))`，让滑条回到量化后的位置，然后 return。
5. 否则 `TrySet(Kind == Int ? ((long)q).ToString(Invariant) : q.ToString("R", Invariant))`。

示例：步长 0.5、范围 [0.001, 10000]，拖到 5.001 → q = 5 → 存 `"5"`；拖到 0.2 → q = 0 → 限制为 0.001。滑条**不使用** `IsSnapToTickEnabled`（D9.4），刻度只用于显示。文本框输入不经过量化（用户可以输入 2.3），只经过 Codec 的范围检查；量化只约束滑条。

`ParameterEditorKind` 枚举放在 `ViewModels/ParameterEditorKind.cs`，取值 `{ Text, Bool, NumericRange, Enum, FilePath }`。

`IFileDialogService` 增加方法 `string? OpenFile(string title, string filter, string? initialPath)`。`FileDialogService` 用 `Microsoft.Win32.OpenFileDialog` 实现：`CheckFileExists = true`；`initialPath` 所在目录存在时作为 `InitialDirectory`，否则用 `AppContext.BaseDirectory`。

### D9.3 原生节点的参数实现（`NativeOperatorNode : INodeParameterSource`）

- `Descriptors`：解析描述符时就转换好的 `ParameterDescriptor` 列表，各节点实例共享。`ValueTypeName` 按 kind 映射：Int → `"Int"`，Double → `"Double"`，Bool → `"Bool"`，String → `"String"`，Enum → `"Enum"`，FilePath → `"FilePath"`。`OwnerName = typeName`。
- 值缓存 `Dictionary<string,string> _values`，初始为各参数的 `DefaultValue`（已经规范化）。
- `SetValue`：`value is null` 返回 `Fail("值不能为空")`；未知名称返回 `Fail("未知参数")`；然后 `ParameterValueCodec.Normalize`，失败直接返回 Fail；成功时在 `_paramsGate` 内写入缓存，返回 Ok。
- 推送：`_pushed` 是 `Dictionary<string,string>`，记录“已经成功推送给**当前**原生实例的值”。`sz3d_create` 成功时 `_pushed` 被**清空**（不假设原生成员初值等于描述符 default，因为手写 ABI 的 DLL 或格式化差异都可能让二者不一致）。每次执行时，按 D6 的锁顺序取得 `_values` 快照，对 `Descriptors` 顺序中每一项：`_pushed` 中没有该项，或值不同，就调用 `sz3d_set_param`。所以**首次执行推送全部 N 个参数，之后只推送改动项**。成功一项就更新 `_pushed` 中的这一项。如果原生拒绝（例如 C# 预校验之外的原生规则），执行失败，报 `NativeOperatorException(SZ3D_E_INVALID_PARAM_VALUE, "参数 X：…")`。缓存值保留不动，用户修改后下次执行会重试。
- 原生实例**惰性创建**：第一次执行时在后台线程调用 `sz3d_create`。好处是画布上的节点不占原生资源；`sz3d_create` 失败只影响该节点的执行，不影响建图和加载工程。

**不变量与归属**：“界面显示的值 == 原生实例执行时使用的值”由**宿主 `NativeOperatorNode`** 负责（首次全量推送 + 之后差异推送，不依赖原生侧任何初值约定），因为只有宿主同时看得到缓存和实例生命周期。参数值的合法性最终由**原生 SDK** 判定（`set_param`），因为算子拥有自己的语义。C# 侧的 `ParameterValueCodec` 按同一份描述符预校验，目的是让 UI 立即反馈。两边规则同源（都来自描述符），所以正常情况下推送不会失败。

### D9.4 WPF 视图

新增文件：

- `Views/Parameters/ParameterEditors.xaml`（ResourceDictionary）：5 个带 `x:Key` 的 `DataTemplate`，`DataType` 均为 `vm:ParameterViewModel`。外层布局与现在相同：`Grid` 两列（`Auto MinWidth=70` / `*`），`Margin="0 3"`。

  第 0 列放标签 `TextBlock`：`Text="{Binding Label}"`，`ToolTip="{Binding ToolTip}"`，`VerticalAlignment="Center"`，`Foreground="{DynamicResource PrimaryForeground}"`，`Margin="0 0 8 0"`，`TextTrimming="CharacterEllipsis"`（与现有模板 L521–523 的属性逐一对应，只是 `Text` 改绑 `Label`、`Foreground` 改用 `DynamicResource`、新增 `ToolTip`）。

  每个模板的根元素是一个 `StackPanel`（无 Margin），依次包含：分组标题 `TextBlock`、上述 `Grid Margin="0 3"`。分组标题**写死为下面的形式**——仓库没有任何 `IValueConverter`/`BooleanToVisibilityConverter`（已 grep），惯例是 `Style` + `DataTrigger`（见现有参数模板），默认 `Collapsed` 保证 C# 参数（`ShowGroupHeader` 恒为 false）不会多出空行，布局与今天逐像素一致：

  ```xml
  <TextBlock Text="{Binding Group}" Foreground="{DynamicResource MutedForeground}" Margin="0 6 0 2">
    <TextBlock.Style>
      <Style TargetType="TextBlock">
        <Setter Property="Visibility" Value="Collapsed"/>
        <Style.Triggers>
          <DataTrigger Binding="{Binding ShowGroupHeader}" Value="True">
            <Setter Property="Visibility" Value="Visible"/>
          </DataTrigger>
        </Style.Triggers>
      </Style>
    </TextBlock.Style>
  </TextBlock>
  ```

  为避免 5 个模板各写一份，这段放在字典里作为 `x:Key="ParameterGroupHeaderStyle"` 的 `Style`（`TargetType="TextBlock"`，内容同上），各模板用 `<TextBlock Text="{Binding Group}" Style="{StaticResource ParameterGroupHeaderStyle}" Foreground=… Margin=…/>` 引用；字典中该 Style 声明在 5 个模板之前（`StaticResource` 只能向前查找）。

  - `TextEditorTemplate`：`TextBox Grid.Column="1" Text="{Binding Text}" VerticalAlignment="Center" HorizontalAlignment="Stretch"`，不设置 Style，Dark.xaml 的隐式 TextBox 样式自动生效。这与现在 `BasedOn` 隐式样式的效果相同。
  - `BoolEditorTemplate`：`CheckBox Grid.Column="1" IsChecked="{Binding BoolValue}" VerticalAlignment="Center" HorizontalAlignment="Right"`，`Foreground` 与现在相同，显式设置 `Style`：`<Style TargetType="CheckBox"/>`。这和现在“显式 Style、无 BasedOn”的写法一样，外观保持一致。
  - `NumericRangeEditorTemplate`：第 1 列是 `StackPanel`，里面放 `TextBox Text="{Binding Text}"` 和 Slider。Slider 的特性**必须按以下顺序书写**（XAML 按书写顺序设置属性，保证 Minimum/Maximum 先于 Value 生效，避免 Value 被默认 Maximum=10 强制修正后写回）：

    ```xml
    <Slider Minimum="{Binding Minimum, Mode=OneTime}"
            Maximum="{Binding Maximum, Mode=OneTime}"
            SmallChange="{Binding Step, Mode=OneTime, TargetNullValue=1}"
            TickFrequency="{Binding Step, Mode=OneTime, TargetNullValue=1}"
            Value="{Binding NumericValue, Mode=TwoWay}"
            Foreground="{DynamicResource PrimaryForeground}"
            AutomationProperties.Name="{Binding Label}"/>
    ```

    不设置 `IsSnapToTickEnabled`（WPF 的刻度从 Minimum 起算，吸附会得到 5.001 这类值）；量化由 `NumericValue` setter 完成（D9.2）。即便出现写回，第二道防线是 setter 中的限制与幂等保护；第三道是 D15 中的 STA 模板实例化测试，用来证明加载模板时不会改写参数值。

    **固定回退方案**（DataTemplate 中各绑定在 DataContext 继承下来之后才激活，激活顺序不保证等于特性书写顺序；如果 D15 的 STA“不写回”测试失败，实现者**直接切换到此方案**，不再另行设计）：Slider 改用静态范围，不再绑定 Min/Max：

    ```xml
    <Slider Minimum="0" Maximum="1"
            SmallChange="{Binding NormalizedStep, Mode=OneTime}"
            LargeChange="{Binding NormalizedStep, Mode=OneTime}"
            TickFrequency="{Binding NormalizedStep, Mode=OneTime}"
            Value="{Binding NormalizedValue, Mode=TwoWay}"
            Foreground="{DynamicResource PrimaryForeground}"
            AutomationProperties.Name="{Binding Label}"/>
    ```

    VM 增加两个属性（仅 `EditorKind == NumericRange` 时有意义，此时 `Max > Min` 由描述符校验保证；`Max == Min` 时两者分别返回 0 和 1、setter 直接写 `Min`）：
    - `NormalizedValue`：get `(NumericValue - Minimum) / (Maximum - Minimum)`，结果 `Math.Clamp` 到 [0, 1]；set `NumericValue = Minimum + v * (Maximum - Minimum)`，之后仍走 D9.2 的量化 → 限制 → 幂等流程。
    - `NormalizedStep`：`Step / (Maximum - Minimum)`，`Step` 为 null 时为 `0.01`。
    - 两者都在 `NumericValue` 的变更通知处一并 `OnPropertyChanged`。

    静态 0–1 范围下，绑定激活前 Slider 的 Value 默认 0 落在范围内，不会触发强制修正，因此不存在写回。切换后 D15 的 STA 测试同样必须通过，并增加两条 VM 用例：`NormalizedValue = 0.5`、范围 [0, 10]、步长 0.5 → 存 `"5"`；`NormalizedValue` 读值在当前值 `"5000"`、范围 [0.001, 10000] 时约为 0.5。Dark.xaml 没有隐式 Slider 样式，**接受系统默认外观**，只设置 `Foreground` 使刻度颜色跟随主题。
  - 所有模板中 Label 的 `Foreground` 用 `DynamicResource`（现 MainWindow 内联模板用 `StaticResource`；在独立字典中 `DynamicResource` 更稳妥，且换主题时能跟随，外观在默认主题下相同）。
  - `EnumEditorTemplate`：`ComboBox ItemsSource={Binding Options} SelectedItem={Binding SelectedOption}`，使用 Dark.xaml 的隐式 ComboBox 样式。
  - `FilePathEditorTemplate`：第 1 列是 `DockPanel`，右侧 `Button Content="…" Width="24" Command={Binding BrowseCommand}`，`ToolTip="浏览"`，其余是 `TextBox Text={Binding Text}`。

  所有编辑控件都设置 `AutomationProperties.Name="{Binding Label}"`，浏览按钮设置 `AutomationProperties.Name="浏览文件"`。

- `Views/Parameters/ParameterEditorTemplateSelector.cs`：`DataTemplateSelector`（View 层，可以引用 `System.Windows.Controls`）。5 个 `DataTemplate` 属性，`SelectTemplate` 按 `vm.EditorKind` 返回对应模板，item 不是 `ParameterViewModel` 时返回 null。字典里声明一个实例 `x:Key="ParameterEditorSelector"`，它的 5 个属性用 `StaticResource` 引用同一字典中的模板，所以**字典中的声明顺序必须是：先 `ParameterGroupHeaderStyle`，再 5 个 `DataTemplate`，最后才是选择器实例**（`StaticResource` 只能向前查找）。`MutedForeground` 只在 Dark.xaml 中定义（Light.xaml 没有），`DynamicResource` 找不到时使用默认前景色，不报错，可以接受。

`App.xaml`：在 `MergedDictionaries` 中，**在 `Themes/Dark.xaml` 之后**追加 `<ResourceDictionary Source="Views/Parameters/ParameterEditors.xaml"/>`。`ThemeManager` 替换的是索引 0，所以这一项必须在后面；模板里的画刷用 `DynamicResource`，换主题时会自动跟随。

`MainWindow.xaml`：**只改一处**，即属性面板中从 `<ItemsControl ItemsSource="{Binding Parameters}">` 开始、到与之配对的 `</ItemsControl>` 结束的**整个元素**（包括其中的 `<ItemsControl.ItemTemplate>`），改为 `<ItemsControl ItemsSource="{Binding Parameters}" ItemTemplateSelector="{StaticResource ParameterEditorSelector}"/>`。以内容定位，不以行号定位：v2 修订时（本机实读）该元素位于 L514–L555，前一行是 `<TextBlock Text="{Binding Title}" … Margin="0 0 0 10"/>`，后一行是 `</StackPanel>`；v1 和评审中写的 L559/L560 已不准确。做法见 D13。

C# 枚举改为下拉框（FR-5.6）的理由：需求要求两种来源“产出相同的编辑器”，而 C++ 枚举必须用下拉框。现有唯一的 C# 枚举参数是 `Camera2DConnectNode.Pattern`，它的持久化值是枚举名，与 `ComboBox` 选项一致，旧工程加载不受影响。唯一的行为差异是：以前可以在文本框里输入枚举的数值（例如 `1`），现在不能。如果工程文件里存的是数值，`SetValue` 走 `Enum.Parse` 仍能接受，加载不受影响。

## D10. C# 桥接：执行流程与错误处理

### D10.1 `NativePluginLibrary`（实现 `INativeOperatorLibrary`）

`unsafe sealed class`，持有 `nint _handle` 和 8 个 `delegate* unmanaged<...>` 函数指针。

`static Result<NativePluginLibrary> TryLoad(string path)` 的步骤：
1. 加载。使用会抛异常的 `NativeLibrary.Load`，因为 `TryLoad` 失败时只返回 false、不给原因，而 `Marshal.GetLastPInvokeErrorMessage()` 只对 `SetLastError=true` 的 P/Invoke 有意义：
   ```csharp
   nint h;
   try { h = NativeLibrary.Load(path); }
   catch (Exception ex)   // try 内只有 NativeLibrary.Load 一个调用；对文本文件抛出的具体类型（通常为 BadImageFormatException）未实测，统一捕获以保证消息前缀确定
   {
       return Result<NativePluginLibrary>.Fail($"C++ 算子库加载失败 {Path.GetFileName(path)}：{ex.Message}");
   }
   ```
   这里捕获全部异常是安全的：try 块只包住 `NativeLibrary.Load`，失败即“未加载”，无需清理；消息包含 `ex.Message` 并由调用方记 error，不属于空吞。步骤 2 之后的意外异常不在此捕获，交给 `NativeOperatorProvider` 的逐文件 try/catch（D10.3 “单个文件处理中的意外异常”一行）。
2. 用 `TryGetExport` 取 8 个导出；
3. 检查 `sz3d_abi_version() == NativeAbiConstants.AbiVersion`（1）；
4. 调 `sz3d_describe` 得到 `byte* p`。p 为 NULL 视为失败（原因取 `sz3d_last_error`）。否则**有界逐字节扫描** NUL：`int len = 0; while (len < NativeAbiConstants.MaxDescriptorBytes && p[len] != 0) len++;`（`MaxDescriptorBytes = 1 << 20`），`len == MaxDescriptorBytes` 视为“描述符超过 1 MiB 或未以 NUL 结尾”而失败；否则 `Marshal.PtrToStringUTF8((nint)p, len)` 拷贝。这样不会先读完一个可能无界的字符串。这里刻意用标量循环，不用 `new ReadOnlySpan<byte>(p, 1 << 20).IndexOf(0)`：后者对一个并非真有 1 MiB 的内存块构造 span，向量化搜索可能越过 NUL 读到字符串之后的未映射页。启动时只执行一次，标量扫描的开销可以忽略。不以 NUL 结尾的不合规 DLL 属于 D16 的“原生 bug”类风险。

步骤 2–4 任何一步失败都会 `NativeLibrary.Free(h)` 并返回 Fail。

公开方法：`Describe()`、`Create(string typeName)` → `Result<NativeOperatorHandle>`、`SetParam(handle, name, value)`、`Execute(handle, ReadOnlySpan<NativeValue>, int* cancelFlag)`、`GetOutput(handle, index, out NativeValue)`。返回值都是 `NativeCallResult`，`LastError()` 在内部调用。

UTF-8 入参的处理：`Utf8Buffer` 是一个 `ref struct`，长度不超过 512 字节时用 `stackalloc`，更长时从 `ArrayPool<byte>` 租用，末尾补 NUL，用 `fixed` 取指针。

`INativeOperatorLibrary` 接口的存在是为了在单元测试里用 fake 替代真实 DLL（D15）。

### D10.2 `NativeOperatorNode.ExecuteAsync(ctx, cancellationToken)`

1. `cancellationToken.ThrowIfCancellationRequested()`。
2. **在调用线程上**，按声明顺序收集输入：`try { v = ctx.GetInput<object>(port) } catch (InvalidOperationException) { v = null }`。
   - 必需端口为 null 时，抛 `InvalidOperationException($"输入端口 '{port}' 没有数据。")`（与 `UiContext` 的文案一致）。
   - 运行时类型和端口类型不符时，抛 `InvalidOperationException($"输入端口 '{port}' 类型应为 {T}，实际为 {actual}")`。
3. `var outputs = await Task.Run(() => RunNative(inputs, cancellationToken), cancellationToken);`
4. 回到调用方上下文后，对**每一个**声明的输出端口都写入（NONE → null），不跳过任何端口。

**为什么必须全部写入**：`PortId` 是 `record struct PortId(Guid NodeId, string PortName)`（`GraphModel.cs` L7），不区分方向；`NodeEditorViewModel.ExecuteAsync` 先把上游值写到 `store[conn.InputPort]`，`UiContext.SetOutput` 再写 `store[new PortId(node.Id, portName)]`。示例算子的输入和输出同名（如 `PointCloud` → `PointCloud`），同一个键先存输入、后存输出。如果“不写”，下游和 `ExtractOutputs` 读到的就是**上游输入值**。失败路径同理，所以失败时也要把全部输出键清成 null。

步骤 1–4 的完整形态（步骤 1 的取消、步骤 2 的“缺少输入”异常也走 catch，因为此时同名键里同样残留着输入值）：

```csharp
object?[] outputs;
try
{
    cancellationToken.ThrowIfCancellationRequested();                   // 步骤 1
    var inputs = CollectInputs(ctx);                                    // 步骤 2
    outputs = await Task.Run(() => RunNative(inputs, cancellationToken), cancellationToken);  // 步骤 3
}
catch
{
    foreach (var p in _type.Outputs) ctx.SetOutput<object?>(p.Name, null);   // 清掉同名输入残留
    throw;                                                               // 原异常（含 OCE）原样抛出
}
for (var i = 0; i < _type.Outputs.Count; i++)                           // 步骤 4
    ctx.SetOutput<object?>(_type.Outputs[i].Name, outputs[i]);           // NONE → null，覆盖同名输入键
```

catch 块只做清理并 `throw;`，不记日志（日志由 `NodeEditorViewModel` 的现有失败路径统一记，不重复）。`catch` 运行在调用方上下文（`await` 未用 `ConfigureAwait(false)`），可以安全访问 `UiContext` 的 store。写入 null 之后：`UiContext.GetInput` 读到 null 时抛“输入端口 'X' 没有数据。”，`ExtractOutputs` 的 `switch` 不匹配 null，都符合预期。

字段：`private NativeOperatorHandle? _handle;`、`private int _disposed;`（0/1，用 `Volatile` 读写）、`private readonly Lock _gate = new();`、`private readonly Lock _paramsGate = new();`。

`RunNative` 在线程池上执行，全部在 `lock (_gate)` 内完成。**任何使用 `sz3d_operator*` 的原生调用都在 `DangerousAddRef` 之后**：

```text
RunNative(inputs, cancellationToken)   // 持 _gate
  1. if (Volatile.Read(ref _disposed) != 0) throw new ObjectDisposedException(...)
  2. handle = Volatile.Read(ref _handle)
     if (handle is null):
        r = _library.Create(typeName)                 // sz3d_create；句柄尚未对外可见，无需 AddRef
        失败 → throw NativeOperatorException(r.Status, r.Error)
        handle = r.Value; _pushed.Clear()
        Interlocked.Exchange(ref _handle, handle)      // 全栅栏：保证下一行对 _disposed 的读不会被重排到写之前
        if (Volatile.Read(ref _disposed) != 0):        // Dispose 在 Create 期间发生
            Interlocked.Exchange(ref _handle, null)?.Dispose(); throw new ObjectDisposedException(...)
  3. bool added = false
     try {
       handle.DangerousAddRef(ref added)               // 句柄已被 Dispose 时抛 ObjectDisposedException，未触碰原生指针
  4.   推送参数（D9.3）→ NativeInputMarshaller 构建 PinnedInputs（IDisposable：GCHandle、解码出的 Mat、UTF-8 缓冲）
       → 分配取消标志并注册回调 → Execute → 成功时 NativeOutputReader 逐个 GetOutput 并拷贝成托管对象
         （点云拷贝成数组，图像编码为 PNG，字符串用 PtrToStringUTF8 拷贝）
     } finally {
       依次：释放取消注册、释放标志、释放 PinnedInputs；if (added) handle.DangerousRelease()
     }

Dispose()   // 不取 _gate，不阻塞；可从 UI 线程在执行中调用
  if (Interlocked.Exchange(ref _disposed, 1) != 0) return
  Interlocked.Exchange(ref _handle, null)?.Dispose()  // 执行中则引用计数 > 0，sz3d_destroy 推迟到 DangerousRelease
```

竞态分析：(a) Dispose 发生在步骤 3 之前：步骤 2 的二次检查或步骤 3 的 `DangerousAddRef` 抛 `ObjectDisposedException`，原生指针未被使用；(b) Dispose 发生在步骤 3 之后：`SafeHandle.Dispose` 只减少引用计数并标记关闭，`sz3d_destroy` 由 finally 中的 `DangerousRelease` 触发，严格晚于本次执行的最后一个原生调用；(c) Dispose 发生在 `Create` 期间：两边都是“先写自己的标志/句柄（带全栅栏的 `Interlocked.Exchange`），再读对方的”，因此至少有一方能看到对方的写入——要么 Dispose 的 `Exchange` 取到新句柄并释放，要么 RunNative 的二次检查看到 `_disposed` 并释放；新句柄不会只靠终结器回收，也不会被释放两次（`SafeHandle.Dispose` 幂等）。`_pushed` 只在 `_gate` 内访问。

### D10.3 错误处理一览

| 操作 | 失败条件 | 可恢复？ | 调用方得到 | 日志 |
|---|---|---|---|---|
| 扫描目录 | `plugins/native` 不存在（目录按 D11 由 `context.BaseDirectory` 或显式目录决定） | 是（正常情况） | 空列表 | info：“未找到 C++ 算子目录 {dir}，跳过” |
| 扫描目录 | 进程不是 x64 | 是 | 空列表 | warning：“C++ 算子仅支持 x64 进程，已跳过” |
| 加载 DLL | `NativeLibrary.Load` 抛任何异常（通常为 `DllNotFoundException` / `BadImageFormatException`：不是 PE 文件、位数不符、依赖缺失） | 是，跳过该 DLL（未加载成功，无需 Free） | 不注册 | error：“C++ 算子库加载失败 {fileName}：{ex.Message}” |
| 单个文件处理中的意外异常 | `NativeOperatorProvider` 对每个文件的处理包在 `try/catch (Exception ex)` 中（实现 bug 或未预料的运行时异常） | 是，跳过该文件；已加载的句柄 Free | 不注册 | error：“处理 C++ 算子库 {fileName} 时发生意外错误：{ex}” |
| 取导出 | 缺少任一导出 | 是，Free 后跳过 | 不注册 | error：“{file} 不是有效的 Sz3D C++ 算子库：缺少导出 {name}” |
| ABI 版本 | 不等于 1 | 是，Free 后跳过 | 不注册 | error：“{file} ABI 版本 {v} 与宿主 1 不兼容” |
| 描述 | `sz3d_describe` 返回 NULL，或长度超过 1 MiB | 是，Free 后跳过 | 不注册 | error：“{file} 自描述失败：{last_error}” |
| 解析描述符 | JSON 非法，或插件级字段非法（pluginId、abiVersion、operators 缺失） | 是，Free 后跳过 | 不注册 | error：“{file} 描述符无效：{原因}（JSON 路径）” |
| 解析描述符 | 某个算子非法（名称、端口类型、参数 kind、默认值、选项、范围） | 是，只跳过该算子 | 其余算子照常注册 | warning：“{pluginId}:{typeName} 已跳过：{原因}” |
| 注册 | pluginId 与已加载的插件重复 | 是，跳过后者并 Free（未注册任何算子，D3） | 不注册 | error：“pluginId {id} 重复（{file}），已跳过” |
| 注册 | 描述符中的算子全部被逐个跳过 | 是，Free（D3） | 不注册 | 各算子的 warning，外加 error：“{file} 没有可用的算子，已跳过” |
| 注册 | TypeId 与目录中已有项重复 | 是，跳过后者 | 不注册 | warning（由 `OperatorCatalogBuilder` 记录） |
| `IDynamicOperatorProvider` 本身抛异常 | 实现有 bug | 是 | 该 provider 贡献为空 | error：“动态算子提供者 {type} 失败：{ex}” |
| 设参（UI） | 规范化失败或未知参数 | 是，值保持不变 | `Result.Fail(reason)` | warning（由 VM 记，文案见 D9.2） |
| 执行：缺少输入或类型不符 | 上游无数据，或连到了错误类型的端口 | 是，本次执行失败 | 抛 `InvalidOperationException` | `NodeEditorViewModel` 记 error：“{节点} 执行失败: …”，节点状态为 Error |
| 执行：图像格式不支持或解码失败 | 非 8 位、通道数不是 1/3/4，或数据为空、不可解码 | 是 | 抛 `NativeOperatorException(SZ3D_E_INPUT_TYPE_MISMATCH, …)` | 同上 |
| 执行：点云数组长度不一致 | 上游数据不合法 | 是 | 抛 `NativeOperatorException(SZ3D_E_INPUT_TYPE_MISMATCH, …)` | 同上 |
| 执行：`sz3d_create` 失败 | 类型未注册（描述与实现不一致）或构造函数抛异常 | 是，下次执行会重试 | 抛 `NativeOperatorException(status, last_error)` | 同上 |
| 执行：推送参数被拒绝 | 原生侧额外校验不通过 | 是，用户改参后重试 | 抛 `NativeOperatorException(SZ3D_E_INVALID_PARAM_VALUE, "参数 {name}：{msg}")` | 同上 |
| 执行：`sz3d_execute` 返回 CANCELLED | 令牌被取消 | 是 | 抛 `OperationCanceledException` | `NodeEditorViewModel` 记为执行失败（现有行为；ExecutionEngine 未接入） |
| 执行：返回其他错误码 | C++ 抛异常或算子报错 | 是 | 抛 `NativeOperatorException` | 同上，例如“执行失败: [SZ3D_E_EXECUTION_FAILED] boom” |
| 执行：输入点云可选组不完整 | `R/G/B` 或 `NX/NY/NZ` 只有部分非 null（D4.2） | 是 | 抛 `NativeOperatorException(SZ3D_E_INPUT_TYPE_MISMATCH, "点云颜色数组不完整（R/G/B 必须同时提供）")`（法向同理）；`sz3d_execute` 不被调用 | 同上 |
| 执行：输出不合法 | 见下方“输出校验规则”，任一不满足 | 是 | 抛 `NativeOperatorException(SZ3D_E_INTERNAL, "C++ 算子输出 '{port}' 无效：{具体原因}")`；经 D10.2 的 catch 路径，全部输出键被清为 null | 同上 |
| 执行：Int 输出超出 `int` 范围 | 原生 `SZ3D_VALUE_INT` 输出的 `i64` 不在 `[int.MinValue, int.MaxValue]` 内（C# 端口类型为 `int`） | 是 | 抛 `NativeOperatorException(SZ3D_E_INTERNAL, "C++ 算子输出 '{port}' 无效：整数 {v} 超出 Int32 范围")` | 同“输出不合法”一行 |
| 执行：节点已释放 | 删除节点后又触发执行 | 是 | 抛 `ObjectDisposedException` | 同上 |
| 释放 | `sz3d_destroy` 内部出错 | 是（SDK 吞掉） | 无 | 无（只写 `last_error`，宿主不读） |
| 原生访问冲突或栈溢出 | C++ 算子 bug | **否（致命）** | 进程崩溃 | `CrashLogger` 无法捕获。见 D16 |

**输出校验规则**（`NativeOutputReader` 负责，在 `sz3d_get_output` 返回 `SZ3D_OK` 之后、任何拷贝或 `Mat.FromPixelData` / `ImEncode` / `PtrToStringUTF8` **之前**逐项检查；所有乘法用 `long` 计算）。由宿主负责的理由：越界读取会发生在宿主代码（OpenCV 包装、`ReadOnlySpan` 拷贝）中，校验成本很低：

```text
通用：value.type 必须等于该输出端口在描述符中声明的类型，或为 NONE（NONE → null，不再检查其余字段）
图像：width > 0 && height > 0
      format ∈ {GRAY8=1, BGR8=2, BGRA8=3}（channels 分别为 1/3/4）
      data != NULL
      (long)stride_bytes >= (long)width * channels
      (long)stride_bytes * height <= int.MaxValue
点云：count >= 0 && count <= Array.MaxLength
      count > 0 时 x、y、z 均非 NULL
      颜色组 r/g/b 同时为 NULL 或同时非 NULL；法向组 nx/ny/nz 同理
字符串：str != NULL（NULL 视为非法；空串用 "" 表示）；随后用与 D10.1 相同的有界标量扫描（上限 16 MiB）求长度，超限视为非法
Bool：boolean ∈ {0, 1}，其他值视为非法
Int：i64 ∈ [int.MinValue, int.MaxValue]（见上表“Int 输出超出范围”一行，文案沿用）
Double：不限制（NaN/Inf 原样输出，与 C# double 端口语义一致）
```

`{具体原因}` 的文案取值（固定，便于测试断言）：“宽高必须为正数（{w}×{h}）”、“未知图像格式 {format}”、“像素指针为空”、“步长 {stride} 小于 {width}×{channels}”、“图像尺寸过大”、“点数 {count} 超出范围”、“坐标指针为空”、“颜色数组不完整”、“法向数组不完整”、“字符串指针为空”、“字符串过长”、“布尔值 {v} 非法”、“类型 {actual} 与声明的 {declared} 不符”。

`NodeLibrary` 的诊断信息进入日志面板：`MainViewModel` 构造完成后，把 `NodeLibrary.Diagnostics` 逐条追加到 `Logs`，channel 为 `"rvs_kernel"`。顺带把 `NodeLibrary.ScanPlugins` 里现有的两个空 `catch` 改为记录诊断（编码规范要求，改动很小）。

成功加载每个原生插件后记一条 info，文案**唯一定义于此**：`$"C++ 算子库 {pluginId} {version} 已加载，算子数量={n}（{fileName}）"`，其中 `fileName = Path.GetFileName(path)`。验收 5 和测试用 `Contains("C++ 算子库 sz3d.native.algorithms 1.0.0 已加载，算子数量=4")` 匹配前半句。

### D10.4 描述符校验规则（`NativeDescriptorParser`，输入来自不受信任的 DLL）

| 字段 | 必需 | 规则 | 失败级别 |
|---|---|---|---|
| `abiVersion` | 是 | 等于 1 | 插件 |
| `pluginId` | 是 | `^[a-z0-9]+(\.[a-z0-9_-]+)*$`，长度不超过 128。全小写，因此不会与 C# 的 `Sz3D.Plugins.*:` TypeId 冲突 | 插件 |
| `pluginName` | 否 | 长度不超过 128，缺省用 pluginId | — |
| `version` | 否 | 长度不超过 32，缺省 `"1.0.0"` | — |
| `operators` | 是 | 数组，元素个数 1–1024 | 插件 |
| `typeName` | 是 | `^[A-Za-z_][A-Za-z0-9_]{0,63}$`，插件内唯一 | 算子 |
| `displayName` | 否 | 长度不超过 64，缺省用 typeName | — |
| `category` | 否 | 长度不超过 64，缺省 `"C++ 算子"` | — |
| `description` | 否 | 长度不超过 1024 | — |
| `inputs` / `outputs` | 否（缺省为空） | 每组不超过 32 个；`name` 规则同 typeName，同一方向内唯一；`type` 必须在已知集合内；`optional` 只对输入有效 | 算子 |
| `parameters` | 否 | 不超过 128 个；`name` 规则同 typeName，唯一；`kind` 必须在已知集合内 | 算子 |
| `default` | 否 | 缺省时由解析器推导：int / double 为 `min`，没有 min 时为 0（再限制到 max）；bool 为 False；enum 为第一个选项；string / filePath 为 ""。给出或推导的值都必须能通过 `ParameterValueCodec.Normalize`，存入 `ParameterDescriptor.DefaultValue` 的是规范化后的结果，因此原生描述符的 `DefaultValue` 永不为 null。这个值只用于**宿主侧**缓存初值（新节点、旧工程缺该参数时）；宿主不假设它等于原生成员初值，首次执行会全量推送（D9.3），所以缺省推导不会造成界面与执行不一致。SDK 生成的描述符总是带 `default` | 算子 |
| `min` / `max` / `step` | 否 | 必须是有限值；min ≤ max；step > 0；int 的 min / max 必须是整数，且在 `int64` 范围内 | 算子 |
| `options` | enum 时必需 | 1–256 项，非空，不区分大小写唯一，每项长度不超过 64 | 算子 |
| `unit` / `group` | 否 | 长度不超过 32 | — |
| `fileFilter` | 否 | 只对 filePath 有效，长度不超过 512，`\|` 分段数为偶数 | 算子 |

整个 JSON：`JsonSerializerOptions { PropertyNamingPolicy = CamelCase, MaxDepth = 16 }`，未知字段忽略。

## D11. 发现与注册（`NodeLibrary` 改动）

把 `NodeLibrary.ScanPlugins` 的核心逻辑提取到新的 `Services/OperatorCatalogBuilder.cs`，便于测试：

```csharp
internal static (IReadOnlyList<OperatorDescriptor> Operators, IReadOnlyList<OperatorDiagnostic> Diagnostics)
    Build(IEnumerable<Assembly> assemblies, IEnumerable<IDynamicOperatorProvider> providers, string baseDirectory)
```

`Build` 本身**不做** provider 类型发现，只消费传入的实例。处理步骤：
1. 用反射收集 `assemblies` 中的 `[NodeType]` 算子（现有逻辑不变）；
2. 对 `providers` 中每个实例调用 `DiscoverOperators(new OperatorDiscoveryContext(baseDirectory, diagnostics.Add))`，每个 provider 单独 `try/catch (Exception ex)`，异常记 error。返回的 `NodeTypeDescriptor` 映射为 `OperatorDescriptor(TypeId, Category, Name, Description, IsPhase2, Factory)`；
3. 按 TypeId 去重，C# 反射算子在前、provider 结果在后，先到先得，重复项记 warning。这样保证 `LoadProjectFile` 里 `ToDictionary(o => o.TypeId)` 不会抛异常。

**provider 发现归 `NodeLibrary`**：新增私有方法 `DiscoverProviders(IEnumerable<Assembly>)`，只接受满足全部条件的类型：`type.IsPublic`（顶层 public，嵌套类型不算）、非抽象、非泛型定义、有公开无参构造函数、实现 `IDynamicOperatorProvider`。实例化失败（构造函数抛异常）时记 error 并跳过该类型。`GetTypes()` 的异常处理沿用现有写法（NodeLibrary.cs L54–56：`ReflectionTypeLoadException` 取 `ex.Types` 中非 null 的部分），把 L56 的裸 `catch { continue; }` 改为 `catch (Exception ex)` 记 warning 后 `continue`，L46 的 `Assembly.LoadFrom` 裸 catch 改为记 error 后继续（编码规范要求，见 D10.3 末段）。这段逻辑提取为 `OperatorCatalogBuilder.SafeGetTypes(Assembly, Action<OperatorDiagnostic>)`（internal static），`Build` 的步骤 1 和 `NodeLibrary.DiscoverProviders` 都调用它；同一程序集被枚举两次，启动时开销可以忽略；为避免同一条 warning 出现两次，`DiscoverProviders` 传入的是丢弃型 reporter（`_ => { }`），由 `Build` 负责上报。然后调用 `OperatorCatalogBuilder.Build(assemblies, providers, AppContext.BaseDirectory)`。

**测试隔离约束**（`NodeLibrary` 扫描的是 `AppDomain.CurrentDomain.GetAssemblies()`，测试程序集也在其中，NodeLibrary.cs L51）：
1. WPF.Tests 中的 fake provider 一律声明为 `internal sealed class`，以实例直接传给 `Build`。`NodeLibrary` 只实例化顶层 public 的 provider 类型，所以这些 fake 永远不会进入静态的 `NodeLibrary.Operators`。
2. WPF.Tests（以及会被同一进程加载的任何测试程序集）中所有测试专用的 `NodeBase` 子类（如 `BlockingNode`）**一律不加 `[NodeType]`**，统一通过手工构造的 `OperatorDescriptor(TypeId: "test:Blocking", …, Factory: () => node)` 传给 `Editor.AddOperator`。
3. `OperatorCatalogBuilderTests` 中“C# 反射算子优先于 provider”的用例**不在测试程序集里定义带 `[NodeType]` 的类型**，而是把真实插件程序集 `typeof(GaussianBlurNode).Assembly` 传给 `Build`，并让 fake provider 返回一个与真实 TypeId 相同的描述符（`"Sz3D.Plugins.Algorithms:GaussianBlurNode"`），断言保留的是反射项（Factory 产出 `GaussianBlurNode`）且记一条 warning。
4. 在 1–3 成立的前提下，守护用例断言两点：`NodeLibrary.Operators` 中没有任何 TypeId 以测试程序集名（`typeof(当前测试类).Assembly.GetName().Name + ":"`）开头；也不含任何 fake provider 产出的 TypeId。

`NodeLibrary` 的惰性状态改为线程安全（新测试会在 xUnit 按测试类并行时并发首次访问；现有 `_operators ??= ScanPlugins()` 可能扫描两次，并让 `Operators` 与 `Diagnostics` 来自不同的扫描）：

```csharp
private static readonly Lazy<(IReadOnlyList<OperatorDescriptor> Operators, IReadOnlyList<OperatorDiagnostic> Diagnostics)> _catalog =
    new(Scan, LazyThreadSafetyMode.ExecutionAndPublication);
private static readonly Lazy<IReadOnlyList<OperatorGroup>> _groups =
    new(BuildGroups, LazyThreadSafetyMode.ExecutionAndPublication);

public static IReadOnlyList<OperatorDescriptor> Operators => _catalog.Value.Operators;
public static IReadOnlyList<OperatorDiagnostic> Diagnostics => _catalog.Value.Diagnostics;
public static IReadOnlyList<OperatorGroup> Groups => _groups.Value;
```

`Scan()` 依次执行：加载 `Sz3D.Plugins.*.dll`（现有逻辑，裸 catch 改为记 error）、`DiscoverProviders`、`OperatorCatalogBuilder.Build(...)`，返回元组。`BuildGroups` 读取 `Operators`（即 `_catalog.Value`），不会形成 Lazy 递归。`ExecutionAndPublication` 下 `Scan` 若抛异常会被缓存并在每次访问时重抛；`Scan` 的每一步都已逐项 try/catch，正常不会抛出，这一语义可以接受。公共属性名与类型不变，现有调用方无需修改。

`NativeOperatorProvider` 有两个构造函数，目录来源**只有一处生效**：公开无参构造函数不固定目录（字段 `_directory = null`），`DiscoverOperators` 在调用时用 `Path.Combine(context.BaseDirectory, "plugins", "native")`；`NativeOperatorProvider(string directory)`（供测试使用）显式指定目录，此时**忽略** `context.BaseDirectory`。即 `var dir = _directory ?? Path.Combine(context.BaseDirectory, "plugins", "native");`。`NodeLibrary` 传入的 `BaseDirectory` 是 `AppContext.BaseDirectory`。扫描 `Directory.EnumerateFiles(dir, "Sz3D.Native.*.dll", SearchOption.TopDirectoryOnly)`，按文件名排序，保证注册顺序确定。

生成的 `NodeTypeDescriptor` 字段：TypeId `"{pluginId}:{typeName}"`、Category、Name = displayName、Description、Version、`IsPhase2 = false`、`Factory = () => new NativeOperatorNode(type)`。其中 `type` 是共享的 `NativeOperatorType`，包含库引用、端口、`ParameterDescriptor` 列表和输入输出的 `Type` 映射。

`NodeEditorViewModel` 的改动：
- `AddNodeInternal`：参数循环改为 `var source = NodeParameterSources.For(node.Instance); foreach (var d in source.Descriptors) vm.Parameters.Add(new ParameterViewModel(source, d, _parameterLog, _dialogs));`，然后设置 `ShowGroupHeader`。
- 新增 `AttachFileDialogService(IFileDialogService dialogs)`，和 `AttachParameterLog` 同一种模式，由 `MainViewModel` 构造时注入 `_dialogs`。
- `DeleteNode` 和 `Clear`：从图中移除节点后，`if (vm.Model.Instance is IDisposable d)` 调用 `d.Dispose()`，用 `try/catch (Exception ex)` 包住并通过 `_parameterLog?.Invoke("warning", …)` 记录。现有 C# 节点都没有实现 `IDisposable`（已用 grep 确认），所以只对原生节点生效。
- `ToProjectFile` / `LoadProjectFile`：**不改动**。它们只通过 `vm.Parameters[i].Name / SerializedValue` 读写，现在自动覆盖原生参数。

## D12. 构建集成（CMake ↔ MSBuild）

`src/Sz3D.Plugins.Native/build/Sz3D.Native.targets` 由 `Sz3D.Plugins.Native.csproj` 导入。

**属性（都可以通过 `/p:` 覆盖）**：

| 属性 | 默认值 |
|---|---|
| `Sz3DRepoRoot` | `$([MSBuild]::NormalizeDirectory($(MSBuildThisFileDirectory)../../../))` |
| `Sz3DNativeSourceDir` | `$(Sz3DRepoRoot)src\Sz3D.Native.Algorithms\` |
| `Sz3DNativeBuildDir` | `$(Sz3DRepoRoot)artifacts\native\build\` |
| `Sz3DNativeBinRoot` | `$(Sz3DRepoRoot)artifacts\native\bin\` |
| `Sz3DNativeConfig` | Configuration 为 `Debug` 时为 `Debug`，否则为 `Release` |
| `Sz3DNativeBinDir` | `$(Sz3DNativeBinRoot)$(Sz3DNativeConfig)\` |
| `Sz3DCMakeExe` | 未设置时，如果 `$(ProgramFiles)\CMake\bin\cmake.exe` 存在就用它，否则用 `cmake`（交给 PATH，并在目标里探测） |
| `Sz3DCMakeGenerator` | 空，让 CMake 自动选择（环境变量 `CMAKE_GENERATOR` 或本机最新的 VS，本机是 VS 18 2026）；`-A x64` 的传递规则见目标 1 |
| `Sz3DSkipNativeBuild` | `false` |
| `Sz3DNativeBuildErrorsAsWarnings` | `false`；props 末尾规范化：值（不区分大小写）为 `true` 时设为 `true`，其余一律 `false` |

**目标**：

1. `Sz3DBuildNative`（**`BeforeTargets="BeforeBuild"`**）。当 `Sz3DSkipNativeBuild != true` 且 `DesignTimeBuild != true` 时执行。挂在 `BeforeBuild` 而不是 `AssignTargetPaths` 上，是因为引用方收集输出项时会在本项目上调用 `GetCopyToOutputDirectoryItems`（它依赖 `AssignTargetPaths`）；全局属性稍有不同就会产生新的项目实例，若 CMake 挂在 `AssignTargetPaths` 上就会被重复或并发触发，在 `-m` 下争用同一个构建目录的 PDB/obj 锁。`BeforeBuild` 只在真正的 Build 中运行，且早于 `CoreBuild` 内的 `AssignTargetPaths`，同一实例内顺序不变。

   **关键规则：所有 `Exec` 都设置 `IgnoreExitCode="true"`，并用 `IgnoreStandardErrorWarningFormat` 控制是否解析子进程输出中的规范格式行**（`file(line,col): error CODE: text`）。`Exec` 默认会把这类行记为 MSBuild 错误，与退出码无关（评审已实测）；只有不解析，“降级为警告”才成立。

   ```xml
   <!-- 探测：不解析规范格式；失败只走 SZ3D001 -->
   <Exec Command="&quot;$(Sz3DCMakeExe)&quot; --version" IgnoreExitCode="true"
         IgnoreStandardErrorWarningFormat="true" EchoOff="true" StandardOutputImportance="low">
     <Output TaskParameter="ExitCode" PropertyName="_Sz3DCMakeProbeExit" />
   </Exec>
   <!-- 配置：不解析规范格式（编译器探测失败时 CMake 会回显 error MSB8020 等行）；失败只走 SZ3D002 -->
   <Exec Command="$(_Sz3DConfigureCommand)" IgnoreExitCode="true"
         IgnoreStandardErrorWarningFormat="true" StandardOutputImportance="high"
         Condition="'$(_Sz3DCMakeProbeExit)' == '0' And !Exists('$(_Sz3DEffectiveBuildDir)sz3d-configured.stamp')">
     <Output TaskParameter="ExitCode" PropertyName="_Sz3DConfigureExit" />
   </Exec>
   <!-- 构建：仅在“错误即失败”模式下解析规范格式，让 MSVC 错误在 IDE 中可点击定位 -->
   <Exec Command="&quot;$(Sz3DCMakeExe)&quot; --build &quot;$(_Sz3DEffectiveBuildDir.TrimEnd('\'))&quot; --config $(Sz3DNativeConfig) --parallel"
         IgnoreExitCode="true"
         IgnoreStandardErrorWarningFormat="$(Sz3DNativeBuildErrorsAsWarnings)"
         ContinueOnError="ErrorAndContinue"
         StandardOutputImportance="high" Condition="...探测与配置均成功...">
     <Output TaskParameter="ExitCode" PropertyName="_Sz3DBuildExit" />
   </Exec>
   ```

   构建 `Exec` 上的 `ContinueOnError="ErrorAndContinue"`：严格模式下 `Exec` 解析到 MSVC 规范错误行时会记错误并返回 false，没有这个设置，目标会在此中止，后面的 `SZ3D003` 就不会发出。`ErrorAndContinue` 保留这些错误的“错误”级别，同时让目标继续执行到 `SZ3D003`。降级模式下不解析规范格式，`Exec` 本来就返回 true，此设置无影响。

   （`Sz3DNativeBuildErrorsAsWarnings` 在 props 中规范化为字面量 `true` / `false`，以满足 `IgnoreStandardErrorWarningFormat` 的布尔参数要求。）

   - **探测**：`_Sz3DCMakeProbeExit` 非 0 时发出 `Warning Code="SZ3D001"`：“未找到 CMake（{exe}），已跳过 C++ 算子构建；应用仍可运行，但不含 C++ 算子。”，后续步骤的 `Condition` 不满足，自然结束。
   - **配置**：仅当 `$(_Sz3DEffectiveBuildDir)sz3d-configured.stamp` 不存在时执行。`_Sz3DConfigureCommand` 为 `"$(Sz3DCMakeExe)" -S "…Sz3DNativeSourceDir…" -B "…_Sz3DEffectiveBuildDir…" $(_Sz3DGeneratorArgs) -DSZ3D_OUTPUT_ROOT="…Sz3DNativeBinRoot…"`（引号内的目录去掉末尾反斜杠，避免 `\"` 被解析成转义引号）。`_Sz3DGeneratorArgs` 的规则：
     - `Sz3DCMakeGenerator` 非空：`-G "$(Sz3DCMakeGenerator)"`，**仅当**它以 `Visual Studio` 开头时再追加 `-A x64`；
     - `Sz3DCMakeGenerator` 为空且环境变量 `CMAKE_GENERATOR` 也为空：`-A x64`（CMake 默认选择本机 VS 生成器，本机为 `Visual Studio 18 2026`）；
     - `Sz3DCMakeGenerator` 为空但 `CMAKE_GENERATOR` 非空：以 `CMAKE_GENERATOR` 是否以 `Visual Studio` 开头决定是否追加 `-A x64`。非 VS 生成器（如 Ninja）下位数由开发者的编译器环境决定，CMakeLists 中的 `CMAKE_SIZEOF_VOID_P` 检查（D7.3）会拒绝非 x64。

     `_Sz3DConfigureExit` 非 0 时发出 `Warning Code="SZ3D002"`：“CMake 配置失败（可能未安装 MSVC C++ 工具集），已跳过 C++ 算子构建。”，**并清理残留缓存**，然后结束（不写 stamp，下次构建重试配置）：

     ```xml
     <Delete Files="$(_Sz3DEffectiveBuildDir)CMakeCache.txt" Condition="'$(_Sz3DConfigureExit)' != '0'" ContinueOnError="true" />
     <RemoveDir Directories="$(_Sz3DEffectiveBuildDir)CMakeFiles" Condition="'$(_Sz3DConfigureExit)' != '0'" ContinueOnError="true" />
     ```

     否则用户补装工具集后，CMake 会沿用失败时缓存的编译器探测结果。`ContinueOnError="true"` 保证清理失败（如文件被占用）不会把降级变成错误；清理失败时 MSBuild 自身给出警告。成功后用 `Touch AlwaysCreate=true` 写 stamp。之后 CMakeLists 的改动由 VS 生成器的 ZERO_CHECK（或 Ninja 的自动重新配置规则）处理。

     **单配置生成器**（Ninja、NMake Makefiles 等，即最终生成器不以 `Visual Studio` 开头）：`$<CONFIG>` 取自 `CMAKE_BUILD_TYPE`，不设置时为空，产物会落到 `bin\` 而不是 `bin\Debug\`，目标 2 就找不到 DLL。因此：
     - 判定属性 `_Sz3DIsMultiConfig`：最终生成器（`Sz3DCMakeGenerator`，否则环境变量 `CMAKE_GENERATOR`，都为空时视为 VS 默认）以 `Visual Studio` 开头时为 `true`，否则 `false`；
     - `_Sz3DEffectiveBuildDir`：多配置为 `$(Sz3DNativeBuildDir)`；单配置为 `$(Sz3DNativeBuildDir)$(Sz3DNativeConfig)\`（每个配置独立的构建树与 stamp）；上文的 stamp、`-B`、`--build` 一律使用 `_Sz3DEffectiveBuildDir`；
     - 单配置时配置命令追加 `-DCMAKE_BUILD_TYPE=$(Sz3DNativeConfig)`，`$<CONFIG>` 因此为 `Debug`/`Release`，产物仍落在 `$(Sz3DNativeBinRoot)$(Sz3DNativeConfig)\`，目标 2 和测试项目的复制路径不变；`--build` 的 `--config` 参数在单配置下被 CMake 忽略，保留无害。
     - 主支持路径是 VS 生成器（本机默认）；单配置生成器按上述规则可用，但不进入验收标准，只在实现阶段做一次手工冒烟（如本机有 Ninja）。
   - **构建**：`_Sz3DBuildExit` 非 0 时，如果 `Sz3DNativeBuildErrorsAsWarnings` 为 true，发出 `Warning Code="SZ3D003"`，否则发出 `Error Code="SZ3D003"`：“C++ 算子构建失败，详见上方 CMake/MSVC 输出。”。严格模式下 C++ 错误会以原始 MSVC 错误和 SZ3D003 两种形式各报一次，属预期行为；降级模式下 MSVC 输出只作为普通高重要性消息出现，构建退出码为 0、错误数为 0。
2. `Sz3DIncludeNativeBinaries`（`BeforeTargets="AssignTargetPaths"`，**总是执行**，包括跳过构建时；**不调用 CMake**，只检查文件是否存在并添加 `None` 项，因此被 `GetCopyToOutputDirectoryItems` 触发时只会拾取已有产物）。在正常 Build 中 `Sz3DBuildNative`（BeforeBuild）先于它运行，所以拾取的是本次构建的产物。条件是文件存在：
   ```xml
   <None Include="$(Sz3DNativeBinDir)Sz3D.Native.Algorithms.dll"
         Link="plugins\native\Sz3D.Native.Algorithms.dll"
         CopyToOutputDirectory="PreserveNewest" CopyToPublishDirectory="PreserveNewest" />
   ```
   Debug 时 `.pdb` 同样处理。这些 `None` 项通过 `GetCopyToOutputDirectoryItems` 传递给引用方，WPF 主程序和测试项目的输出目录会自动得到 `plugins\native\`；`dotnet publish` 同样会带上，安装器 `publish\app\*` 也就包含了它们。
3. 测试项目 `Sz3D.Plugins.Native.Tests.csproj` 有自己的目标 `Sz3DIncludeNativeTestOperators`（`AfterTargets="ResolveProjectReferences"`，`BeforeTargets="AssignTargetPaths"`）。文件存在时，把 `$(Sz3DNativeBinRoot)$(Sz3DNativeConfig)\Sz3D.Native.TestOperators.dll` 以 `Link="native-testops\Sz3D.Native.TestOperators.dll"` 复制到测试输出目录。测试算子不进入应用的 `plugins/native`。
4. 属性与目标分文件：上表所有属性定义在 `build/Sz3D.Native.props`，由桥接 csproj 和测试 csproj 共同导入；`build/Sz3D.Native.targets` 只放目标 1 和 2，只有桥接 csproj 导入。这样测试项目可以复用同一套路径，又不会重复触发 CMake。
5. 跨两级引用的复制（Plugins.Native → WPF → WPF.Tests）依赖 SDK 默认的 `MSBuildCopyContentTransitively`，评审未能核实。实现阶段首次构建后检查 `tests\Sz3D.Presentation.WPF.Tests\bin\Debug\net10.0-windows\plugins\native\Sz3D.Native.Algorithms.dll` 是否存在；**如果不存在**，固定的回退做法是：WPF.Tests csproj 导入 `Sz3D.Native.props`，并增加一个与第 3 点同形的目标 `Sz3DIncludeNativeAlgorithmsForTests`，以 `Link="plugins\native\Sz3D.Native.Algorithms.dll"` 复制同一个文件（同样不调用 CMake）。WPF 主程序是一级引用，不受影响。

`.gitignore` 追加 `artifacts/`。

`Sz3D.Plugins.Native.csproj` 的内容：
- `ProjectReference` 到 `Sz3D.Core.Infrastructure`；
- `PackageReference` `OpenCvSharp4` 和 `OpenCvSharp4.runtime.win`，版本都是 4.10.0.20241108，与现有插件相同；
- `CopyLocalLockFileAssemblies=true`（与现有插件相同的理由）；
- `TargetFramework`、`Nullable`、`ImplicitUsings` 沿用 `Directory.Build.props`；`AllowUnsafeBlocks` 已经全局开启；
- 导入 `build/Sz3D.Native.props` 和 `build/Sz3D.Native.targets`；
- `<InternalsVisibleTo Include="Sz3D.Plugins.Native.Tests" />`。

`Sz3D.Presentation.WPF.csproj` 新增 `ProjectReference` 到 `Sz3D.Plugins.Native`，与现有插件引用方式一致；并新增 `<ItemGroup><InternalsVisibleTo Include="Sz3D.Presentation.WPF.Tests" /></ItemGroup>`。仓库目前没有任何 `InternalsVisibleTo`（已 grep），WPF.Tests 需要访问的 internal 成员有：`OperatorCatalogBuilder.Build`、`OperatorCatalogBuilder.SafeGetTypes`、`MainViewModel.RunGraphAsync`。`OperatorCatalogBuilder` 类本身为 `internal static class`。

`Sz3D.sln` 用 `dotnet sln Sz3D.sln add src\Sz3D.Plugins.Native\Sz3D.Plugins.Native.csproj tests\Sz3D.Plugins.Native.Tests\Sz3D.Plugins.Native.Tests.csproj` 添加两个项目。C++ 工程**不加入** sln，由 targets 驱动；开发者也可以用 VS“打开文件夹”配合 `CMakePresets.json` 单独开发和调试 C++。

**调试 C++ 算子**：VS 中把 WPF 设为启动项目，在项目属性的“调试”里勾选“启用本机代码调试”（`launchSettings.json` 中的 `nativeDebugging: true`）。Debug 版 DLL 和 PDB 都在 `plugins\native\`，C++ 断点可以直接命中。这一点写进 `docs/算子调用流程.md` 的新增小节（D14）。

## D13. 受保护文件的处理

- **未跟踪文件的基线**：`Views/AxisGizmo.cs` 和 `assets/text-pointcloud.ply` 都是未跟踪文件（`src/Sz3D.Presentation.WPF/Views/` 整个目录未跟踪），`git diff` 对它们永远为空，不能用来证明未改动。v2 修订时已记录 SHA256 基线：

  | 文件 | SHA256 |
  |---|---|
  | `src/Sz3D.Presentation.WPF/Views/AxisGizmo.cs` | `D6DFA061C0EE869D254D3B807FFD1C89F99798C2B73E66E25C3E6900FEC71094` |
  | `assets/text-pointcloud.ply` | `ADFB535D820978FE4A055A7CFAC4E528CF5F65A8EA819F125DF79179FB8850FC` |

  实现开始前用 `Get-FileHash src\Sz3D.Presentation.WPF\Views\AxisGizmo.cs, assets\text-pointcloud.ply -Algorithm SHA256` 再算一次：与上表一致则沿用；不一致（说明用户在设计与实现之间改过这些文件）则以实现开始时的值为新基线，并写进 `.agents/tasks/cpp-operator-sdk/baseline-status.md`。验证阶段再算一次并比对。
- `MainWindow.xaml`：动手前先把 `git diff -U0 src/Sz3D.Presentation.WPF/MainWindow.xaml` 的输出保存到 `.agents/tasks/cpp-operator-sdk/mainwindow-baseline.diff`（v2 修订时为 3 个块：`@@ -7,0 +8 @@`、`@@ -323,0 +325,5 @@`、`@@ -329,0 +336,5 @@`）。然后用**一次精确的 `str_replace`**，替换属性面板中从 `<ItemsControl ItemsSource="{Binding Parameters}">` 到与之配对的 `</ItemsControl>` 的**整个元素**（v2 修订时为 L514–L555，以内容为准，见 D9.4）。之后再取一次 `git diff -U0`，确认原有 3 个块逐字保留，新增差异只有这一块。不能整文件重写，也不能用格式化工具处理该文件。
- `Views/AxisGizmo.cs`：不打开编辑。新文件放在 `Views/Parameters/` 子目录，与 AxisGizmo.cs 互不影响。
- 提交（如果以后用户要求）只按**具体文件路径**逐个暂存本任务的文件，不能用 `git add -A`、`git add .`，也**不能暂存目录**（尤其不能 `git add src/Sz3D.Presentation.WPF/Views/`，否则会把未跟踪的 `AxisGizmo.cs` 一起带入）。`Views/Parameters` 下只暂存 `Views/Parameters/ParameterEditors.xaml` 和 `Views/Parameters/ParameterEditorTemplateSelector.cs` 两个文件。

## D14. 文档

在 `docs/算子调用流程.md` 中追加一节“§7 C++ 算子”，内容包括：工程布局、写一个算子的最小示例（D7.1）、构建开关（D12 的属性表）、DLL 位置与命名约定、ABI 所有权表（D3 的摘要）、如何调试。只修改这个已有文档，**不新建** markdown 文件。

## D15. 测试策略

测试框架沿用仓库现有的 xUnit 2.9.2、Microsoft.NET.Test.Sdk 17.12.0、coverlet.collector 6.0.2 和 `<Using Include="Xunit"/>`。

**新增依赖**：`FsCheck.Xunit` **3.1.0**（精确版本），只加到 `Sz3D.Core.Infrastructure.Tests`，用于 `ParameterValueCodec` 的属性测试。工作区规则要求属性测试使用 FsCheck、每条至少迭代 100 次，这里每个属性测试方法同时标 `[Property(MaxTest = 200)]` 和 `[Trait("Category", "Property")]`，使构建指南中的 `dotnet test --filter "Category=Property"` 能选中它们。还原时如果该版本和 xunit 2.9.2 不兼容（预计兼容），改用最近的 3.x 补丁版本，并在验证记录中写明。

新建 `tests/Sz3D.Plugins.Native.Tests`：`net10.0-windows`，引用 `Sz3D.Plugins.Native`，导入 `Sz3D.Native.props`，包含 D12 第 3 点的测试算子复制目标。

原生集成测试使用自定义特性 `NativeFactAttribute : FactAttribute`（`tests/Sz3D.Plugins.Native.Tests/NativeFactAttribute.cs`，WPF.Tests 中有一份同实现的 `tests/Sz3D.Presentation.WPF.Tests/NativeFactAttribute.cs`，构造参数为相对测试输出目录的 DLL 路径）。构造时检查所需 DLL 是否存在，不存在就设置 `Skip = "未构建 C++ 算子（CMake 缺失或已跳过）"`，对应验收标准 17。这些测试都标 `[Trait("Category", "Integration")]`。

| 层 | 测试项目 / 文件 | 类型 | 要点 |
|---|---|---|---|
| C++ SDK | `sz3d_sdk_selftest`（CTest，`ctest -C Debug --test-dir artifacts/native/build --no-tests=error`） | 单元 | JSON 转义（`"`、`\`、`\n`、`\x01`、中文原样输出）；`parse_double` 不受 locale 影响（先 `setlocale` 为 de-DE 再解析 `"0.5"`）；拒绝 NaN 和尾随垃圾；`Spec` 构建期检查（名称重复、默认值越界）；`set_param` 的越界和未知参数错误码；enum `set_param` 不区分 ASCII 大小写（`"centroid"` → 索引 0）、非法选项返回 `SZ3D_E_INVALID_PARAM_VALUE`；`ExecContext::cancelled()` 在标志为 0/1 及 NULL 时的结果；`sz3d_execute(op, NULL, 0, NULL)` 对无输入算子成功；`Registry` 重复类型名；**last_error 只读**：`sz3d_create("NoSuchType", &op)` 返回 `SZ3D_E_UNKNOWN_TYPE` 后，连续调用 `sz3d_last_error()` 两次，两次都返回同一非空消息（`strcmp == 0` 且非空），其间再调用 `sz3d_abi_version()` 后第三次读取仍相同；随后一次成功的 `sz3d_create` 之后 `sz3d_last_error()` 为 `""` |
| Core | `Core.Infrastructure.Tests/Parameters/ParameterValueCodecTests.cs` | 单元 + 属性 | 每种 kind 的合法、非法、边界情况；`raw == null` 对每种 kind 返回 Fail("值不能为空")、`d == null` 抛 `ArgumentNullException`；enum 不区分大小写并规范化；NUL 字符和超长字符串；**FsCheck**：任意有限 double 在 [min, max] 内时，Normalize 后再解析应得到相同值；超出范围必定失败 |
| Core | `Core.Infrastructure.Tests/Parameters/ReflectionParameterSourceTests.cs` | 单元 | 用测试专用的 NodeBase 子类覆盖 bool / int / float / double / string / enum / `IsFilePath` / 带范围的属性；描述符顺序等于 `GetProperties()` 顺序；DisplayName 缺省为 Name；**旧行为对照**：`GetValue` 等于 `ToString()`；`"abc"` 设到 int 返回 Fail 且值不变；enum 接受数值字符串；setter 抛异常时 Error 为内层消息；带范围时越界失败；`SetValue(name, null)` 对 string 与 enum 属性都返回 Fail("值不能为空") 且不抛、值不变 |
| Core | `Core.Infrastructure.Tests/Parameters/NodeParameterSourcesTests.cs` | 单元 | 实现了 `INodeParameterSource` 的节点返回自身，否则返回反射源 |
| WPF | `Presentation.WPF.Tests/ViewModels/ParameterViewModelTests.cs` | 单元（fake source 和 fake dialogs） | `EditorKind` 映射表；Label 带单位；ToolTip 为 null 和非 null 两种情况；Text 设置失败时的 warning 文案逐字匹配；`BoolValue` 对非 bool 参数的语义；`SelectedOption` 和 `NumericValue`（Int 四舍五入）；“NumericValue 写入 5.001、步长 0.5 → 存为 `5`”；“步长 0.1 写入 0.30000000000000004 → 存为 `0.3`”；“写入 0.2、范围 [0.001, 10000]、步长 0.5 → 存为 `0.001`”；“写入与当前值相等（量化后）时 fake source 的 `SetValue` 调用次数为 0，且不记日志、仍触发 `PropertyChanged(NumericValue)`”；`BrowseCommand` 写回 Text、取消时不变、dialogs 为 null 时不能执行；所有 setter 都触发 `PropertyChanged`；**null 处理**：`SelectedOption = null` 时 fake source 的 `SetValue` 调用次数为 0、日志回调调用次数为 0；`Text = null` 时 fake source 返回 Fail、记一条 warning、值不变；`ShowGroupHeader` 规则（两个同组参数只有第一个为 true；Group 为 null/空时为 false） |
| WPF | `Presentation.WPF.Tests/ViewModels/MainViewModelRunGuardTests.cs` | 单元 | 构造 `new MainViewModel(fakeDialogs)`（构造不依赖 `Application`：Live 服务在无 Dispatcher 时直接执行），用 `Editor.AddOperator` 加一个测试专用 `BlockingNode`（`ExecuteAsync` 等待一个 `TaskCompletionSource` 并计数；**不加 `[NodeType]`**，通过手工构造的 `OperatorDescriptor("test:Blocking", …, Factory: () => node)` 传入，见 D11 测试隔离约束第 2 条）。`var t1 = vm.RunGraphAsync(); var t2 = vm.RunGraphAsync();` 断言 `t2.IsCompleted`、`StatusText == "正在运行，请等待本次运行结束"`；运行中执行 `NewCommand`，断言 `Editor.Nodes.Count` 不变；执行 `LoadCommand`，断言 fake dialogs 的 `OpenProjectFile` 调用次数为 0。之后完成 TCS、`await t1`，断言 `BlockingNode` 执行次数为 1，再次 `RunGraphAsync` 可以正常进入（执行次数为 2） |
| WPF | `Presentation.WPF.Tests/ViewModels/NodeEditorParameterRegressionTests.cs` | 单元 | `AddOperator` 用真实的 `GaussianBlurNode`、`LoadImageNode`、`TcpCameraNode`（WPF.Tests 通过 WPF 项目间接引用到这些插件）：参数名、顺序、`EditorKind` 为 Text 或 Bool、`SerializedValue` 与直接读属性一致；`Camera2DConnectNode.Pattern` 的 `EditorKind` 为 Enum，`Options` 有 4 项；C# 节点的 `ToProjectFile` → `LoadProjectFile` 往返 |
| WPF | `Presentation.WPF.Tests/Services/OperatorCatalogBuilderTests.cs` | 单元（通过 WPF csproj 的 `InternalsVisibleTo` 访问 internal 的 `OperatorCatalogBuilder`，D12） | fake provider 一律是 **`internal sealed class`**，以实例传给 `Build(assemblies, providers, dir)`，永不被 `NodeLibrary` 的全局扫描发现（D11）。覆盖：正常注册、provider 抛异常时被隔离并记 error、TypeId 重复时先到先得并记 warning、C# 反射算子优先于 provider（按 D11 测试隔离约束第 3 条：传入 `typeof(GaussianBlurNode).Assembly`，fake provider 返回同 TypeId `"Sz3D.Plugins.Algorithms:GaussianBlurNode"`，断言保留反射项且有一条 warning；测试程序集中不定义任何带 `[NodeType]` 的类型）。守护用例：`NodeLibrary.Operators` 中没有任何 TypeId 以测试程序集名加 `:` 开头，也没有 fake provider 产出的 TypeId。并发用例：`Parallel.For(0, 8, _ => NodeLibrary.Operators)` 后所有返回值引用相同（`ReferenceEquals`），`Diagnostics` 亦然（验证 D11 的 `Lazy`） |
| WPF | `Presentation.WPF.Tests/Views/ParameterEditorTemplateSelectorTests.cs` | 单元（xUnit 2 没有内置 STA 支持，用 `StaTestHelper.Run(Action)`：新建 `Thread`、`SetApartmentState(STA)`、Join，并把线程内异常重新抛出） | **字典加载方式**（测试进程没有 `Application`，`pack://` 协议尚未注册，直接用 `Source` 会抛 `UriFormatException`）：`StaTestHelper` 在 STA 线程内先执行 `_ = System.IO.Packaging.PackUriHelper.UriSchemePack;` 注册协议，再 `new ResourceDictionary { Source = new Uri("pack://application:,,,/Sz3D.Presentation.WPF;component/Views/Parameters/ParameterEditors.xaml") }`；字典里找不到 `PrimaryForeground`/`MutedForeground` 时 `DynamicResource` 不报错，可以接受。用例：每种 `EditorKind` 返回对应的模板；非 `ParameterViewModel` 项返回 null；**分组标题**：对 `Group == null`（`ShowGroupHeader == false`）的参数，实例化后用 `VisualTreeHelper` 找到绑定 `Group` 的标题 `TextBlock`，断言 `Visibility == Collapsed`；`ShowGroupHeader == true` 时为 `Visible`；**模板实例化不写回**：在 STA 线程上加载 `ParameterEditors.xaml`，用 `ContentPresenter { Content = vm, ContentTemplate = NumericRangeEditorTemplate }` 包进 `Window`（不 Show，调用 `Measure`/`Arrange`/`UpdateLayout`），vm 的当前值为 `"5000"`、范围 [0.001, 10000]、步长 0.5，断言 fake source 的 `SetValue` 调用次数为 0、值仍为 `"5000"` |
| WPF 集成 | `Presentation.WPF.Tests/ViewModels/NativeNodeProjectRoundTripTests.cs`（`[NativeFact]`） | 集成 | 测试输出目录中的 `plugins/native` 会被 `NodeLibrary` 发现：创建 VoxelDownsample 节点，改 LeafSize 和 Method，`ToProjectFile` 的 TypeId 和参数正确；`LoadProjectFile` 后值一致；改一个越界值时有 warning 且值不变 |
| 桥接 | `Plugins.Native.Tests/Descriptors/NativeDescriptorParserTests.cs` | 单元 | D10.4 每条规则至少一个反例；插件级错误和算子级错误的区分（一个坏算子不影响同插件的其他算子）；未知字段忽略；默认值缺省规则 |
| 桥接 | `Plugins.Native.Tests/NativeOperatorNodeTests.cs` | 单元（fake `INativeOperatorLibrary`） | 惰性创建；`SetValue(name, null)` 返回 Fail("值不能为空") 且缓存不变；**首次执行推送全部 N 项参数，第二次执行只推送改动项**；推送失败后保留缓存，下次重试；`Create` 失败后下次执行重新 Create 且再次全量推送；输入缺失或类型不符时的异常文案；状态码到异常的映射（CANCELLED → OCE，其余 → `NativeOperatorException`）；`NativeStatusNames.ToAbiName` 对 11 个已知值逐个断言 C 枚举名，未知值 1000 → `SZ3D_STATUS_1000`，异常消息形如 `[SZ3D_E_EXECUTION_FAILED] boom`；**输出为 NONE 时，同名端口键（fake ctx 预先在该键放入输入值）被写成 null**；**执行失败（fake 返回 EXECUTION_FAILED）后、以及缺少必需输入时，全部声明输出键的值都为 null**，且异常照常抛出；执行中 Dispose 不阻塞，执行结束后才调用 destroy；**fake 在 `SetParam` 回调中触发 `node.Dispose()` → destroy 晚于本次执行的最后一次 `GetOutput`，且恰好调用一次**；**fake 在 `Create` 回调中触发 `Dispose()` → 抛 `ObjectDisposedException`，新句柄被 destroy 恰好一次，且未调用 `SetParam`/`Execute`**；Dispose 之后再执行抛 `ObjectDisposedException`；同一实例上两个并发 `ExecuteAsync` 被串行化（fake 内部计数断言最大并发为 1）；**输入可选组不完整**：输入 `PointCloud` 只设 `R`（G、B 为 null）时抛 `NativeOperatorException`，状态为 `InputTypeMismatch`、消息含“点云颜色数组不完整”，且 fake 的 `Execute` 调用次数为 0；只设 `NX` 时同理（“点云法向数组不完整”）；R/G/B 全设时 fake 收到的三个指针均非零，全不设时三个均为零；**输出校验**（`[Theory]` 参数化）：fake 的 `GetOutput` 依次返回 width=0、format=99、stride < width×3（BGR8）、data=NULL 四种图像，以及 count>0 而 x=NULL 的点云、只有 r 非 NULL 的点云、str=NULL 的字符串、boolean=2 的 Bool，每种都抛 `NativeOperatorException`（状态 `Internal`，消息以“C++ 算子输出 '{port}' 无效：”开头并含 D10.3 规定的具体原因），且全部声明输出键被清为 null（复用 D10.2 的 catch 路径） |
| 桥接 | `Plugins.Native.Tests/Interop/NativeLayoutTests.cs` | 单元 | `Unsafe.SizeOf<NativeValue>() == 88`、`NativePointCloud == 80`、`NativeImage == 24`；`Marshal.OffsetOf` 检查各字段偏移 |
| 桥接 | `Plugins.Native.Tests/Marshalling/NativeImageCodecTests.cs` | 单元 | 用 OpenCvSharp 生成 GRAY / BGR / BGRA PNG，解码后格式、步长正确；16 位和 2 通道图像报错；PNG 往返像素一致 |
| 桥接集成 | `Plugins.Native.Tests/Integration/AlgorithmsLibraryTests.cs`（`[NativeFact]`） | 集成（真实 DLL） | 描述符包含 4 个算子；VoxelDownsample 对 10×10×10 格点、体素尺寸 2，输出 125 点且为质心，First 方法输出 125 个原始点，颜色和法向的保留规则；PassThrough 的边界包含、Negative 取反、Min > Max 报错；ImageThreshold 在 BGR 和 GRAY 输入上的像素断言和 Invert；XyzFileReader 用含中文目录的临时文件测试表头、注释和 Scale，文件不存在时报错；对 300 万点执行一次 VoxelDownsample，**记录**桥接开销（只输出 `ITestOutputHelper`，不做断言） |
| 桥接集成 | `Plugins.Native.Tests/Integration/TestOperatorsTests.cs`（`[NativeFact]`） | 集成（测试 DLL） | Echo 对全部端口类型和 6 种参数 kind 往返；Throw 的 4 种模式分别映射到 EXECUTION_FAILED（消息 boom）、`Sz3dError` 的自定义码、INTERNAL（“未知 C++ 异常”）、OUT_OF_MEMORY，进程存活；WaitForCancel 在取消后 2 秒内抛 OCE；两个实例在两个线程上并发执行，结果正确 |
| 桥接集成 | `Plugins.Native.Tests/Integration/NativeOperatorProviderTests.cs`（`[NativeFact]`） | 集成 | 临时目录里放入：真实 DLL 的副本、`Sz3D.Native.Bad.dll`（文本文件）、`Sz3D.Native.NoExports.dll`（复制 `Sz3D.Plugins.Native.dll` 这个托管 PE，它没有 sz3d 导出）、`other.dll`（不匹配命名模式）。断言：只注册真实 DLL 的算子；Bad 的 error 消息以“C++ 算子库加载失败 Sz3D.Native.Bad.dll：”开头且冒号后非空（证明带有 `ex.Message`）；NoExports **只断言“与该文件名相关的 error 恰好一条，且没有注册任何来自它的算子”**，不断言是 Load 阶段还是取导出阶段失败（仅 IL 的托管映像在 x64 进程中两种路径都可能）；`other.dll` 没有被加载（`NativeLibrary` 层面无法直接观测，用“无任何诊断提及 other.dll”断言）；两个相同 pluginId 的副本，后者记 error 且未注册算子 |

**手工验收**（无法自动化的部分）：验收标准 5、6、7（实际 UI、Slider、浏览对话框）、8、9（视图显示）、3、4（构建开关），在验证阶段逐条执行并记录。另加两项实测并写进验证记录（评审标为未核实）：(1) `dotnet publish src\Sz3D.Presentation.WPF -c Release -o artifacts\publish-check` 后检查 `artifacts\publish-check\plugins\native\Sz3D.Native.Algorithms.dll` 存在（FR-3.1）；如果不存在，固定回退为在 WPF csproj 中增加一个 `AfterTargets="ComputeResolvedFilesToPublishList"` 的目标，把 `$(OutDir)plugins\native\*.dll` 以 `RelativePath="plugins\native\%(Filename)%(Extension)"` 加入 `ResolvedFileToPublish`；检查后删除 `artifacts\publish-check`。(2) `dotnet build Sz3D.sln /p:TreatWarningsAsErrors=true /p:Sz3DCMakeExe=C:\nonexistent\cmake.exe`，记录 `SZ3D001` 是否被提升为错误；若被提升，属于该开关的预期语义（用户主动要求“警告即错误”），不做规避，只在 `docs/算子调用流程.md` §7 写明“开启 TreatWarningsAsErrors 时需装好 CMake 或加 `/p:Sz3DSkipNativeBuild=true`”。UI 的可访问性检查用 Accessibility Insights 或 Inspect 查看 `AutomationProperties.Name`，只做基础核验；完整的 WCAG 合规需要使用辅助技术做人工评审。

**全量命令**：

```powershell
dotnet build Sz3D.sln
dotnet test Sz3D.sln --no-build
& "C:\Program Files\CMake\bin\ctest.exe" -C Debug --test-dir artifacts\native\build --no-tests=error
```

（以上是默认 VS 生成器下的路径。使用单配置生成器时构建目录按 D12 为 `artifacts\native\build\Debug`，`--test-dir` 相应调整，`-C Debug` 可省略。）

## D16. 风险与缓解

| 风险 | 影响 | 缓解 |
|---|---|---|
| 原生算子硬崩溃（访问冲突），导致整个 WPF 进程退出 | 高 | 无法在进程内防护。SDK 用 span 和边界检查辅助函数降低风险；示例算子都有测试覆盖；以后可以参照 AiService 的思路做进程外执行（R5，留作后续） |
| 原生 DLL 被 `bin` 锁住，构建复制失败（MSB3027） | 中 | 与现有问题相同（应用运行时锁文件），先关闭应用再构建 |
| `NativeLibrary.Load` 的依赖搜索语义与假设 A4 不符 | 低 | 示例库不依赖其他 DLL（静态 CRT）；以后引入依赖时，用集成测试验证同目录依赖能被解析，必要时改用 `LoadLibraryExW` 加 `LOAD_LIBRARY_SEARCH_DLL_LOAD_DIR` |
| `Mat.FromPixelData` 在 OpenCvSharp 4.10.0.20241108 中的签名 | 低 | 该版本已提供 `Mat.FromPixelData(int rows, int cols, MatType type, IntPtr data, long step)`。如果编译时发现签名不同，改用对应版本已有的非过时 API，并在验证记录中写明 |
| 每次 `dotnet build` 都会调用 `cmake --build`（增量构建约 1–3 秒） | 低 | 可以用 `/p:Sz3DSkipNativeBuild=true` 跳过；设计期构建（DesignTimeBuild）自动跳过 |
| 原生节点的 `Task.Run` 让 UI 在执行期间可交互，`RunCommand`/新建/打开可重入，图级状态被交错覆盖 | 中——已通过 `_isRunning` 防护 | `MainViewModel._isRunning` 使 `RunGraphAsync`、`NewProject`、`LoadProject` 在运行中直接返回并提示（D6）；原生实例层面另有 `_gate` 串行化 |
| C# 枚举从文本框改为下拉框 | 低 | 持久化兼容；在 FR-5.6 和验收标准 12 中明确 |

## D17. 文件变更清单

**新增**
- `src/Sz3D.Native.Sdk/**`（D1 所列文件）
- `src/Sz3D.Native.Algorithms/**`（D1 所列文件）
- `src/Sz3D.Plugins.Native/**`（D1 所列文件，以及 `build/Sz3D.Native.props`）
- `src/Sz3D.Core.Infrastructure/Contracts/{ParameterKind, ParameterDescriptor, INodeParameterSource, IDynamicOperatorProvider, OperatorDiscoveryContext, OperatorDiagnostic}.cs`
- `src/Sz3D.Core.Infrastructure/Parameters/{ParameterValueCodec, ReflectionParameterSource, NodeParameterSources}.cs`
- `src/Sz3D.Presentation.WPF/ViewModels/ParameterEditorKind.cs`
- `src/Sz3D.Presentation.WPF/Services/OperatorCatalogBuilder.cs`
- `src/Sz3D.Presentation.WPF/Views/Parameters/{ParameterEditors.xaml, ParameterEditorTemplateSelector.cs}`
- `tests/Sz3D.Plugins.Native.Tests/**`（含 `NativeFactAttribute.cs`），以及 D15 中列出的 Core 和 WPF 新测试文件，另加 `tests/Sz3D.Presentation.WPF.Tests/{NativeFactAttribute, StaTestHelper}.cs`
- `src/Sz3D.Plugins.Native/Interop/{NativeStatusNames, NativeCallResult}.cs`（D1 已列出）
- `.agents/tasks/cpp-operator-sdk/mainwindow-baseline.diff`（D13，实现开始时生成，非产品文件）

**修改**
- `src/Sz3D.Core.Infrastructure/Contracts/INodePlugin.cs`：`NodeParameterAttribute` 增加可选属性
- `src/Sz3D.Presentation.WPF/ViewModels/ParameterViewModel.cs`：按 D9.2 重构
- `src/Sz3D.Presentation.WPF/ViewModels/NodeEditorViewModel.cs`：按 D11 修改
- `src/Sz3D.Presentation.WPF/ViewModels/MainViewModel.cs`：注入 dialogs，把 `NodeLibrary.Diagnostics` 写进日志；增加 `_isRunning` 防护，`RunGraphAsync` 改为 `internal`，`NewProject`/`LoadProject` 在运行中直接返回（D6）
- `src/Sz3D.Presentation.WPF/Services/NodeLibrary.cs`：委托给 `OperatorCatalogBuilder`，新增 `Diagnostics`
- `src/Sz3D.Presentation.WPF/Services/IFileDialogService.cs`、`FileDialogService.cs`：增加 `OpenFile`
- `src/Sz3D.Presentation.WPF/App.xaml`：合并 `ParameterEditors.xaml`
- `src/Sz3D.Presentation.WPF/MainWindow.xaml`：**只改属性面板 ItemsControl 一块**（D13）
- `src/Sz3D.Presentation.WPF/Sz3D.Presentation.WPF.csproj`：增加对 `Sz3D.Plugins.Native` 的 ProjectReference；增加 `<ItemGroup><InternalsVisibleTo Include="Sz3D.Presentation.WPF.Tests" /></ItemGroup>`（D12）
- `tests/Sz3D.Core.Infrastructure.Tests/*.csproj`：增加 FsCheck.Xunit 3.1.0
- `tests/Sz3D.Presentation.WPF.Tests/*.csproj`：仅当 D12 第 5 点的传递复制核验失败时，导入 `Sz3D.Native.props` 并增加 `Sz3DIncludeNativeAlgorithmsForTests` 目标
- `Sz3D.sln`：添加两个项目
- `.gitignore`：添加 `artifacts/`
- `docs/算子调用流程.md`：追加 §7

**不触碰**：`Views/AxisGizmo.cs`、`assets/*`、现有 C# 算子源码、`ProjectDtos.cs`、`ProjectSerializer.cs`、`ExecutionEngine.cs`、`PluginLoader.cs`。

## D18. 建议的实现顺序

1. Core 参数抽象和 Codec，以及对应测试（不依赖原生部分，可以先独立合入并验证 C# 无回归）。
2. WPF 中的 `ParameterViewModel`、模板、选择器、`NodeEditorViewModel`、`MainWindow.xaml` 单点替换，以及回归测试。这一步完成后，现有 C# 算子就已经走新的统一路径。
3. C++ SDK、示例库、CTest。
4. 桥接项目、targets 和 props、`NodeLibrary` 中的 provider 发现，以及测试。
5. 原生集成测试、文档 §7、手工验收。

---

## 修订记录

- v1：首版。
- v2：按 `design-review.md`（CHANGES_REQUESTED，HIGH 1 / MEDIUM 9 / NIT 14）修订，24 条全部采纳，无搁置、无驳回。另外在核对 MainWindow.xaml 时发现属性面板 `ItemsControl` 实际位于 L514–L555（v1 与评审均写作 L559/L560），已改为以内容定位。
- v3：按第二轮 `design-review.md`（CHANGES_REQUESTED，HIGH 0 / MEDIUM 6 / NIT 7）修订，13 条全部采纳，无搁置、无驳回。修订时复核了源码：`MainViewModel` 中清空/替换画布的入口只有 `NewProject`、`LoadProject`；`UiContext.SetOutput` 直接写 `store[new PortId(node.Id, portName)]`；现有参数模板的对齐属性（L521–L541）；`MutedForeground` 仅在 Dark.xaml 中定义。
- v4：按第三轮 `design-review.md`（CHANGES_REQUESTED，HIGH 0 / MEDIUM 2 / NIT 6）修订，8 条全部采纳，无搁置、无驳回。修订时复核了源码：`NodeLibrary.cs` 的 `_operators ??= ScanPlugins()` 与 `AppDomain.CurrentDomain.GetAssemblies()` 扫描；`GaussianBlurNode` 位于 `Sz3D.Plugins.Algorithms`（`Image2D/ImageProcessingNodes.cs`）且带 `[NodeType]`，可作为测试中“反射优先”的真实样例。

## 评审意见回应（第一轮）

| # | 级别 | 处理 | 落点 |
|---|---|---|---|
| 1 | HIGH | **采纳**。探测、配置的 `Exec` 设 `IgnoreStandardErrorWarningFormat="true"`；构建的 `Exec` 设为 `$(Sz3DNativeBuildErrorsAsWarnings)`（props 中规范化为字面 true/false）。说明严格模式下 MSVC 错误与 SZ3D003 各报一次。验收 3、4 增加“退出码 0、错误数 0”检查 | FR-3.2、FR-3.3、验收 3/4、D12 目标 1 |
| 2 | MEDIUM | **采纳**。去掉 `IsSnapToTickEnabled`；`NumericValue` setter 量化（附加按步长小数位去噪）→ 限制 → 幂等跳过；XAML 特性顺序固定为 Minimum、Maximum、Value，Min/Max/Step 用 OneTime；补 4 条 VM 用例和 1 条 STA 模板实例化“不写回”用例 | D9.2、D9.4、D15、验收 10 |
| 3 | MEDIUM | **采纳方案 (a)**。`sz3d_create` 成功后清空 `_pushed`，首次执行全量推送；D9.1 的 `DefaultValue` 注释、D7.2 的不变量表述、D10.4 的 `default` 行统一为“宿主不依赖原生初值；描述符 default 可缺省，由解析器推导并规范化，只用作宿主缓存初值”。不选 (b)，因为把 default 改为必需会拒绝本可正常工作的手写 DLL，而 (a) 的代价只是首次执行多几次 `set_param` | D7.2、D9.1、D9.3、D10.4、D15 |
| 4 | MEDIUM | **采纳**。D10.2 给出完整伪代码：创建后用 `Interlocked.Exchange` 发布句柄并二次检查 `_disposed`；`DangerousAddRef` 先于任何使用 op 指针的调用；`Dispose` 用 `Interlocked.Exchange` 置标志并取出句柄。附竞态分析，补 3 条单元用例（SetParam 中 Dispose、Create 中 Dispose、Dispose 后执行） | D6 释放、D10.2、D15 |
| 5 | MEDIUM | **采纳**。改用 `NativeLibrary.Load` 并捕获 `DllNotFoundException`/`BadImageFormatException`，日志写 `ex.Message`；另加“单个文件处理意外异常”一行兜底 | D10.1、D10.3、D15 |
| 6 | MEDIUM | **采纳**。ABI 改为 `const int32_t* cancel_flag`；SDK 用 `std::atomic_ref<int32_t>(*const_cast<int32_t*>(flag_)).load(acquire)`；注明 `NativeMemory.AllocZeroed` 的对齐满足要求 | D2.2、D6 |
| 7 | MEDIUM | **采纳**。新增 `Interop/NativeStatusNames.cs`，`ToAbiName` 显式 switch，未知值 `SZ3D_STATUS_{n}`；D5 消息格式改用它；逐项单元测试 | D1、D5、验收 14、D15 |
| 8 | MEDIUM | **采纳**。`Build` 增加 `providers` 参数且不做发现；`NodeLibrary.DiscoverProviders` 只实例化顶层 public 类型；测试 fake 为 `internal sealed` 并以实例传入；加守护用例 | D11、D15 |
| 9 | MEDIUM | **采纳**。`Sz3DBuildNative` 改为 `BeforeTargets="BeforeBuild"`；`Sz3DIncludeNativeBinaries` 保持 `BeforeTargets="AssignTargetPaths"` 且不调用 CMake | D12 目标 1/2 |
| 10 | MEDIUM | **采纳**。D13 记录两份未跟踪文件的 SHA256 基线（已在本次修订时实测），规定实现前后各核验一次；`MainWindow.xaml` 基线 diff 存档；提交时禁止暂存目录，只按两个具体文件路径暂存 `Views/Parameters` | D13、验收 18 |
| 11 | NIT | **采纳**，并更正：实测该元素为 L514–L555，统一表述为“替换整个 `ItemsControl` 元素，以内容定位” | D9.4、D13 |
| 12 | NIT | **采纳**。文案唯一定义在 D10.3，验收 5 用 `Contains` 匹配前半句 | 验收 5、D10.3 |
| 13 | NIT | **采纳**。min/max（含 ToolTip）用 `ToString("R", InvariantCulture)` | D9.1、D9.2、验收 10 |
| 14 | NIT | **采纳**。`input_count == 0` 时 `inputs` 可为 NULL，SDK 不得解引用；补 CTest 用例 | D2.2、D15 |
| 15 | NIT | **采纳并加强**。用标量循环做有界 NUL 扫描，再 `PtrToStringUTF8(ptr, len)`；没有采用评审示例中的 `new ReadOnlySpan<byte>(p, 1<<20).IndexOf(0)`，因为对并不存在 1 MiB 的内存构造 span，向量化搜索可能越过 NUL 读到未映射页 | D10.1 |
| 16 | NIT | **采纳**。SDK enum 匹配不区分 ASCII 大小写、成员存索引；补 CTest 用例 | D7.2、D15 |
| 17 | NIT | **采纳**。补 `Interop/NativeCallResult.cs`、`Interop/NativeStatusNames.cs`、两个测试项目各自的 `NativeFactAttribute.cs`（独立副本，理由见 D1）、`StaTestHelper.cs` | D1、D15、D17 |
| 18 | NIT | **采纳**。接受系统默认 Slider 外观，仅设 `Foreground="{DynamicResource PrimaryForeground}"` | D9.4 |
| 19 | NIT | **采纳**。写明字典中先声明 5 个模板、最后声明选择器 | D9.4 |
| 20 | NIT | **采纳**。`SZ3D_STATIC_ASSERT` 宏按 `__cplusplus` 选择 `static_assert` / `_Static_assert` | D2.1、验收 16 |
| 21 | NIT | **采纳**。仅在（显式或由 `CMAKE_GENERATOR` 推断的）VS 生成器下传 `-A x64`；非 VS 生成器由 CMakeLists 的 x64 检查兜底 | D12 |
| 22 | NIT | **采纳**。NoExports 只断言“恰好一条相关 error 且未注册算子” | D15 |
| 23 | NIT | **采纳**。统一为“持 `_gate` 时短暂获取 `_paramsGate` 拷贝 `_values`”，并写明锁顺序 | D6、D9.3 |
| 24 | NIT | **采纳**。规定“未注册任何算子的库一律 Free”，覆盖 pluginId 重复与全部算子被跳过；D10.3 补对应行 | D3、D10.3 |

评审列出的“未核实”项的处理：FsCheck 兼容性沿用 D15 已有的回退方案；跨两级引用的传递复制在 D12 第 5 点规定了核验方法和固定回退做法；A4 的依赖搜索语义不影响本次交付（示例库无依赖），保留在 D16；NoExports 的失败路径已由 #22 消除依赖；C++ 编译结果在实现阶段由构建与 CTest 验证。

## 评审意见回应（第二轮）

| # | 级别 | 处理 | 落点 |
|---|---|---|---|
| 1 | MEDIUM | **采纳**。第 4 步改为对每个声明输出都 `SetOutput<object?>`（NONE → null），覆盖同名输入键；步骤 1–3 包进 try，catch 中把全部输出清为 null 后 `throw;`（缺少输入、取消、原生失败都覆盖）；删除“NONE 时不调用 SetOutput”用例，改为“NONE → 同名键为 null”和“失败后全部输出键为 null”两条 | D2.2、D10.2、D15 |
| 2 | MEDIUM | **采纳**。`MainViewModel` 增加 `_isRunning`；`RunGraphAsync`（改为 internal）、`NewProject`、`LoadProject` 运行中直接返回并提示“正在运行，请等待本次运行结束”；R5 去掉“重入不修”的表述；D16 改评“中——已通过 `_isRunning` 防护”；新增 `MainViewModelRunGuardTests` | R5、D6、D15、D16、D17 |
| 3 | MEDIUM | **采纳**。`enable_testing()` 紧跟 `project()`，早于 `add_subdirectory`；给出完整 CMakeLists 顺序；所有 ctest 命令加 `--no-tests=error` | D7.3、D15 |
| 4 | MEDIUM | **采纳**。WPF csproj 增加 `InternalsVisibleTo Sz3D.Presentation.WPF.Tests`；D9.1 增加可见性表，所有 Core 新类型为 public 并带 XML 注释 | D9.1、D12、D15、D17 |
| 5 | MEDIUM | **采纳**。VM 增加 `Group`；分组标题写死为默认 `Collapsed` + `DataTrigger(ShowGroupHeader=True)` 的 Style（抽为 `ParameterGroupHeaderStyle`，声明在模板之前）；STA 测试断言 Group 为 null 时标题为 Collapsed | D9.2、D9.4、D15 |
| 6 | MEDIUM | **采纳**。`SelectedOption` set 遇 null 直接 return；`Normalize(d, raw)` 中 `ThrowIfNull(d)`，`raw` 为 null 返回 Fail("值不能为空")；两种 `SetValue` 遇 null 返回 Fail；补 VM、Codec、两种参数源的 null 用例。另规定 `Text`/`SerializedValue` 的 null 照常走 `TrySet`（只会来自损坏的工程文件，记 warning 是正确反馈），并写明与今天的细微差异 | D9.1、D9.2、D9.3、D15 |
| 7 | NIT | **采纳**。标签、TextBox、CheckBox 逐一保留 `VerticalAlignment="Center"`，TextBox 保留 `HorizontalAlignment="Stretch"` | D9.4 |
| 8 | NIT | **采纳**。标题改为“公共属性只增不减；构造函数替换为 …” | D9.2 |
| 9 | NIT | **采纳**。无参构造不固定目录，发现时用 `context.BaseDirectory\plugins\native`；显式目录构造时忽略 `context.BaseDirectory` | D10.3、D11 |
| 10 | NIT | **采纳**。`StaTestHelper` 先触发 `PackUriHelper.UriSchemePack`，再用完整 pack URI 加载字典 | D15 |
| 11 | NIT | **采纳**。给出固定回退方案：Slider 用静态 0–1，绑定 `NormalizedValue`/`NormalizedStep`，仍走量化、限制、幂等流程；STA 测试失败即切换，并补两条 VM 用例 | D9.4 |
| 12 | NIT | **采纳**。选择“支持单配置生成器”，而不是“声明仅支持 VS”：D12 已经按 `CMAKE_GENERATOR` 兼容 Ninja，改成仅支持 VS 反而是回退。配置失败时删除 `CMakeCache.txt` 和 `CMakeFiles`；单配置生成器追加 `-DCMAKE_BUILD_TYPE`，并使用按配置分开的构建目录 `_Sz3DEffectiveBuildDir`；VS 仍是主支持路径，单配置只做手工冒烟 | D12、D15 |
| 13 | NIT | **采纳**。D10.3 增加“Int 输出超出 Int32 范围”一行 | D10.3 |

评审“未核实”项的处理：
- 严格模式下，`Exec` 解析到规范格式的错误行后返回 false，目标中止，`SZ3D003` 可能发不出来。处理：构建 `Exec` 增加 `ContinueOnError="ErrorAndContinue"`（错误仍记为错误，目标继续执行）；验收 4 改为“MSVC 错误至少一条，SZ3D003 恰好一次”（D12、R4）。
- 对文本文件调用 `NativeLibrary.Load` 时抛出的异常类型未核实。处理：`TryLoad` 的 try 只包住 `Load` 一个调用，改为捕获全部异常，保证 Bad DLL 的消息前缀与异常类型无关（D10.1、D10.3）。
- Slider 与 ComboBox 在 DataTemplate 中的绑定激活顺序：分别由 #11 的固定回退方案和 #6 的 null 防护覆盖，由 STA 测试证实。
- FsCheck 兼容性、跨两级引用的传递复制、`Mat.FromPixelData` 签名、C++ 编译与 `/MT`：沿用 v2 已有的回退方案，在实现阶段由构建和测试验证。

## 评审意见回应（第三轮）

| # | 级别 | 处理 | 落点 |
|---|---|---|---|
| 1 | MEDIUM | **采纳**。D5 用逐导出表替换“每个导出都按此模式”：`sz3d_abi_version`、`sz3d_last_error` 为 `noexcept`、不清空、无 try；`sz3d_describe` 入口清空，catch 链变体返回 NULL；4 个状态码导出走 catch 链；`sz3d_destroy` 为 `noexcept` + `try { delete op; } catch (...)`。另规定 `set_last_error` 自身 `noexcept`（内部吞 `bad_alloc`，避免 catch 分支二次抛出）。D2.2 注释与 D3 有效期改为“下一次调用除 `sz3d_last_error`、`sz3d_abi_version` 以外的 `sz3d_*`”。CTest 增加“失败后连续两次（中间夹一次 `abi_version`）读取相同非空消息、成功调用后为空”用例 | D2.2、D3、D5、D15 |
| 2 | MEDIUM | **采纳**。(a) D4.2 增加按组判定规则、文案与“只在整组有效时 pin”，并写明不变量归属宿主 marshaller；D10.3 增加“输入点云可选组不完整”一行。(b) D10.3 增加“输出校验规则”块，覆盖图像（宽高、format、data、stride、尺寸溢出，long 计算）、点云、字符串（含有界长度扫描）、Bool、Int，并固定 `{具体原因}` 文案，检查先于 `Mat.FromPixelData` 等任何读取。D15 增加只设 R / 只设 NX（Execute 调用 0 次）及 8 种非法输出的参数化用例，断言输出键清空 | D4.2、D10.3、D15 |
| 3 | NIT | **采纳**。“留作后续。”之后断开，另起“**取消**”条目，原文不动 | D6 |
| 4 | NIT | **采纳**。改为“除 `TcpCameraNode` 非模拟模式外都同步执行”，说明原生 `Task.Run` 把重入从偶发变为必然，`_isRunning` 对两者都生效 | D6 |
| 5 | NIT | **采纳**。`NodeLibrary` 改为单个 `Lazy<(Operators, Diagnostics)>` 与 `Lazy<Groups>`，均 `ExecutionAndPublication`，给出代码；D15 增加并发首次访问用例 | D11、D15 |
| 6 | NIT | **采纳两种方案的合并**：测试专用 `NodeBase` 子类一律不加 `[NodeType]`，经手工 `OperatorDescriptor` 传入；“反射优先”用例改用真实插件程序集里的 `GaussianBlurNode`，测试程序集中不定义任何 `[NodeType]` 类型。在此前提下保留“TypeId 不以测试程序集名开头”与“不含 fake TypeId”两条守护断言 | D11、D15 |
| 7 | NIT | **采纳**。属性测试同时标 `[Property(MaxTest = 200)]` 与 `[Trait("Category", "Property")]` | D15 |
| 8 | NIT | **采纳**。`ShowGroupHeader` 定为 `get => _showGroupHeader; internal set => Set(ref _showGroupHeader, value);`，由 `NodeEditorViewModel` 在构造后设置 | D9.2 |

评审“未核实”项的处理：
- `dotnet publish` 是否带上 `plugins\native`：D15 手工验收增加一步实测，并给出固定回退（`ComputeResolvedFilesToPublishList` 之后把 DLL 加入 `ResolvedFileToPublish`）。
- `/p:TreatWarningsAsErrors=true` 下 `SZ3D001/002` 与 MSVC 警告是否升级：D15 手工验收增加一步实测并记录；若升级，视为该开关的预期语义，不做规避，只在文档 §7 中说明需装好 CMake 或加 `Sz3DSkipNativeBuild`。
- 其余未核实项（FsCheck 兼容性、两级引用复制、绑定激活顺序、`NativeLibrary.Load` 对文本文件的异常类型）在 v3 中已有回退或统一处理，保持不变。
