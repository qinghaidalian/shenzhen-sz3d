# Implementation Plan：C++ 算子 SDK 与统一参数面板（cpp-operator-sdk）

依据：`design.md` v4（APPROVED，第 4 轮评审 `design-review.md` 无阻塞项，3 条 NIT 已并入下文）、`baseline-status.md`。
环境：仓库 `d:\kiro\Sz3D`，分支 `feature-Dev`，**原地工作，不建 worktree，不提交（no commits）**。
工具链：.NET SDK 10.0.403、VS 18 Community MSVC x64（`C:\Program Files\Microsoft Visual Studio\18\Community`）、CMake 4.4（`C:\Program Files\CMake\bin\cmake.exe`）。
基线：规划时 `dotnet build Sz3D.sln` 已实测通过（0 警告 0 错误）；两个未跟踪受保护文件的 SHA256 与 D13 一致；`git diff -U0 MainWindow.xaml` 仍为 3 个块（`@@ -7,0 +8 @@`、`@@ -323,0 +325,5 @@`、`@@ -329,0 +336,5 @@`）。

所有路径一律用绝对路径；下文 `{R}` = `d:\kiro\Sz3D`。

---

## 规划阶段做出的决定（偏离或补充 design.md 的地方）

1. **MainWindow.xaml 完全不修改**（偏离 D9.4 / D13 / 验收 18 中的“单块替换”）。步骤指令把 `MainWindow.xaml` 列为“不得修改”的受保护文件，比设计中的“只改一块”更严格，所以以步骤指令为准。做法：新增 View 层辅助类 `Views/Parameters/ParameterPanelTemplateBinder.cs`，提供 `static bool Apply(DependencyObject? root, DataTemplateSelector selector)`。它沿 `LogicalTreeHelper` 递归查找 `ItemsSource` 绑定路径为 `Parameters` 的 `ItemsControl`，`ClearValue(ItemsControl.ItemTemplateProperty)` 后把 `ItemTemplateSelector` 设为传入的 selector。`MainWindow.xaml.cs` 构造函数在 `InitializeComponent()` 与 `DataContext = _viewModel;` 之后调用 `ParameterPanelTemplateBinder.Apply(FindAnchorable(IdProps)?.Content as DependencyObject, (DataTemplateSelector)FindResource("ParameterEditorSelector"))`；返回 false 时调用 `_viewModel.AppendRenderLog("warning", "属性面板参数编辑模板未能应用，已回退为旧模板")`。效果与设计中改 XAML 相同（同一字典、同一选择器、同一组模板），`MainWindow.xaml` 的 SHA 与 diff 都不变。理由：受保护文件里有用户未提交的坐标轴改动，不碰它就没有任何误伤风险；`MainWindow.xaml.cs` 是 View 层代码，可以引用 `System.Windows.Controls`，符合 MVVM 规范。验收 18 相应改为：`git diff -U0 MainWindow.xaml` 与实现前存档的 `mainwindow-baseline.diff` **逐字节相同**。
2. **开发文档**：按步骤指令新建中文开发指南 `{R}\docs\C++算子开发指南.md`，内容覆盖 D14 要求的全部条目。同时在 `{R}\docs\算子调用流程.md` 末尾追加一段简短的“§7 C++ 算子”，说明调试方法并链接到新指南。D14 原本写的是“不新建 md”，这里以步骤指令为准。
3. **评审 NIT 并入**：
   - NIT-1：不修改 `TcpCameraNode.cs`（它在 `ConfigureAwait(false)` 之后于线程池调用 `ctx.SetOutput`，属于既有问题）。在 `design.md` 的 R5“修复已有问题”一条后补一句说明，开发指南的“已知限制”里也写上。
   - NIT-2：`NativeOperatorNode.ExecuteAsync` 的清理 catch 写成 `catch (Exception) { /* 只清理同名输入残留；日志由 NodeEditorViewModel 的失败路径统一记录 */ …; throw; }`。
   - NIT-3：`NativeOutputReader` 在点云 `count == 0` 时直接构造 `X/Y/Z` 为空数组、`R/G/B/NX/NY/NZ` 为 null 的 `PointCloud`，不读取任何指针；新增对应单元测试。
4. **提交**：本工作流不提交。每个特性完成后只要求构建和测试通过，并在 FEAT 文件中记录结果。

---

## 阶段与条目（按依赖排序；每条完成后解决方案都应可构建）

### 阶段 0：基线存档

- [ ] 0. 存档受保护文件基线。
      运行 `git diff -U0 src/Sz3D.Presentation.WPF/MainWindow.xaml > {R}\.agents\tasks\cpp-operator-sdk\mainwindow-baseline.diff`（注意用 `Out-File -Encoding utf8` 或 `git diff ... --output=<path>` 避免 PowerShell 改编码；推荐 `git diff -U0 --output=.agents/tasks/cpp-operator-sdk/mainwindow-baseline.diff src/Sz3D.Presentation.WPF/MainWindow.xaml`）；再运行 `Get-FileHash` 核对 D13 的两个 SHA256（规划时已核对一致）。
      Files: `{R}\.agents\tasks\cpp-operator-sdk\mainwindow-baseline.diff`
      Verify: 文件存在，内容含 3 个 `@@` 块。

### 阶段 1：C++ SDK 头文件（Sz3D.Native.Sdk）

