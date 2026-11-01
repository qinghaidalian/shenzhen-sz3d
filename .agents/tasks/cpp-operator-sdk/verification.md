# 验证记录：C++ 算子 SDK 与统一参数面板（cpp-operator-sdk）

- 日期：2026-11-01；仓库 `d:\kiro\Sz3D`，分支 `feature-Dev`，原地工作，未提交、未暂存。
- 工具链：.NET SDK 10.0.403；CMake 4.4（`C:\Program Files\CMake\bin\cmake.exe`）；VS 18 2026 Community，MSVC x64。
- 所有命令都在 `d:\kiro\Sz3D` 下执行。输出摘录来自中文本地化的 MSBuild / VSTest（“个警告 / 个错误 / 测试总数”）。
- 终端说明：有几条较长的命令在本代理的终端里被提前分离（显示 `^C`），但进程仍在后台跑完。这几条的退出码改为用 `cmd /c "… && (echo 0 > %TEMP%\x.exit) || (echo 1 > %TEMP%\x.exit)"` 记录，下文已注明。

## 跨 FEAT 集成复验（收敛修复第 1 轮，review.md 尚不存在）

在 FEAT-001…005 全部落地后重新跑了一遍。各 FEAT 之间没有发现接缝问题，也没有改动任何源码。

| 检查 | 命令 | 结果 |
|---|---|---|
| 构建 | `dotnet build d:\kiro\Sz3D\Sz3D.sln -nologo` | exit 0；`1 个警告 0 个错误`。唯一警告是既有的 `CS9113`（`StepExecutionController.cs(6,61)` 参数 `engine` 未读）。该文件已跟踪且未改动（`git status --short src/Sz3D.Core.Infrastructure/Execution/` 为空）；这次增量构建重新编译了 Core.Infrastructure，所以警告又出现了 |
| 全量测试 | `dotnet test d:\kiro\Sz3D\Sz3D.sln --no-build --logger "console;verbosity=normal"` | exit 1，只由下面两个既有失败引起。Native 184/184、Core.Infrastructure 84/84、Cameras 22/22、WPF 83/84（LiveCapture 偶发）、Algorithms 72/73（PLY 既有）。日志中“跳过数/已跳过”出现 0 次，**原生集成测试全部执行，没有被 Skip** |
| 属性测试 | `dotnet test tests\Sz3D.Core.Infrastructure.Tests --no-build --filter Category=Property` | exit 0；通过 2，跳过 0 |
| C++ 自测 | `ctest -C Debug --test-dir artifacts\native\build --no-tests=error --output-on-failure` | exit 0；`100% tests passed out of 1`（sz3d_sdk_selftest） |
| 受保护文件 | `Get-FileHash … -Algorithm SHA256`；`git diff -U0 --output=%TEMP%\mw.diff …MainWindow.xaml` + `fc.exe /b` | AxisGizmo.cs = `D6DFA061…FEC71094`，text-pointcloud.ply = `ADFB535D…FB8850FC`；`FC: no differences encountered`（exit 0） |

## 汇总

| 验收 | 结果 |
|---|---|
| 1 构建 + plugins\native DLL/PDB | 通过 |
| 2 `Sz3DSkipNativeBuild` | 通过 |
| 3 CMake 不存在 → SZ3D001 | 通过 |
| 4 注入编译错误（严格 / 降级） | 通过；注入行已删除，最终构建为绿 |
| 5 算子列表“C++ 算子”4 个 + info 日志 | 自动化部分通过；界面显示**待用户手工确认** |
| 6 体素降采样参数编辑器 | 自动化部分通过；滑条、悬停提示**待用户手工确认** |
| 7 文件路径“…”按钮 | 单元测试已覆盖（FEAT-002）；真实对话框**待用户手工确认** |
| 8 体素降采样 125 质心 | 集成测试通过；3D 视图**待用户手工确认** |
| 9 图像二值化 {0, MaxValue} 单通道 | 集成测试通过；2D 视图**待用户手工确认** |
| 10 越界 warning 文案、滑条量化 | 通过 |
| 11 `.sz3d` 往返 | 参数往返通过；“重新加载后运行结果一致”**待用户手工确认** |
| 12 C# 参数不回归、现有测试 | 通过；另有 2 个与本任务无关的既有失败（见下） |
| 13 `Sz3D.Native.Bad.dll` | 集成测试通过（临时目录）；应用内启动**待用户手工确认** |
| 14 Throw → `[SZ3D_E_EXECUTION_FAILED] boom`，进程存活 | 通过 |
| 15 WaitForCancel 2 秒内 OCE | 通过 |
| 16 `sizeof(sz3d_value) == 88` | 通过 |
| 17 无原生库时集成测试 Skipped | 通过（实测 21/21 Skipped） |
| 18 受保护文件 | 通过（SHA256 一致，MainWindow diff 逐字节相同） |