- [ ] 1. 按 D1、D2、D5、D6、D7 创建只有头文件的 SDK 和 CMake INTERFACE 库。
      - `abi.h`：D2.1 的结构体和枚举、D2.2 的 8 个导出声明、`SZ3D_EXPORT`、`SZ3D_STATIC_ASSERT`（80/24/88 字节，`offsetof(sz3d_value,u)==8`），自行包含 `<stdint.h>` 和 `<stddef.h>`。
      - `status.hpp`：`sz3d::Error`（携带任意 int32 码）和 `sz3d::Cancelled`。
      - `types.hpp`：`PointCloudView`/`PointCloudBuffer`/`ImageView`/`ImageBuffer`/`ImageFormat`。
      - `param_spec.hpp`：`ParamKind`、`ParamSpec`，以及构建期检查（名称正则、重复、默认值越界、enum 默认值、min > max）。
      - `operator.hpp`：`OperatorBase`、`Operator<D>`（CRTP；enum 不区分 ASCII 大小写匹配；错误文案按 D7.2）、`Spec<D>`、`ExecContext`（`cancelled()` 用 `std::atomic_ref` acquire 读）。
      - `registry.hpp`：Meyers 单例，提供 `SZ3D_REGISTER_OPERATOR`。
      - `plugin.hpp`：`SZ3D_DEFINE_PLUGIN` 按 D5 的逐导出表生成 8 个导出；`set_last_error` 为 `noexcept`；`sz3d_last_error` 和 `sz3d_abi_version` 不修改 last_error。
      - `detail/json_writer.hpp`：转义 `"`、`\`、控制字符（输出 `\u00XX`），非 ASCII 原样输出。
      - `detail/parse.hpp`：基于 `from_chars`，拒绝 NaN/Inf 和尾随垃圾，允许前后空白。
      - `utf8.hpp`：`utf8_path`。
      - `sdk.hpp`：总头文件。
      - `CMakeLists.txt`：`sz3d_sdk` INTERFACE 库、`sz3d::sdk` 别名、`cxx_std_20`、`option(SZ3D_BUILD_SDK_TESTS ON)`。
      - `cmake/Sz3DOperatorLibrary.cmake`：`sz3d_add_operator_library(<name> SOURCES ...)`，编译选项 `/W4 /permissive- /utf-8 /EHsc /Zc:__cplusplus`，静态 CRT，输出到 `${SZ3D_OUTPUT_ROOT}/$<CONFIG>`，非 x64 时 FATAL_ERROR。
      - `tests/sdk_selftest.cpp`：覆盖 D15 第一行列出的全部 CTest 用例，包括 last_error 只读语义、`execute(op, NULL, 0, NULL)`、de-DE locale 下的解析、enum 大小写。
      Files（全部新建）：
      `{R}\src\Sz3D.Native.Sdk\CMakeLists.txt`、`{R}\src\Sz3D.Native.Sdk\cmake\Sz3DOperatorLibrary.cmake`、
      `{R}\src\Sz3D.Native.Sdk\include\sz3d\{abi.h, sdk.hpp, status.hpp, types.hpp, param_spec.hpp, operator.hpp, registry.hpp, plugin.hpp, utf8.hpp}`、
      `{R}\src\Sz3D.Native.Sdk\include\sz3d\detail\{json_writer.hpp, parse.hpp}`、`{R}\src\Sz3D.Native.Sdk\tests\sdk_selftest.cpp`
      Verify：与条目 2 一起验证（SDK 自测由 Algorithms 顶层工程收集）。

### 阶段 2：示例 C++ 算子库 + CMake

- [ ] 2. 创建示例库和测试算子库（D7.3 命令顺序固定：`enable_testing()` 紧跟 `project()`，早于 `add_subdirectory(../Sz3D.Native.Sdk sdk)`）。按 D8 实现 4 个算子：VoxelDownsample（21 位打包键、按首次出现顺序分配槽位、Centroid/First、颜色与法向规则、每 65536 点检查一次取消）、PassThroughFilter（Min ≤ Max 约束）、ImageThreshold（BT.601 近似，严格大于）、XyzFileReader（`utf8_path`、表头、注释、分隔符、Scale）。另实现 TestOperators（pluginId `sz3d.native.testops`）：Echo、Throw（4 种模式，Sz3dError 模式用码 1000）、WaitForCancel。`Plugin.cpp` 是全库唯一调用 `SZ3D_DEFINE_PLUGIN("sz3d.native.algorithms", "Sz3D C++ 示例算子库", "1.0.0")` 的地方；TestOperators.cpp 自带一份 `SZ3D_DEFINE_PLUGIN("sz3d.native.testops", …)`。`CMakePresets.json` 提供 x64-debug 和 x64-release 两个预设，生成器为 VS 18 2026，`-A x64`。
      Files（全部新建）：
      `{R}\src\Sz3D.Native.Algorithms\CMakeLists.txt`、`{R}\src\Sz3D.Native.Algorithms\CMakePresets.json`、
      `{R}\src\Sz3D.Native.Algorithms\src\{Plugin.cpp, VoxelDownsample.hpp, VoxelDownsample.cpp, PassThroughFilter.hpp, PassThroughFilter.cpp, ImageThreshold.hpp, ImageThreshold.cpp, XyzFileReader.hpp, XyzFileReader.cpp}`、
      `{R}\src\Sz3D.Native.Algorithms\testops\TestOperators.cpp`
      Verify：
      ```powershell
      & "C:\Program Files\CMake\bin\cmake.exe" -S d:\kiro\Sz3D\src\Sz3D.Native.Algorithms -B d:\kiro\Sz3D\artifacts\native\build -A x64 -DSZ3D_OUTPUT_ROOT=d:/kiro/Sz3D/artifacts/native/bin
      & "C:\Program Files\CMake\bin\cmake.exe" --build d:\kiro\Sz3D\artifacts\native\build --config Debug --parallel
      & "C:\Program Files\CMake\bin\ctest.exe" -C Debug --test-dir d:\kiro\Sz3D\artifacts\native\build --no-tests=error --output-on-failure
      ```
      预期：构建 0 错误，`artifacts\native\bin\Debug\` 下有 `Sz3D.Native.Algorithms.dll/.pdb` 和 `Sz3D.Native.TestOperators.dll`；ctest 结果为 `100% tests passed`。Release 配置同样构建一次。另用 `dumpbin /exports`（VS 开发者环境）或桥接测试确认 8 个导出都存在。

### 阶段 3：C# 统一参数模型 + C# 算子适配

- [ ] 3. 在 Core 中新增统一参数抽象和动态算子契约（D9.1），全部为 public，并带完整 XML 文档注释。`NodeParameterAttribute` 原位做纯增量扩展：`DisplayName`、`Description`、`Group`、`Unit`、`Minimum`/`Maximum`/`Step`（默认 `double.NaN`）、`IsFilePath`、`FileFilter`。
      Files：新建 `{R}\src\Sz3D.Core.Infrastructure\Contracts\{ParameterKind.cs, ParameterDescriptor.cs, INodeParameterSource.cs, IDynamicOperatorProvider.cs, OperatorDiscoveryContext.cs, OperatorDiagnostic.cs}`；修改 `{R}\src\Sz3D.Core.Infrastructure\Contracts\INodePlugin.cs`
      Verify：`dotnet build d:\kiro\Sz3D\Sz3D.sln` 成功。

- [ ] 4. 实现 `ParameterValueCodec`（D9.1 的规则和固定错误文案；min/max 用 `ToString("R", InvariantCulture)`）、`ReflectionParameterSource`（按 `ConcurrentDictionary<Type, Entry[]>` 缓存；Kind 推断；`GetValue`/`SetValue` 与现有 `ParameterViewModel.TrySetFromString` 的转换和异常捕获逐字一致；null 返回 Fail("值不能为空")；只有显式设置了范围时才检查范围）和 `NodeParameterSources.For`。
      Files：新建 `{R}\src\Sz3D.Core.Infrastructure\Parameters\{ParameterValueCodec.cs, ReflectionParameterSource.cs, NodeParameterSources.cs}`
      Tests（新建；在 `{R}\tests\Sz3D.Core.Infrastructure.Tests\Sz3D.Core.Infrastructure.Tests.csproj` 中加 `<PackageReference Include="FsCheck.Xunit" Version="3.1.0" />`）：
      - `{R}\tests\Sz3D.Core.Infrastructure.Tests\Parameters\ParameterValueCodecTests.cs`：每种 kind 的合法、非法、边界值；raw 为 null 返回 Fail；d 为 null 抛异常；enum 不区分大小写；NUL 字符；长度 4096；**FsCheck** 两条属性：有限 double 在范围内时“Normalize 后再解析”值不变，越界必定失败。属性测试同时标 `[Property(MaxTest = 200)]` 和 `[Trait("Category","Property")]`。
      - `{R}\tests\Sz3D.Core.Infrastructure.Tests\Parameters\ReflectionParameterSourceTests.cs`：**C# 参数描述符不变**。描述符顺序等于 `GetProperties()` 顺序；DisplayName 缺省为 Name；ValueTypeName 等于 `PropertyType.Name`；Kind 推断表；旧行为对照（`"abc"`→int 返回 Fail 且值不变；enum 接受数值字符串；setter 抛异常时取内层消息；null 返回 Fail 且不抛）。测试用的 NodeBase 子类不加 `[NodeType]`。
      - `{R}\tests\Sz3D.Core.Infrastructure.Tests\Parameters\NodeParameterSourcesTests.cs`
      Verify：`dotnet test d:\kiro\Sz3D\tests\Sz3D.Core.Infrastructure.Tests` 全部通过；`dotnet test d:\kiro\Sz3D\tests\Sz3D.Core.Infrastructure.Tests --filter "Category=Property"` 至少选中 2 条测试并通过。若 FsCheck.Xunit 3.1.0 与 xunit 2.9.2 不兼容，改用最近的 3.x 补丁版本并在 FEAT findings 中注明。

### 阶段 4：WPF 统一参数面板（C# 算子先走新路径，原生部分尚未接入）

- [ ] 5. 重构 `ParameterViewModel`（D9.2）：构造函数改为 `(INodeParameterSource, ParameterDescriptor, Action<string,string>?, IFileDialogService?)`；新增 `Label`、`ToolTip`、`Kind`、`EditorKind`、`Options`/`SelectedOption`（null 静默忽略）、`Minimum`/`Maximum`/`Step`/`NumericValue`（量化 → 限制 → 幂等）、`BrowseCommand`、`Group`、`ShowGroupHeader`（`internal set`）；`IsBool`、`Text`、`SerializedValue`、`BoolValue` 语义不变；warning 文案逐字不变。新增 `ParameterEditorKind` 枚举。`IFileDialogService` 增加 `OpenFile(title, filter, initialPath)`，`FileDialogService` 用 `OpenFileDialog` 实现。`NodeEditorViewModel`：`AddNodeInternal` 改用 `NodeParameterSources.For`，并设置 `ShowGroupHeader`；新增 `AttachFileDialogService`；`DeleteNode`/`Clear` 对 `IDisposable` 实例调用 Dispose（try/catch 中记 warning）。`MainViewModel`：注入 dialogs；增加 `_isRunning` 重入防护；`RunGraphAsync` 改为 internal；`NewProject`/`LoadProject` 第一行加运行中防护。（把 `NodeLibrary.Diagnostics` 写进日志放在条目 7，因为 `Diagnostics` 在条目 7 才出现。）
      Files：修改 `{R}\src\Sz3D.Presentation.WPF\ViewModels\{ParameterViewModel.cs, NodeEditorViewModel.cs, MainViewModel.cs}`、`{R}\src\Sz3D.Presentation.WPF\Services\{IFileDialogService.cs, FileDialogService.cs}`；新建 `{R}\src\Sz3D.Presentation.WPF\ViewModels\ParameterEditorKind.cs`；`{R}\src\Sz3D.Presentation.WPF\Sz3D.Presentation.WPF.csproj` 增加 `<InternalsVisibleTo Include="Sz3D.Presentation.WPF.Tests" />`。测试中实现 `IFileDialogService` 的 fake 要同步补上 `OpenFile`（先 grep 现有实现）。
      Verify：`dotnet build d:\kiro\Sz3D\Sz3D.sln` 成功；`dotnet test d:\kiro\Sz3D\tests\Sz3D.Presentation.WPF.Tests` 中现有测试全部通过。

- [ ] 6. WPF 视图层：`ParameterEditors.xaml`（声明顺序：先 `ParameterGroupHeaderStyle`，再 5 个模板，最后是 `ParameterEditorSelector` 实例；Slider 特性的书写顺序按 D9.4；不设 `IsSnapToTickEnabled`；所有控件设置 `AutomationProperties.Name`，浏览按钮设为“浏览文件”）、`ParameterEditorTemplateSelector.cs`、`ParameterPanelTemplateBinder.cs`（决定 1）。`App.xaml` 在 `Themes/Dark.xaml` **之后**合并 `Views/Parameters/ParameterEditors.xaml`。`MainWindow.xaml.cs` 构造函数调用 Binder。**不修改 `MainWindow.xaml`，不打开 `Views/AxisGizmo.cs`。**
      Files：新建 `{R}\src\Sz3D.Presentation.WPF\Views\Parameters\{ParameterEditors.xaml, ParameterEditorTemplateSelector.cs, ParameterPanelTemplateBinder.cs}`；修改 `{R}\src\Sz3D.Presentation.WPF\App.xaml`、`{R}\src\Sz3D.Presentation.WPF\MainWindow.xaml.cs`
      Tests（新建）：
      - `{R}\tests\Sz3D.Presentation.WPF.Tests\StaTestHelper.cs`（STA 线程；先触发 `PackUriHelper.UriSchemePack`）
      - `{R}\tests\Sz3D.Presentation.WPF.Tests\ViewModels\ParameterViewModelTests.cs`（D15 所列全部用例，使用 fake source 和 fake dialogs）
      - `{R}\tests\Sz3D.Presentation.WPF.Tests\ViewModels\MainViewModelRunGuardTests.cs`（BlockingNode 不加 `[NodeType]`）
      - `{R}\tests\Sz3D.Presentation.WPF.Tests\ViewModels\NodeEditorParameterRegressionTests.cs`：**C# 参数不回归**。GaussianBlurNode.KernelSize、LoadImageNode.FilePath、TcpCameraNode.SimMode 的名称、顺序、EditorKind（Text/Bool）、SerializedValue；Camera2DConnectNode.Pattern 的 EditorKind 为 Enum，且有 4 个选项；C# 节点 `ToProjectFile → LoadProjectFile` 往返（**.sz3d 参数序列化往返**，C# 部分）
      - `{R}\tests\Sz3D.Presentation.WPF.Tests\Views\ParameterEditorTemplateSelectorTests.cs`：每种 EditorKind 返回对应模板；非 VM 项返回 null；分组标题在两种情况下分别为 Collapsed/Visible；**模板实例化不写回**（值 `"5000"`，SetValue 调用 0 次）；另测 `ParameterPanelTemplateBinder.Apply`：在 Grid 里构造一个 `ItemsSource` 绑定到 `Parameters` 且带内联 ItemTemplate 的 ItemsControl，调用后 ItemTemplate 为 null、ItemTemplateSelector 为传入实例、返回 true；树中没有这样的控件时返回 false。
      Verify：`dotnet test d:\kiro\Sz3D\tests\Sz3D.Presentation.WPF.Tests` 全部通过。如果 STA“不写回”用例失败，**直接切换到** D9.4 的固定回退方案（静态 0–1 Slider + `NormalizedValue`/`NormalizedStep`，外加两条 VM 用例），然后重测。`git diff -U0 src/Sz3D.Presentation.WPF/MainWindow.xaml` 与 `mainwindow-baseline.diff` 逐字节相同。

- [ ] 7. 算子目录：把 `NodeLibrary.ScanPlugins` 提取到 `internal static class OperatorCatalogBuilder`，提供 `Build(assemblies, providers, baseDirectory)` 和 `SafeGetTypes`；`NodeLibrary` 改用 `Lazy<(Operators, Diagnostics)>` 加 `Lazy<Groups>`（均为 `ExecutionAndPublication`），新增 `DiscoverProviders`（只接受顶层 public、非抽象、非泛型、有公开无参构造的类型），去掉两个裸 catch，改为记诊断；TypeId 去重时反射项优先。`MainViewModel` 构造末尾把 `NodeLibrary.Diagnostics` 写进 `Logs`。
      Files：新建 `{R}\src\Sz3D.Presentation.WPF\Services\OperatorCatalogBuilder.cs`；修改 `{R}\src\Sz3D.Presentation.WPF\Services\NodeLibrary.cs`、`{R}\src\Sz3D.Presentation.WPF\ViewModels\MainViewModel.cs`
      Tests：新建 `{R}\tests\Sz3D.Presentation.WPF.Tests\Services\OperatorCatalogBuilderTests.cs`（fake provider 为 `internal sealed`；用例覆盖反射优先（GaussianBlurNode）、provider 抛异常时隔离、重复项记 warning、守护用例、`Parallel.For` 并发首次访问）。
      Verify：`dotnet build d:\kiro\Sz3D\Sz3D.sln`；`dotnet test d:\kiro\Sz3D\tests\Sz3D.Presentation.WPF.Tests`；`dotnet test d:\kiro\Sz3D\Sz3D.sln` 全部通过（证明 C# 无回归）。

### 阶段 5：原生桥接插件（Sz3D.Plugins.Native）

- [ ] 8. 创建桥接项目和互操作层：csproj（引用 Core.Infrastructure；OpenCvSharp4 和 OpenCvSharp4.runtime.win 4.10.0.20241108；`CopyLocalLockFileAssemblies=true`；`InternalsVisibleTo Sz3D.Plugins.Native.Tests`；**本条目暂不导入 props/targets**，放到条目 11）。互操作层包括：`NativeAbiConstants`（AbiVersion=1，MaxDescriptorBytes=1<<20，MaxStringBytes=16 MiB）；`NativeStatus`/`NativeStatusNames`/`NativeCallResult`/`NativeValueType`/`NativeImageFormat`；`NativeValue`/`NativePointCloud`/`NativeImage`（`StructLayout(Explicit)`，88/80/24 字节）；`INativeOperatorLibrary`；`NativePluginLibrary`（D10.1：只对 `NativeLibrary.Load` 做 try，8 个函数指针，ABI 检查，NUL 有界标量扫描）；`NativeOperatorHandle : SafeHandle`；`Utf8Buffer`（ref struct，512 字节以内用 stackalloc，否则用 ArrayPool）。描述符解析：4 个 DTO、`NativeOperatorType`、`NativeDescriptorParser`（D10.4 全部规则；区分插件级和算子级失败；default 推导并规范化；`MaxDepth=16`；kind 到 ValueTypeName 的映射按 D9.3）。`NativeOperatorException`。
      Files：新建 `{R}\src\Sz3D.Plugins.Native\Sz3D.Plugins.Native.csproj`、`{R}\src\Sz3D.Plugins.Native\{NativeAbiConstants.cs, NativeOperatorException.cs}`、`{R}\src\Sz3D.Plugins.Native\Interop\{NativeStatus.cs, NativeStatusNames.cs, NativeCallResult.cs, NativeValueType.cs, NativeImageFormat.cs, NativeValue.cs, NativePointCloud.cs, NativeImage.cs, INativeOperatorLibrary.cs, NativePluginLibrary.cs, NativeOperatorHandle.cs, Utf8Buffer.cs}`、`{R}\src\Sz3D.Plugins.Native\Descriptors\{NativePluginDescriptorDto.cs, NativeOperatorDescriptorDto.cs, NativePortDescriptorDto.cs, NativeParameterDescriptorDto.cs, NativeOperatorType.cs, NativeDescriptorParser.cs}`；执行 `dotnet sln d:\kiro\Sz3D\Sz3D.sln add d:\kiro\Sz3D\src\Sz3D.Plugins.Native\Sz3D.Plugins.Native.csproj`
      Tests：新建测试项目 `{R}\tests\Sz3D.Plugins.Native.Tests\Sz3D.Plugins.Native.Tests.csproj`（包版本与现有测试项目相同：xunit 2.9.2、Microsoft.NET.Test.Sdk 17.12.0、xunit.runner.visualstudio 2.8.2、coverlet.collector 6.0.2；`<Using Include="Xunit"/>`；引用桥接项目），并加入 sln。新建：
      - `{R}\tests\Sz3D.Plugins.Native.Tests\Interop\NativeLayoutTests.cs`：Unsafe.SizeOf 为 88/80/24，以及 `Marshal.OffsetOf` 检查的各字段偏移
      - `{R}\tests\Sz3D.Plugins.Native.Tests\Descriptors\NativeDescriptorParserTests.cs`：**描述符 JSON 解析为统一参数模型**。用 D2.4 的样例 JSON 断言得到的 `ParameterDescriptor`：Kind、DisplayName、Min/Max/Step、Unit、Options、Group、FileFilter、规范化后的 DefaultValue、ValueTypeName；D10.4 每条规则至少一个反例；坏算子只跳过自己；未知字段被忽略；default 推导规则
      Verify：`dotnet build d:\kiro\Sz3D\Sz3D.sln`；`dotnet test d:\kiro\Sz3D\tests\Sz3D.Plugins.Native.Tests` 全部通过。

- [ ] 9. 数据编组和节点：`NativeImageCodec`（ImDecode Unchanged；只支持 8 位 1/3/4 通道；`Mat.FromPixelData` 包装后编码为 PNG）、`NativeInputMarshaller` + `PinnedInputs`（D4.2 按组判定，完成判定后才 pin）、`NativeOutputReader`（D10.3 输出校验规则和固定文案，检查在任何读取之前完成；**NIT-3**：count==0 时得到空 XYZ，可选组为 null）、`NativeOperatorNode : NodeBase, INodeParameterSource, IDisposable`（D6、D9.3、D10.2：`_gate`/`_paramsGate` 的锁顺序、惰性 Create、首次全量推送和之后的差异推送、`Task.Run` 不加 `ConfigureAwait(false)`、全部输出键写入或清为 null、**NIT-2** 的 catch 注释、SafeHandle AddRef/Release、非阻塞 Dispose、取消标志用 `NativeMemory.AllocZeroed`）。
      Files：新建 `{R}\src\Sz3D.Plugins.Native\Marshalling\{NativeImageCodec.cs, NativeInputMarshaller.cs, NativeOutputReader.cs, PinnedInputs.cs}`、`{R}\src\Sz3D.Plugins.Native\NativeOperatorNode.cs`
      Tests：新建 `{R}\tests\Sz3D.Plugins.Native.Tests\NativeOperatorNodeTests.cs`（使用 fake `INativeOperatorLibrary` 和 fake `INodeExecutionContext`；覆盖 D15 中该行的全部用例：惰性创建、全量/差异推送、推送失败后重试、Create 失败后重试、状态码映射、`ToAbiName` 11 个值加 1000、NONE 写为 null、失败后全部输出键为 null、3 种 Dispose 竞态、并发执行被串行化、可选组不完整时 Execute 调用 0 次、8 种非法输出的 `[Theory]`，**另加 count==0 的输出用例**）、`{R}\tests\Sz3D.Plugins.Native.Tests\Marshalling\NativeImageCodecTests.cs`
      Verify：`dotnet test d:\kiro\Sz3D\tests\Sz3D.Plugins.Native.Tests` 全部通过。

- [ ] 10. `NativeOperatorProvider : IDynamicOperatorProvider`（public，有无参构造和 `(string directory)` 构造；x64 检查；目录不存在时记 info；按文件名排序扫描 `Sz3D.Native.*.dll`，只扫顶层；每个文件单独 try/catch；pluginId 重复处理；未注册任何算子的库调用 Free；成功时记 info，文案按 D10.3 唯一定义）。WPF csproj 增加对 `Sz3D.Plugins.Native` 的 ProjectReference。
      Files：新建 `{R}\src\Sz3D.Plugins.Native\NativeOperatorProvider.cs`；修改 `{R}\src\Sz3D.Presentation.WPF\Sz3D.Presentation.WPF.csproj`
      Verify：`dotnet build d:\kiro\Sz3D\Sz3D.sln`；`dotnet test d:\kiro\Sz3D\Sz3D.sln` 全部通过（没有原生 DLL 时 provider 只记 info，不影响 C# 算子）。

### 阶段 6：MSBuild ↔ CMake 集成

- [ ] 11. 创建 `build\Sz3D.Native.props`（D12 属性表，并规范化 `Sz3DNativeBuildErrorsAsWarnings`）和 `build\Sz3D.Native.targets`（`Sz3DBuildNative` BeforeBuild：探测、配置、构建三个 Exec，`IgnoreExitCode`/`IgnoreStandardErrorWarningFormat` 规则，构建 Exec 设 `ContinueOnError="ErrorAndContinue"`，SZ3D001/002/003，配置失败时清理缓存，stamp，单/多配置生成器处理；`Sz3DIncludeNativeBinaries` BeforeTargets=AssignTargetPaths，以 `None` 项 + Link `plugins\native\` 加入 dll 和 Debug pdb，设置 CopyToOutput/Publish）。桥接 csproj 导入这两个文件；测试 csproj 只导入 props，并增加 `Sz3DIncludeNativeTestOperators` 目标（Link `native-testops\`）。`.gitignore` 追加 `artifacts/`。首次构建后检查 `{R}\tests\Sz3D.Presentation.WPF.Tests\bin\Debug\net10.0-windows\plugins\native\Sz3D.Native.Algorithms.dll` 是否存在，不存在就在 WPF.Tests csproj 中启用 D12 第 5 点的固定回退。
      Files：新建 `{R}\src\Sz3D.Plugins.Native\build\{Sz3D.Native.props, Sz3D.Native.targets}`；修改 `{R}\src\Sz3D.Plugins.Native\Sz3D.Plugins.Native.csproj`、`{R}\tests\Sz3D.Plugins.Native.Tests\Sz3D.Plugins.Native.Tests.csproj`、`{R}\.gitignore`，必要时修改 `{R}\tests\Sz3D.Presentation.WPF.Tests\Sz3D.Presentation.WPF.Tests.csproj`
      Verify：
      - `dotnet build d:\kiro\Sz3D\Sz3D.sln`：退出码 0，生成 `{R}\src\Sz3D.Presentation.WPF\bin\Debug\net10.0-windows\plugins\native\Sz3D.Native.Algorithms.dll` 和 `.pdb`（验收 1）
      - `dotnet build d:\kiro\Sz3D\Sz3D.sln /p:Sz3DSkipNativeBuild=true`：退出码 0，输出中没有 cmake 调用，DLL 照样复制（验收 2）
      - `dotnet build d:\kiro\Sz3D\Sz3D.sln /p:Sz3DCMakeExe=C:\nonexistent\cmake.exe`：退出码 0，`0 个错误`，恰好出现 SZ3D001（验收 3）

### 阶段 7：原生集成测试（端到端）

- [ ] 12. 新建 `NativeFactAttribute`（两个测试项目各一份，DLL 缺失时 Skip，原因为“未构建 C++ 算子（CMake 缺失或已跳过）”）和集成测试，全部标 `[Trait("Category","Integration")]`：
      - `{R}\tests\Sz3D.Plugins.Native.Tests\NativeFactAttribute.cs`、`{R}\tests\Sz3D.Presentation.WPF.Tests\NativeFactAttribute.cs`
      - `{R}\tests\Sz3D.Plugins.Native.Tests\Integration\AlgorithmsLibraryTests.cs`：**端到端测试，加载示例原生 DLL、设参、执行、检查输出**。描述符含 4 个算子；VoxelDownsample 对 10×10×10 格点、LeafSize 设为 "2"（通过 `SetValue`），执行后得到 125 个质心点；Method=First 时得到原始点；颜色和法向保留规则；PassThrough 的边界、Negative、Min > Max 报错；ImageThreshold 对 BGR 和 GRAY 输入的结果是只含 {0, MaxValue} 的单通道 PNG，以及 Invert；XyzFileReader 从含中文目录的临时文件读取（表头、注释、Scale），文件不存在时报错；300 万点的开销只写到 `ITestOutputHelper`
      - `{R}\tests\Sz3D.Plugins.Native.Tests\Integration\TestOperatorsTests.cs`：Echo 往返、Throw 的 4 种模式（日志消息为 `[SZ3D_E_EXECUTION_FAILED] boom`、`SZ3D_STATUS_1000`、INTERNAL、OUT_OF_MEMORY）、WaitForCancel 在 2 秒内抛 OCE、双实例并发
      - `{R}\tests\Sz3D.Plugins.Native.Tests\Integration\NativeOperatorProviderTests.cs`：真实 DLL 副本、Bad 文本文件、NoExports（复制桥接 DLL）、other.dll、pluginId 重复
      - `{R}\tests\Sz3D.Presentation.WPF.Tests\ViewModels\NativeNodeProjectRoundTripTests.cs`：**.sz3d 参数序列化往返（原生）**。通过 NodeLibrary 创建 VoxelDownsample，修改 LeafSize 和 Method 后 `ToProjectFile`，TypeId 为 `sz3d.native.algorithms:VoxelDownsample`，Parameters 含 LeafSize/Method/KeepColor；`LoadProjectFile` 后值一致；设越界值时有 warning 且值不变（文案与验收 10 一致）；另加一条：用 `ProjectSerializer` 写入临时 `.sz3d` 文件再读回，结果相同
      Verify：`dotnet build d:\kiro\Sz3D\Sz3D.sln` 之后运行 `dotnet test d:\kiro\Sz3D\Sz3D.sln --no-build`，全部通过且原生集成测试**没有被 Skip**（用 `--logger "console;verbosity=normal"` 查看）；`dotnet test d:\kiro\Sz3D\Sz3D.sln --filter "Category!=Integration"` 通过。

### 阶段 8：开发文档

- [ ] 13. 新建中文开发指南，并在旧文档追加 §7。
      - `{R}\docs\C++算子开发指南.md`：工程布局（D1）；5 分钟上手示例（D7.1 的完整代码，加入新算子时需要改哪些文件、如何把 .cpp 加入 `sz3d_add_operator_library`）；参数自描述 API 和 6 种 kind 与 WPF 编辑控件的对应关系（Text/NumericRange/Bool/Enum/FilePath）；C# 参数如何用新的 `[NodeParameter(...)]` 命名属性得到同样的编辑器；端口与数据类型（D4）；ABI 与内存所有权（D3 摘要）；错误与取消（D5/D6）；构建开关（D12 属性表，以及 SZ3D001/002/003 的含义）；DLL 位置与命名约定；调试（启用本机代码调试）；`TreatWarningsAsErrors` 说明；已知限制（硬崩溃、不支持热重载、TcpCameraNode 既有问题）。
      - `{R}\docs\算子调用流程.md`：追加“§7 C++ 算子”，简述发现、执行流程和调试，并链接到新指南。
      - `{R}\.agents\tasks\cpp-operator-sdk\design.md`：R5 补 NIT-1 的一句话。
      Verify：两份文档中的命令都能照抄运行（至少执行一遍指南中的“构建与测试”命令）。

### 阶段 9：全量验证与记录

- [ ] 14. 运行下面的全部命令，把命令、退出码、关键输出摘录写进 `{R}\.agents\tasks\cpp-operator-sdk\verification.md`（逐项对应验收标准编号）：
      ```powershell
      cd d:\kiro\Sz3D
      dotnet build Sz3D.sln                                               # 验收 1：退出码 0；检查 plugins\native\*.dll/.pdb
      dotnet test Sz3D.sln --no-build                                     # 全部通过；原生集成测试未 Skip
      dotnet test tests\Sz3D.Core.Infrastructure.Tests --no-build --filter "Category=Property"
      & "C:\Program Files\CMake\bin\ctest.exe" -C Debug --test-dir artifacts\native\build --no-tests=error --output-on-failure
      dotnet build Sz3D.sln /p:Sz3DSkipNativeBuild=true                   # 验收 2
      dotnet build Sz3D.sln /p:Sz3DCMakeExe=C:\nonexistent\cmake.exe      # 验收 3：0 个错误，SZ3D001
      # 验收 4：在 src\Sz3D.Native.Algorithms\src\ImageThreshold.cpp 临时加一行 `undefined_symbol_x;`
      dotnet build Sz3D.sln                                               # 预期失败：至少一条 error C2065 + 恰好一条 SZ3D003
      dotnet build Sz3D.sln /p:Sz3DNativeBuildErrorsAsWarnings=true       # 预期退出码 0、0 个错误、SZ3D003 为警告
      # 然后删除临时行，重新 dotnet build Sz3D.sln 恢复
      dotnet build Sz3D.sln /p:TreatWarningsAsErrors=true /p:Sz3DCMakeExe=C:\nonexistent\cmake.exe   # 记录 SZ3D001 是否被提升
      dotnet publish src\Sz3D.Presentation.WPF -c Release -o artifacts\publish-check                  # 检查 plugins\native\Sz3D.Native.Algorithms.dll；不存在则按 D15 固定回退；检查后删除 artifacts\publish-check
      Get-FileHash src\Sz3D.Presentation.WPF\Views\AxisGizmo.cs, assets\text-pointcloud.ply -Algorithm SHA256   # 验收 18：与 D13 一致
      git diff -U0 src/Sz3D.Presentation.WPF/MainWindow.xaml | Out-String  # 与 mainwindow-baseline.diff 逐字节一致（用 git diff --output 再 fc.exe /b 比较）
      git status --short                                                  # 只出现本任务文件 + 3 个预先存在的改动；artifacts/ 被忽略
      ```
      手工验收（验收 5–9、13、可访问性）：构建后运行 `{R}\src\Sz3D.Presentation.WPF\bin\Debug\net10.0-windows\Sz3D.Presentation.WPF.exe`。能由代理检查的部分已由集成测试覆盖（日志 info 文案、算子数量、参数编辑器类型）；必须看界面的部分（Slider、下拉框、浏览对话框、3D/2D 显示）在 verification.md 中标为“待用户手工确认”，并写清操作步骤。验收 13 可以自动化：临时往 `plugins\native\` 放一个文本文件 `Sz3D.Native.Bad.dll`，由集成测试或 provider 测试覆盖，测试结束后删除该文件。
      Files：新建 `{R}\.agents\tasks\cpp-operator-sdk\verification.md`
      Verify：verification.md 覆盖验收 1–18 每一项（结果为通过、待手工确认，或附原因）。

---

## 测试清单汇总（对应步骤指令要求）

| 要求 | 测试 |
|---|---|
| 描述符 JSON 解析为统一参数模型 | `tests\Sz3D.Plugins.Native.Tests\Descriptors\NativeDescriptorParserTests.cs` |
| C# 参数描述符不变 | `tests\Sz3D.Core.Infrastructure.Tests\Parameters\ReflectionParameterSourceTests.cs`、`tests\Sz3D.Presentation.WPF.Tests\ViewModels\NodeEditorParameterRegressionTests.cs` |
| .sz3d 参数序列化往返 | `NodeEditorParameterRegressionTests.cs`（C#）、`tests\Sz3D.Presentation.WPF.Tests\ViewModels\NativeNodeProjectRoundTripTests.cs`（原生，含 ProjectSerializer 文件往返） |
| 端到端：加载示例 DLL → 设参 → 执行 → 检查输出 | `tests\Sz3D.Plugins.Native.Tests\Integration\AlgorithmsLibraryTests.cs` |
| 其余 | CTest `sz3d_sdk_selftest`；Codec（FsCheck）；VM、选择器、Binder（STA）；Catalog；NativeOperatorNode（fake）；Layout；ImageCodec；TestOperators；Provider |

## 受保护文件（全程不得修改）

- `{R}\src\Sz3D.Presentation.WPF\MainWindow.xaml`（不修改，见决定 1）
- `{R}\src\Sz3D.Presentation.WPF\Views\AxisGizmo.cs`（SHA256 `D6DFA061…71094`）
- `{R}\assets\text-pointcloud.ply`（SHA256 `ADFB535D…850FC`）
- 另外不触碰：现有 C# 算子源码（含 `TcpCameraNode.cs`）、`ProjectDtos.cs`、`ProjectSerializer.cs`、`ExecutionEngine.cs`、`PluginLoader.cs`。