**与本任务无关的既有失败**（本任务没有改动相关文件，`git status` 中两者的源文件和测试文件都未出现）：

1. `Sz3D.Plugins.Algorithms.Tests.IO.PlyPointCloudReaderIntegrationTests.ParsesRealAssetFile_WhenPresent`：每次都失败，`Z 值域异常: [-0.77799773, 0.7779983]`。它读取用户未跟踪的受保护文件 `assets/text-pointcloud.ply`（哈希未变）。FEAT-002 和 FEAT-004 已记录同一失败。该测试带 `Category=Integration`，所以 `--filter "Category!=Integration"` 时不出现。
2. `Sz3D.Presentation.WPF.Tests.Services.LiveCaptureServiceTests.LoopNaturalCompletion_ResetsCapturingAndReportsStopped`：**偶发**。本次 WPF.Tests 共运行 11 次，其中 5 次只有这一条失败，其余 6 次全部通过。原因在已提交的代码里：`LiveCaptureService` 用 `loop.ContinueWith(OnLoopEnded, …, TaskContinuationOptions.None, TaskScheduler.Default)` 把收尾排到线程池，而测试在 `capture.Complete()` 之后立即断言，二者存在竞态。`LiveCaptureService.cs` 和该测试都不在本任务的改动范围内，未修改。

---

## 命令与结果

### 验收 1：`dotnet build Sz3D.sln`

```
dotnet build Sz3D.sln -nologo            → exit 0
已成功生成。 0 个警告  0 个错误
src\Sz3D.Presentation.WPF\bin\Debug\net10.0-windows\plugins\native\
  Sz3D.Native.Algorithms.dll 3314176
  Sz3D.Native.Algorithms.pdb 17928192
```

最终构建（删除注入行之后、全部验证之后）：`cmd /c` 记录的退出码 0，`0 个警告`，`0 个错误`。

### 全量测试：`dotnet test Sz3D.sln --no-build --logger "console;verbosity=normal"`

退出码 1，只由上面两个既有失败引起。各项目结果（最终一轮）：

| 项目 | 总数 | 通过 | 失败 | 跳过 |
|---|---|---|---|---|
| Sz3D.Plugins.Native.Tests | 184 | 184 | 0 | 0 |
| Sz3D.Core.Infrastructure.Tests | 84 | 84 | 0 | 0 |
| Sz3D.Presentation.WPF.Tests | 84 | 83 | 1（LiveCapture 偶发） | 0 |
| Sz3D.Plugins.Algorithms.Tests | 73 | 72 | 1（PLY 既有） | 0 |
| Sz3D.Plugins.Cameras.Tests | 22 | 22 | 0 | 0 |
| Sz3D.Core.Operators.Tests | 无可用测试（既有状态） | | | |

日志中“已跳过”出现 0 次，**原生集成测试全部执行，没有被 Skip**。随后单独重跑 WPF.Tests 3 次：84/84、84/84、83/84（又是 LiveCapture），说明 WPF 侧新增的 5 个原生集成测试稳定通过。

本特性新增的集成测试（全部 `[Trait("Category","Integration")]`）：

- `tests\Sz3D.Plugins.Native.Tests\Integration\AlgorithmsLibraryTests.cs`（12 个）、`TestOperatorsTests.cs`（7 个）、`NativeOperatorProviderTests.cs`（2 个）：21/21 通过。
- `tests\Sz3D.Presentation.WPF.Tests\ViewModels\NativeNodeProjectRoundTripTests.cs`（5 个）：5/5 通过。

`dotnet test Sz3D.sln --no-build --filter "Category!=Integration"`：Native 163/163、Core.Infrastructure 84/84、Cameras 22/22、Algorithms 71/71、WPF 78/79（失败的是 LiveCapture 偶发）。

### 属性测试：`dotnet test tests\Sz3D.Core.Infrastructure.Tests --no-build --filter "Category=Property"`

```
exit 0
已通过 ParameterValueCodecTests.FiniteDoubleWithinRange_RoundTrips
已通过 ParameterValueCodecTests.OutOfRange_AlwaysFails
测试总数: 2  通过数: 2
```

### C++ 自测：`& "C:\Program Files\CMake\bin\ctest.exe" -C Debug --test-dir artifacts\native\build --no-tests=error --output-on-failure`

```
exit 0
1/1 Test #1: sz3d_sdk_selftest ................   Passed    0.06 sec
100% tests passed out of 1
```

### 验收 2：`dotnet build Sz3D.sln -v:n /p:Sz3DSkipNativeBuild=true`

```
exit 0；0 个警告  0 个错误
-v:n 日志中 "cmake"（不区分大小写）出现 0 次
```

`plugins\native\Sz3D.Native.Algorithms.dll` 仍在输出目录中（`artifacts\native\bin\Debug\` 已有产物）。

### 验收 3：`dotnet build Sz3D.sln /p:Sz3DCMakeExe=C:\nonexistent\cmake.exe`

```
exit 0
Sz3D.Native.targets(29,5): warning SZ3D001: 未找到 CMake（C:\nonexistent\cmake.exe），已跳过 C++ 算子构建；应用仍可运行，但不含 C++ 算子。
1 个警告  0 个错误
```

### 验收 4：注入编译错误

在 `src\Sz3D.Native.Algorithms\src\ImageThreshold.cpp` 第 15 行临时加入 `undefined_symbol_x;`。

严格模式 `dotnet build Sz3D.sln`：

```
exit 1
ImageThreshold.cpp(15,3): error C2065: “undefined_symbol_x”: 未声明的标识符 [...Sz3D.Native.Algorithms.vcxproj]
Sz3D.Native.targets(65,5): error SZ3D003: C++ 算子构建失败，详见上方 CMake/MSVC 输出。
0 个警告  2 个错误        （= 1 条 C2065 + 恰好 1 条 SZ3D003；两行在末尾摘要中各重复一次）
```

降级模式 `dotnet build Sz3D.sln /p:Sz3DNativeBuildErrorsAsWarnings=true`（退出码由 `cmd /c … && echo … || echo …` 记录）：

```
exit 0
  ImageThreshold.cpp(15,3): error C2065: …     ← 作为普通高重要性消息出现，不计入错误
Sz3D.Native.targets(62,5): warning SZ3D003: C++ 算子构建失败，详见上方 CMake/MSVC 输出。
已成功生成。 1 个警告  0 个错误
```

**恢复**：删除注入行（`Select-String undefined_symbol_x src\Sz3D.Native.Algorithms\src\*.cpp` → 0 处），重新 `dotnet build Sz3D.sln`：exit 0，`0 个警告 0 个错误`，`plugins\native\Sz3D.Native.Algorithms.dll` 时间戳更新为重建时间。

### TreatWarningsAsErrors 观察（D15 手工验收第 2 项）

```
dotnet build Sz3D.sln /p:TreatWarningsAsErrors=true /p:Sz3DCMakeExe=C:\nonexistent\cmake.exe
  → exit 0；warning SZ3D001；1 个警告  0 个错误       （SZ3D001 没有被提升）
dotnet build Sz3D.sln -warnaserror /p:Sz3DCMakeExe=C:\nonexistent\cmake.exe
  → error SZ3D001；0 个警告  1 个错误                 （MSBuild 级开关会提升）
```

`TreatWarningsAsErrors` 属性只影响 C# 编译器，MSBuild `<Warning>` 任务不受它影响。D15 预期的“可能被提升”在这个属性下并不成立。开发指南 §8.4 按实测结果写明了两种开关的区别；没有做任何规避。

### FR-3.1 发布：`dotnet publish src\Sz3D.Presentation.WPF -c Release -o artifacts\publish-check`

```
exit 0（cmd /c 记录）
Sz3D.Native.Algorithms.vcxproj -> artifacts\native\bin\Release\Sz3D.Native.Algorithms.dll
Sz3D.Presentation.WPF -> D:\kiro\Sz3D\artifacts\publish-check\
artifacts\publish-check\plugins\native\Sz3D.Native.Algorithms.dll  存在（470016 字节，Release 无 PDB）
```

DLL 已在发布目录中，**不需要** D15 的回退目标，WPF csproj 未改动。检查后已删除 `artifacts\publish-check`（`Test-Path` → False）。Release 发布构建中出现的唯一警告是既有的 `CS9113`（`StepExecutionController.cs` 参数 `engine` 未读），与本任务无关。

### 验收 5–15：自动化覆盖

| 验收 | 测试 | 断言要点 |
|---|---|---|
| 5 | `NativeNodeProjectRoundTripTests.NodeLibrary_ListsFourCppOperators_AndLogsLoadInfo`；`AlgorithmsLibraryTests.Descriptor_HasFourOperators_InCppCategory` | `NodeLibrary.Groups` 中“C++ 算子”恰好 4 项（体素降采样 / 图像二值化 / 直通滤波 / 读取 XYZ 点云，均带 “(C++)”）；`NodeLibrary.Diagnostics` 有 info，`Contains("C++ 算子库 sz3d.native.algorithms 1.0.0 已加载，算子数量=4")` |
| 6 | `NativeNodeProjectRoundTripTests.VoxelDownsample_ShowsSelfDescribedEditors` | LeafSize：`NumericRange`，Label “体素尺寸 (mm)”，范围 [0.001, 10000]，步长 0.5，ToolTip 含“范围 [0.001, 10000]”；Method：`Enum`，选项 Centroid/First；KeepColor：`Bool`；分组标题只在每组第一项显示 |
| 7 | FEAT-002 `ParameterViewModelTests`（BrowseCommand 写回 Text、取消不变、dialogs 为 null 不能执行）；XyzFileReader 的 FilePath 参数和过滤器由 FEAT-004 描述符测试覆盖 | — |
| 8 | `AlgorithmsLibraryTests.Voxel_Centroid_Grid10_Leaf2_Gives125Centroids` 等 3 个 | 10×10×10 格点、`SetValue("LeafSize","2")` → 125 点，坐标集合等于 {0.5, 2.5, 4.5, 6.5, 8.5}³；First → 125 个原始点；KeepColor 决定颜色，法向总保留并重新归一化 |
| 9 | `AlgorithmsLibraryTests.Threshold_{Gray,Bgr}Input_…` | 输出 PNG 解码后 1 通道 8U，像素只有 {0, 200}（MaxValue=200），严格大于 128；Invert 互换 |
| 10 | `NativeNodeProjectRoundTripTests.OutOfRangeValue_LogsExactWarning_AndKeepsValue`；FEAT-002 `ParameterViewModelTests`（5.001 → 5、0.2 → 0.001、0.30000000000000004 → 0.3） | warning 文案逐字相等：`参数「VoxelDownsample.LeafSize」输入值「0」无法设置为 Double，已保留原值：超出范围 [0.001, 10000]`，值仍为 5 |
| 11 | `ProjectFile_RoundTripsNativeParameters`、`ProjectSerializer_FileRoundTrip_RestoresNativeParameters` | TypeId `sz3d.native.algorithms:VoxelDownsample`；Parameters 恰好为 LeafSize/Method/KeepColor；内存往返和临时 `.sz3d` 文件往返后参数一致，无 warning |
| 12 | FEAT-002 `NodeEditorParameterRegressionTests`（5/5 通过） | — |
| 13 | `NativeOperatorProviderTests.MixedDirectory_…` | 临时目录内：只注册真实 DLL 的 4 个算子；Bad 的 error 以“C++ 算子库加载失败 Sz3D.Native.Bad.dll：”开头且冒号后非空；NoExports 恰好 1 条 error；没有任何诊断提及 other.dll；诊断总数 3。`DuplicatePluginId_…`：第二份副本记 1 条 error，算子仍为 4 |
| 14 | `TestOperatorsTests.Throw_*`（4 个） | `[SZ3D_E_EXECUTION_FAILED] boom`、`[SZ3D_STATUS_1000] 自定义错误码 1000`、`[SZ3D_E_INTERNAL] 未知 C++ 异常`、`[SZ3D_E_OUT_OF_MEMORY] 内存不足`；失败后输出 Done 为 null；同一实例再次执行仍正常失败，Echo 照常工作（进程存活）。日志前缀来自 `NodeEditorViewModel.cs` L646 的 `$"{node.DisplayName} 执行失败: {ex.Message}"` |
| 15 | `TestOperatorsTests.WaitForCancel_ThrowsOperationCanceled_Within2sOfCancel` | 执行 300 ms 后取消，`ThrowsAnyAsync<OperationCanceledException>`，取消到返回 < 2 s（实测整条用例约 330 ms） |

其他：`Echo_RoundTripsAllPortTypes`（6 种端口，含颜色/法向点云、BGR 图像、中文字符串）、`Echo_ParamsDump_ReflectsAllSixKinds`（6 种 kind，第二次执行只推送改动项）、`TwoInstances_OnTwoThreads_…`（两个实例各 50 次并发执行，结果正确）、`Xyz_ReadsFileUnderChineseDirectory_…`（临时中文目录、表头、注释、空行、逗号/制表符分隔、Scale）、`Xyz_MissingFile_Fails`、`PassThrough_*`（含端点、Negative、NaN 剔除、Min > Max 报 `[SZ3D_E_INVALID_PARAM_VALUE] Min 不能大于 Max`）。

**NFR-1 性能记录**（`ThreeMillionPoints_LogsBridgeOverhead`，只写 `ITestOutputHelper`，不断言；Debug 构建，原生未优化，数值偏大）：

```
VoxelDownsample(LeafSize=50) 300 万点 → 8000 点，总耗时 1667.9 ms（含算法）
PassThroughFilter(全保留) 300 万点 → 3000000 点，总耗时 348.6 ms（桥接开销的上限：含逐点扫描与输出拷贝）
```

Debug 原生代码的逐点 `push_back` 占了大头，这组数据不能代表 50 ms 目标是否达成。需要时可用 Release 配置运行 `dotnet test -c Release` 复测（本次未做）。

### 验收 16：ABI 布局

`Sz3D.Plugins.Native.Tests.Interop.NativeLayoutTests`（FEAT-004）在本次全量测试中通过：`Unsafe.SizeOf<NativeValue>() == 88`、`NativePointCloud == 80`、`NativeImage == 24`，字段偏移一致。C 侧 `abi.h` 的 `SZ3D_STATIC_ASSERT(sizeof(sz3d_value) == 88)` 随每次 C++ 构建编译通过。

### 验收 17：没有原生库时 Skipped

临时把测试输出目录中的 `plugins` 与 `native-testops` 改名，运行 `dotnet test tests\Sz3D.Plugins.Native.Tests --no-build --filter "Category=Integration"`，结束后改回（已用 `Test-Path` 确认两个 DLL 都已恢复）：

```
exit 0
未构建 C++ 算子（CMake 缺失或已跳过）
测试总数: 21  跳过数: 21
```

### 验收 18：受保护文件

```
Get-FileHash src\Sz3D.Presentation.WPF\Views\AxisGizmo.cs, assets\text-pointcloud.ply -Algorithm SHA256
D6DFA061C0EE869D254D3B807FFD1C89F99798C2B73E66E25C3E6900FEC71094  AxisGizmo.cs          （= D13）
ADFB535D820978FE4A055A7CFAC4E528CF5F65A8EA819F125DF79179FB8850FC  text-pointcloud.ply   （= D13）

git diff -U0 --output=$env:TEMP\mw.diff src/Sz3D.Presentation.WPF/MainWindow.xaml
fc.exe /b $env:TEMP\mw.diff .agents\tasks\cpp-operator-sdk\mainwindow-baseline.diff
FC: no differences encountered（exit 0）
```

按 plan 决定 1，`MainWindow.xaml` 完全未修改（属性面板模板由 `ParameterPanelTemplateBinder` 在代码中替换），所以 diff 与实现前的基线逐字节相同。

### `git status --short`

只出现本任务的文件和预先存在的改动：

- 修改：`.gitignore`、`Sz3D.sln`、`docs/算子调用流程.md`、`INodePlugin.cs`、`App.xaml`、`MainWindow.xaml`（仅用户原有的 3 个块）、`MainWindow.xaml.cs`、`FileDialogService.cs`、`IFileDialogService.cs`、`NodeLibrary.cs`、`Sz3D.Presentation.WPF.csproj`、`MainViewModel.cs`、`NodeEditorViewModel.cs`、`ParameterViewModel.cs`、`Sz3D.Core.Infrastructure.Tests.csproj`。
- 未跟踪：`.agents/tasks/cpp-operator-sdk/`、`assets/`（用户既有）、`docs/C++算子开发指南.md`、Core 的 6 个 Contracts 文件和 `Parameters/`、`src/Sz3D.Native.Algorithms/`、`src/Sz3D.Native.Sdk/`、`src/Sz3D.Plugins.Native/`、`OperatorCatalogBuilder.cs`、`ParameterEditorKind.cs`、`src/Sz3D.Presentation.WPF/Views/`（含用户既有的 AxisGizmo.cs）、各测试新文件。
- `artifacts/` 被忽略：`git check-ignore -v artifacts/native/build` → `.gitignore:30:artifacts/`。

`ImageThreshold.cpp` 只有注入后又删除的一行，内容与注入前相同。

---

## 待用户手工确认

先关闭正在运行的应用，再执行 `dotnet build d:\kiro\Sz3D\Sz3D.sln`，然后启动 `d:\kiro\Sz3D\src\Sz3D.Presentation.WPF\bin\Debug\net10.0-windows\Sz3D.Presentation.WPF.exe`（不要用 `dotnet run`）。

1. **验收 5**：右侧算子列表有分类“C++ 算子”，其中 4 项：体素降采样 (C++)、直通滤波 (C++)、图像二值化 (C++)、读取 XYZ 点云 (C++)。日志面板有一条 info，以“C++ 算子库 sz3d.native.algorithms 1.0.0 已加载，算子数量=4”开头。
2. **验收 6**：把“体素降采样 (C++)”拖到画布并选中。属性面板依次显示分组标题“基本”、“体素尺寸 (mm)”（文本框 + 滑条）、“方法”（下拉框 Centroid / First）、分组标题“高级”、“保留颜色”（复选框，已勾选）。悬停“体素尺寸 (mm)”标签时，提示显示“体素立方体边长”和“范围 [0.001, 10000]，步长 0.5”。拖动滑条时，文本框里的值始终是 0.5 的整数倍（最低 0.001）。
3. **验收 7**：拖入“读取 XYZ 点云 (C++)”并选中。“文件路径”右侧有“…”按钮，点击后弹出打开文件对话框，过滤器为“点云文本 (*.xyz;*.txt;*.csv)”/“所有文件 (*.*)”。选中文件后，路径写回文本框。也可以用 Tab 聚焦按钮、按空格键触发。
4. **验收 8**：“加载点云 → 体素降采样 (C++)”连线，运行后 3D 视图显示点数更少的点云。
5. **验收 9**：“加载图片 → 图像二值化 (C++)”连线，运行后 2D 视图显示黑白二值图。
6. **验收 10**：在“体素尺寸 (mm)”里输入 `abc` 或 `0` 并离开文本框。值恢复为原值，日志面板有一条 warning：`参数「VoxelDownsample.LeafSize」输入值「0」无法设置为 Double，已保留原值：超出范围 [0.001, 10000]`。
7. **验收 11**：保存一个含体素降采样节点的工程（改过 LeafSize 和 Method），用文本编辑器确认 `.sz3d` 中 `TypeId` 为 `sz3d.native.algorithms:VoxelDownsample`。新建工程后再打开它，属性面板的值与保存前一致，运行结果也一致。
8. **验收 12（显示部分）**：高斯滤波的 `KernelSize`、加载图片的 `FilePath` 仍为文本框，TCP 相机的 `SimMode` 仍为复选框，顺序与改动前相同；“2D 相机连接”的 `Pattern` 显示为下拉框，有 4 个选项。
9. **验收 13（应用内）**：关闭应用，在 `...\bin\Debug\net10.0-windows\plugins\native\` 放一个文本文件并改名为 `Sz3D.Native.Bad.dll`，再启动应用。应用照常启动，日志面板有一条 error，以“C++ 算子库加载失败 Sz3D.Native.Bad.dll：”开头；其他 C++ 算子和 C# 算子仍可用。检查后**删除这个文件**。
10. **可访问性（NFR-5）**：用 Accessibility Insights 或 Inspect 查看各参数编辑控件（文本框、滑条、复选框、下拉框、浏览按钮）都有可读的 `AutomationProperties.Name`；浏览按钮可以用键盘聚焦和触发。这只是基础核验，完整的 WCAG 合规需要用辅助技术做人工评审。
