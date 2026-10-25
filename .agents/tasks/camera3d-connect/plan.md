# 实现计划：3D 相机连接算子（HelixToolkit.Wpf.SharpDX 实时点云）

> 权威设计：`d:\kiro\Sz3D\.agents\tasks\camera3d-connect\design.md`（Round 3 定案 + 第十五节残留项）。本计划把设计第十一节「预期改动文件清单」落成按依赖排序的可执行步骤。不重做设计——所有架构决策以 design.md 为准。
>
> 对称参照锚点（均已读源码核实，实现时逐字对照）：
> - 契约：`src/Sz3D.Core.Infrastructure/Contracts/ILiveFrameSink.cs`、`INodeExecutionContext.cs`
> - 节点：`src/Sz3D.Plugins.Cameras/Local2D/Camera2DConnectNode.cs`
> - 循环：`src/Sz3D.Plugins.Cameras/Local2D/LocalCameraCaptureLoop.cs`
> - 服务：`src/Sz3D.Presentation.WPF/Services/LiveCaptureService.cs`
> - 接线：`src/Sz3D.Presentation.WPF/ViewModels/NodeEditorViewModel.cs`（`_liveFrameSink`/`AttachLiveFrameSink`/`UiContext`/`ExtractOutputs`）、`MainViewModel.cs`（`_liveCapture` 接进 Run/Stop/New/Load/Release/状态栏）、`MainWindow.xaml.cs`（`UpdateCloudVisual`/`Closing`）
> - 单测：`tests/Sz3D.Plugins.Cameras.Tests/Local2D/Camera2DConnectNodeTests.cs`、`tests/Sz3D.Presentation.WPF.Tests/Services/LiveCaptureServiceTests.cs`
>
> 已核实现状（grep/读码确认）：
> - `NodeLibrary.ScanPlugins()` 反射发现带 `[NodeType]` 的 `NodeBase` 子类，`TypeId = "{程序集名}:{类型名}"` → 运行时为 `Sz3D.Plugins.Cameras:Camera3DConnectNode`，**无需改 NodeLibrary**。
> - `[NodeParameter]` 同名歧义真实存在：`Sz3D.Core.Infrastructure.Contracts.NodeParameterAttribute`（`INodePlugin.cs`）与 `Sz3D.Core.Operators.NodeParameterAttribute`（`Basic/LoadNode.cs`）。`NodeEditorViewModel.AddNodeInternal` 反射的是 `Contracts` 版 → **Camera3DConnectNode 不得 `using Sz3D.Core.Operators`**。
> - `PointCloud`（`src/Sz3D.Core.Infrastructure/Models/DataModels.cs`）：`float[] X/Y/Z`（`init`，`Count => X.Length`）、可选 `byte[]? R/G/B`。`Count` 仅由 `X.Length` 决定，R/G/B 等长**非**类型不变量 → builder 必须加防御。
> - 全仓 `PointCloudRenderer` 仅 `MainWindow.xaml.cs.UpdateCloudVisual` 一处引用（grep 确认）。
> - WPF 工程现有包：Dirkster.AvalonDock 5.0.1、Nodify 7.3.0；`net10.0-windows`、`UseWPF=true`、`WinExe`。
> - `MainWindow.xaml` 的 `panel.view3d` 为 `<Viewport3D x:Name="CloudViewport">` + `PerspectiveCamera(Position="0.5 0.5 2.2" LookDirection="0 0 -1" UpDirection="0 1 0" FieldOfView="60")` + `ModelVisual3D x:Name="CloudVisual"` + AmbientLight/DirectionalLight + 占位 TextBlock（单个 DataTrigger 绑 `Editor.HasCloudOutput`）。
>
> 每步结束后代码须可编译（除非该步明确属「依赖/验证硬门槛」阶段）。构建/测试命令：`dotnet build d:\kiro\Sz3D\Sz3D.sln`、`dotnet test`。WPF 不用 `dotnet run`，直接跑输出目录 exe：`d:\kiro\Sz3D\src\Sz3D.Presentation.WPF\bin\Debug\net10.0-windows\Sz3D.Presentation.WPF.exe`。
>
> 通用前置（每次构建 WPF 前执行）：`Get-Process -Name Sz3D.Presentation.WPF -ErrorAction SilentlyContinue | Stop-Process -Force`，再 `Start-Sleep -Milliseconds 800`，避免文件占用导致 build 失败。

---

## 阶段 A：契约层（无 WPF/SharpDX 依赖，可独立编译验证）

- [ ] 1. 新增 `ILivePointCloudSink` 契约接口，与 `ILiveFrameSink` 平行。
      内容：`public interface ILivePointCloudSink`，单方法 `void StartPointCloudStream(int pointCount, double animationAmplitude, int randomSeed);`，参数锁定为**三参**（design §3.1，不得缩减为仅 pointCount）。齐全 XML 注释（`<summary>`/`<param>`），逐字对照 `ILiveFrameSink.cs` 风格；契约层**不得**引用 WPF/SharpDX。
      Files: 新增 `d:\kiro\Sz3D\src\Sz3D.Core.Infrastructure\Contracts\ILivePointCloudSink.cs`
      Verify: `dotnet build d:\kiro\Sz3D\src\Sz3D.Core.Infrastructure\Sz3D.Core.Infrastructure.csproj -c Debug` → 0 error。

- [ ] 2. 在 `INodeExecutionContext` 新增可空属性 `ILivePointCloudSink? LivePointCloudSink { get; }`，与现有 `ILiveFrameSink? LiveFrameSink` 并列；其余成员不动。XML 注释说明「仅实时点云节点使用，可能为 null」。
      Files: `d:\kiro\Sz3D\src\Sz3D.Core.Infrastructure\Contracts\INodeExecutionContext.cs`
      Verify: `dotnet build d:\kiro\Sz3D\Sz3D.sln -c Debug` → 此时会在 `NodeEditorViewModel.UiContext`（唯一真实实现）处报「未实现接口成员」错误，属预期——由步骤 7 补齐后消解；本步仅确认 Infrastructure 工程自身编译通过（单独 build 该 csproj 0 error）。

## 阶段 B：插件层（零 WPF/SharpDX，可独立编译 + 单测）

- [ ] 3. 新增模拟点云生成循环 `SimulatedPointCloudLoop`（纯逻辑，类比 `LocalCameraCaptureLoop`，零 WPF/SharpDX）。
      内容（design §8.2 / §10）：`public static async Task RunAsync(int pointCount, double amplitude, int seed, Action onStarted, Action<PointCloud> onCloud, Action<string,string> log, int targetFps, CancellationToken cancellationToken)`。开头 `ArgumentNullException.ThrowIfNull(onStarted/onCloud/log)` + `onStarted()` + `log("info","3D 点云流已启动，开始生成")`；循环外用 `Random(seed)` 生成稳定**基准点集**并预分配 **3 缓冲环 A/B/C**（三组 `float[] x/y/z` + `byte[] r/g/b`，仅后台线程读写；design §8.2 允许退回双缓冲 A/B，正确性等价，默认写 3 环）；每帧**原地覆写**当前环组：正弦扰动 `offset = amplitude*sin(phase + k*coord)` + 绕 Y 轴缓慢旋转（`x'=x·cosθ-z·sinθ`，`z'=x·sinθ+z·cosθ`，θ/phase 每帧递增），按高度 Y/到中心距离渐变上色写 `R/G/B`（纯数组、无 LINQ 逐点分配）；每帧 `new PointCloud { X=x,Y=y,Z=z,R=r,G=g,B=b }`（复用缓冲引用）经 `onCloud` 推出；末尾 `await Task.Delay(Math.Max(1,1000/Math.Max(1,targetFps)), cancellationToken)`。`try/catch`：`OperationCanceledException` → `log("info","3D 点云流已停止")` 正常退出；其它 `Exception` → `log("error", $"点云生成异常：{ex.Message}")` 后结束（**不逐帧 try**，design §10 钉死；不空吞）。异步方法 `Async` 语义但沿用 2D 的 `RunAsync` 命名、`CancellationToken cancellationToken`、不 `async void`。三数组同 `pointCount` 分配以保证 `X/Y/Z` 等长（结构不变量由生成方拥有）。
      Files: 新增 `d:\kiro\Sz3D\src\Sz3D.Plugins.Cameras\Local3D\SimulatedPointCloudLoop.cs`
      Verify: `dotnet build d:\kiro\Sz3D\src\Sz3D.Plugins.Cameras\Sz3D.Plugins.Cameras.csproj -c Debug` → 0 error。

- [ ] 4. 新增节点 `Camera3DConnectNode`（类比 `Camera2DConnectNode`）。
      内容（design §8.1 / 第十五节 NIT 1）：`using Sz3D.Core.Infrastructure; using Sz3D.Core.Infrastructure.Contracts;`（**严禁 `using Sz3D.Core.Operators`**，否则 `[NodeParameter]` 解析到错误版本、属性面板静默识别不到参数）。`namespace Sz3D.Plugins.Cameras.Local3D;`，`[NodeType(Category="相机 SDK", Name="3D 相机连接", Description="连接模拟 3D 相机，500 万~600 万点点云实时循环刷新显示到 3D 视图（HelixToolkit.Wpf.SharpDX）")]`，`public sealed class Camera3DConnectNode : NodeBase`。三个 `[NodeParameter]`：`int PointCount=5_000_000`、`double AnimationAmplitude=0.15`、`int RandomSeed=1234`（齐全 XML 注释）。`InputPorts=> []`、`OutputPorts=> []`（**不加输出端口**，以免 `ExtractOutputs` 把它当 `CloudOutput` 抢显示）。`Validate()`：`PointCount>0 ? Success : Fail("点数非法（需 > 0）")`。`ExecuteAsync`：`ArgumentNullException.ThrowIfNull(context)` → `PointCount<=0` 则 `context.LogError(...)` + `return Task.CompletedTask`（不启动）→ `context.LivePointCloudSink is null` 则 `context.LogWarning("当前环境不支持实时点云（无 3D 视图接收器）")` + 返回 → 否则 `context.LivePointCloudSink.StartPointCloudStream(PointCount, AnimationAmplitude, RandomSeed); return Task.CompletedTask;`（启动即返回不阻塞整图）。
      Files: 新增 `d:\kiro\Sz3D\src\Sz3D.Plugins.Cameras\Local3D\Camera3DConnectNode.cs`
      Verify: `dotnet build d:\kiro\Sz3D\src\Sz3D.Plugins.Cameras\Sz3D.Plugins.Cameras.csproj -c Debug` → 0 error。

- [ ] 5. 为节点与循环补手写 fake 单测（类比 `Camera2DConnectNodeTests`）。
      内容（design §12）：
      - `Camera3DConnectNodeTests`：`FakeLivePointCloudSink`（记录 `StartPointCloudStream` 调用次数与三实参）+ `FakeContext : INodeExecutionContext`（含 `LivePointCloudSink`、记录 Errors/Warnings；其余成员照搬 2D 测试）。用例：`Validate` 边界（`PointCount` 0/负→Fail、正→Success，`[Theory]/[InlineData]`）；`PointCount>0 且 sink 非 null` → `StartPointCloudStream` 调 1 次且实参为 (PointCount, AnimationAmplitude, RandomSeed)、`task.IsCompleted` 为 true（启动即返回）；`PointCount<=0` → 走 `LogError`、不调 sink；`sink==null` → 走 `LogWarning`、不抛。
      - `SimulatedPointCloudLoopTests`：小 `pointCount`（如 1000）+ 可控 `targetFps`，同步收集；断言 `onStarted` 调一次、推出的 `PointCloud.Count == pointCount` 且 `X/Y/Z` 等长、连续两帧内容不同（验证动画在变化）、取消后循环退出（给 `CancellationTokenSource`，推若干帧后 Cancel，`await` 的 Task 正常结束）。
      Files: 新增 `d:\kiro\Sz3D\tests\Sz3D.Plugins.Cameras.Tests\Local3D\Camera3DConnectNodeTests.cs`、`d:\kiro\Sz3D\tests\Sz3D.Plugins.Cameras.Tests\Local3D\SimulatedPointCloudLoopTests.cs`
      Verify: `dotnet test d:\kiro\Sz3D\tests\Sz3D.Plugins.Cameras.Tests\Sz3D.Plugins.Cameras.Tests.csproj --filter "Category!=Integration"` → 新测试全过、原有测试不回归。

## 阶段 C：NuGet 依赖 + 最小验证硬门槛（大点云接入之前的前置关卡）

- [ ] 6. 给 WPF 工程加 HelixToolkit.Wpf.SharpDX 3.1.2 并**坐实最小验证硬门槛**（design §1 回退条款 + §9 步骤 1 + §4.2 刷新硬约束）。这是全任务最核心的可行性风险，**未过此关不得接大点云**。
      步骤：
      (a) `dotnet add d:\kiro\Sz3D\src\Sz3D.Presentation.WPF package HelixToolkit.Wpf.SharpDX --version 3.1.2`，随后 `dotnet list d:\kiro\Sz3D\src\Sz3D.Presentation.WPF package` 确认解析为 3.1.2（含传递 SharpDX 4.2.0 等）。精确版本，不用开区间/预览。
      (b) `dotnet build d:\kiro\Sz3D\src\Sz3D.Presentation.WPF\Sz3D.Presentation.WPF.csproj -c Debug` → restore+build 0 error；确认 `SharpDX.*.dll` / `HelixToolkit.*.dll` 复制到 `bin\Debug\net10.0-windows\`（含 `runtimes\*\native` 若有）。
      (c) 临时把 `panel.view3d` 换成最小 `<hx:Viewport3DX>`（加 `xmlns:hx="http://helix-toolkit.org/wpf/SharpDX"`）+ `DefaultEffectsManager`（构造时赋 `EffectsManager`）+ 一个 1000 点 `PointGeometryModel3D`，并写一个**每帧移动这 1000 点**的最小计时循环。前置结束已存在实例后启动 exe，等 3-5s：确认①窗口出现、SharpDX 原生加载正常、Viewport3DX 初始化**不抛 DX11 异常**；②看得到点、鼠标可旋转；③**第二帧内容变化后画面确实刷新**（点在动）。
      (d) 若主路径（原地覆写 `_positions[i]=new Vector3(...)` + `_cloudGeometry.UpdateVertices()`）下点**不动**或 `UpdateVertices()` 不存在 → 立即切 §4.2 回退分支（`Positions=null` 再赋回复用集合，随后若 `UpdateVertices()` 存在仍调用之）复测，二者必居其一生效，在此阶段坐实、不拖到大点云。
      (e) 若 3.1.2 在 `net10.0-windows`/目标机实跑不通（restore 失败/编译报错/SharpDX 加载失败）→ 按 §1 回退条款换同系列下一稳定正式版（3.1.1 → 3.0.x），重跑 (a)-(d)，在实现说明记录最终锁定版本与回退原因；仍不通则上报阻断。
      (f) **环境说明**：无 GPU/远程桌面可能需 WARP 软件光栅化；若此类环境导致 Viewport3DX 起不来，实现报告须写明「渲染未在真 GPU 验证、逻辑经代码审查、需用户在有 GPU 机器实测」，不得据此判失败而中止。
      Files: `d:\kiro\Sz3D\src\Sz3D.Presentation.WPF\Sz3D.Presentation.WPF.csproj`（加 `PackageReference`）；`d:\kiro\Sz3D\src\Sz3D.Presentation.WPF\MainWindow.xaml` + `MainWindow.xaml.cs`（临时最小探针，验证后由阶段 D 的正式实现替换）
      Verify: 见 (a)-(e) 的实跑结果；最小探针三点（构建+启动无 DX11 异常+第二帧刷新）全部坐实。**此为硬门槛，标注「实现期必须运行验证」。**

## 阶段 D：View 层迁移（Viewport3D → Viewport3DX，保老 CloudOutput 链路）

- [ ] 7. 接线 `NodeEditorViewModel`：平行于 2D 加实时点云通道（不碰老 `CloudOutput`/`ExtractOutputs`/图像链路）。
      内容（design §3.3 / §6）：新增 `private ILivePointCloudSink? _livePointCloudSink;` + `public void AttachLivePointCloudSink(ILivePointCloudSink sink) => _livePointCloudSink = sink;`（XML 注释）；`UiContext` 主构造加**第 5 入参** `ILivePointCloudSink? livePointCloudSink` 并实现 `public ILivePointCloudSink? LivePointCloudSink => livePointCloudSink;`（消解步骤 2 的「未实现成员」错误）；`ExecuteAsync` 循环内 `new UiContext(node, store, log, _liveFrameSink)` 改为 `new UiContext(node, store, log, _liveFrameSink, _livePointCloudSink)`；新增 `private bool _hasLiveCloud; public bool HasLiveCloud { get => _hasLiveCloud; private set => Set(ref _hasLiveCloud, value); }` + `public void SetLiveCloudStreaming(bool streaming) => HasLiveCloud = streaming;`。**不改** `CloudOutput`/`HasCloudOutput`/`ExtractOutputs`/`Clear()`（实时流不进 `CloudOutput`；`HasLiveCloud` 只由服务回送驱动，不在 `Clear()` 改，避免两处写同一状态）。
      Files: `d:\kiro\Sz3D\src\Sz3D.Presentation.WPF\ViewModels\NodeEditorViewModel.cs`
      Verify: `dotnet build d:\kiro\Sz3D\Sz3D.sln -c Debug` → 0 error（契约实现补齐，全解决方案恢复可编译）。

- [ ] 8. 新增 View 层 `PointCloudGeometryBuilder`（`PointCloud → PointGeometry3D`，引用 SharpDX/HelixToolkit，仅 View 层用）。
      内容（design §4 / 第十五节 NIT 2）：职责是把 `PointCloud` 的 SOA 数组**逐元素拷入** UI 侧复用缓冲 `Vector3Collection _positions`（位置）/`Color4Collection _colors`（逐点色），产出/更新 `PointGeometry3D`。要点：
      - 复用缓冲 + 容量预留（首帧/点数变化时 `new Vector3Collection(pointCount)`）；每帧原地覆写值类型元素 `_positions[i]=new Vector3(x,y,z)`、`_colors[i]=new Color4(r,g,b,1f)`，**不在循环内 new 集合**。
      - **归一化（固定缩放系数）**：实时流在首帧/基准点集算一次 min/max→固定 scale/offset，后续帧沿用（旋转+扰动在固定坐标框内，视觉稳定、省每帧 6 次扫描）；老链路（`CloudOutput` 单帧静态）各自算一次自身范围。归一化思路沿用 `PointCloudRenderer` 的 `[0.05,0.95]` 立方体等比缩放居中。
      - **逐点颜色防御（钉死）**：**仅当 `cloud.R`、`cloud.G`、`cloud.B` 均非 null 且长度均 ≥ `cloud.Count`** 时才填 `Color4Collection`；否则回退 `PointGeometryModel3D.Color` 单色 + 记一次 warning，**绝不逐点 `R[i]` 越界**（老链路 `CloudOutput` 来自任意算子，R/G/B 可能 null 或短于 Count）。
      - 可测性：把纯数值部分（归一化 min/max、byte→float 0~1 映射）抽成不依赖 SharpDX 集合的纯函数，便于单测（design §12）。
      Files: 新增 `d:\kiro\Sz3D\src\Sz3D.Presentation.WPF\Services\PointCloudGeometryBuilder.cs`
      Verify: `dotnet build d:\kiro\Sz3D\src\Sz3D.Presentation.WPF\Sz3D.Presentation.WPF.csproj -c Debug` → 0 error（依赖步骤 6 的包已就位）。

- [ ] 9. 迁移 `MainWindow.xaml` 的 `panel.view3d`：`<Viewport3D>` 整体替换为 `<hx:Viewport3DX x:Name="CloudViewport">`（把步骤 6 的临时探针转为正式结构）。
      内容（design §2.2/§2.3/§2.4 / 改动项 9）：根元素加 `xmlns:hx="http://helix-toolkit.org/wpf/SharpDX"`；`panel.view3d` 的 `<Grid Background="#111214">` 内用 `<hx:Viewport3DX x:Name="CloudViewport">` 承载 `x:Name="CloudModel"` 的 `<hx:PointGeometryModel3D>`（`Size="1,1"`、单色 `Color`），相机用 `<hx:PerspectiveCamera>` 复刻 `Position≈(0.5,0.5,2.2)/LookDirection=(0,0,-1)/UpDirection=(0,1,0)`，深色背景（`BackgroundColor` 同 `#111214`）；**移除**旧 `AmbientLight`/`DirectionalLight`/`ModelVisual3D`。占位 TextBlock「无点云输出」保留，`Style.Triggers` 下改为**两个并列独立 `DataTrigger`**：A 绑 `Editor.HasCloudOutput`、B 绑 `Editor.HasLiveCloud`，二者 `Value="True"` 时 `Setter Visibility=Collapsed`（「或」语义）。**严禁 `MultiDataTrigger`**（AND 语义会导致实时流运行时占位不隐藏）。2D 视图 `panel.view2d` 链路不动。
      Files: `d:\kiro\Sz3D\src\Sz3D.Presentation.WPF\MainWindow.xaml`
      Verify: 与步骤 10 一起构建验证（XAML 引用 code-behind 新字段，两步配套）。

- [ ] 10. 迁移 `MainWindow.xaml.cs`：持有 SharpDX 渲染对象、替换 `UpdateCloudVisual`、注入 renderer、`Closing` 追加 Dispose。
      内容（design §2.5/§2.6/§4.3 / §7 / 改动项 10）：
      - 字段：`private readonly DefaultEffectsManager _effectsManager`；长期持有的 `PointGeometry3D _cloudGeometry` + 其 `Vector3Collection`/`Color4Collection`（或经 `PointCloudGeometryBuilder` 实例持有）。构造函数 `InitializeComponent()` 之后、`Loaded`/`LoadLayout` 之前：`_effectsManager = new DefaultEffectsManager(); CloudViewport.EffectsManager = _effectsManager;`，把 `_cloudGeometry` 赋给 `CloudModel.Geometry`。
      - 把 `UpdateCloudVisual()`（旧 `CloudVisual.Content = PointCloudRenderer.BuildModel(...)`）替换为 `UpdateCloudGeometry(PointCloud?)`（老链路：空/0 点时清几何体，否则经 builder 写 `_cloudGeometry`）与 `UpdateLiveCloud(PointCloud)`（实时链路：UI 线程经 builder 覆写同一 `_cloudGeometry`）。两者都写同一 `_cloudGeometry`（后写覆盖）。`Editor.PropertyChanged` 里 `CloudOutput` 分支改调 `UpdateCloudGeometry(_viewModel.Editor.CloudOutput)`。
      - 构造末尾（各面板 inflate 之后、`Loaded`/任何 Run 之前）：`_viewModel.AttachLiveCloudRenderer(UpdateLiveCloud)`（注入 renderer，见步骤 11）。
      - `Closing` 既有钩子 `{ SaveLayout(); _viewModel.ReleaseLiveResources(); }` 之后**追加** `_effectsManager?.Dispose()`（顺序：保存布局 → 停所有实时流 → Dispose EffectsManager）。`_effectsManager` **仅**在 `Closing` Dispose，绝不随面板摘挂 Dispose。
      - **布局摘挂回退预备**（design §2.6）：预写 `CloudViewport.Loaded += (_,_) => { if (CloudViewport.EffectsManager is null) CloudViewport.EffectsManager = _effectsManager; };`（幂等重赋已存活实例，不新建不 Dispose）——主路径若自动恢复则此分支空转，若实测重挂后黑屏则依赖它。
      Files: `d:\kiro\Sz3D\src\Sz3D.Presentation.WPF\MainWindow.xaml.cs`
      Verify: `dotnet build d:\kiro\Sz3D\Sz3D.sln -c Debug` → 0 error（步骤 11 的 `AttachLiveCloudRenderer`/`_livePointCloud` 须同批就位；若按序先改本步会因 `AttachLiveCloudRenderer` 未定义报错，可与步骤 11 作为同一提交一起编译）。

- [ ] 11. 删除 `PointCloudRenderer.cs`（迁移后死代码，全仓仅 `UpdateCloudVisual` 旧实现引用，已 grep 确认该引用在步骤 10 已移除）。
      Files: 删除 `d:\kiro\Sz3D\src\Sz3D.Presentation.WPF\Services\PointCloudRenderer.cs`
      Verify: `dotnet build d:\kiro\Sz3D\src\Sz3D.Presentation.WPF\Sz3D.Presentation.WPF.csproj -c Debug` → 0 error（确认无残留引用）。

## 阶段 E：UI 侧会话服务 + Run/Stop/生命周期接线

- [ ] 12. 新增 `LivePointCloudService`（实现 `ILivePointCloudSink`，逐字复刻 `LiveCaptureService` 生命周期/封送/停止语义；**不引用 SharpDX**）。
      内容（design §5 / 第十五节 MEDIUM 方案 A）：
      - **构造签名（方案 A，钉死，不含 renderer 形参）**：`LivePointCloudService(Action<bool> onStreamingChanged, Action<string,string> appendLog, Action<Action>? marshal=null, Func<...>? loopFactory=null, Func<long>? nowMs=null)`。renderer 经 `public void SetRenderer(Action<PointCloud> renderer) => _onLiveCloud = renderer;` 后设。
      - 字段：`Action<PointCloud>? _onLiveCloud`（**可空**，后设；`PushCloud` 封送里一律 `_onLiveCloud?.Invoke(cloud)`，null 静默丢帧）；`_onStreamingChanged`/`_appendLog`/`_marshal`（默认 `Application.Current?.Dispatcher.InvokeAsync`，null 则直接执行）/`_loopFactory`（默认 `SimulatedPointCloudLoop.RunAsync`）/`_nowMs`（默认 `Environment.TickCount64`）；`object _gate`/`CancellationTokenSource? _cts`/`Task? _loop`/`long _lastUiUpdateTicks`/`bool _hasPushed`。常量 `TargetFps=15`、`MinUiUpdateIntervalMs=50`。
      - 方法（语义逐字对照 `LiveCaptureService`）：`bool IsStreaming`（锁内 `_loop is {IsCompleted:false}`，单一数据源）；`StartPointCloudStream(int,double,int)`（锁内：有活动流则 `_cts.Cancel()` + `oldLoop.ContinueWith(_ => StartInternal(...))` 异步衔接不 Wait，否则直接 `StartInternal`，衔接前 `LogMarshaled("info","已停止上一路点云流，重新开始")`）；`StartInternal`（`new CTS` → `_loop = _loopFactory(pointCount, amplitude, seed, onStarted: () => _marshal(() => _onStreamingChanged(true)), onCloud: PushCloud, log: LogMarshaled, targetFps: 15, cts.Token)` → `ContinueWith(OnLoopEnded, TaskScheduler.Default)`）；`OnLoopEnded`（锁内 `ReferenceEquals(t,_loop)` 才清 `_cts/_loop` → 封送 `_onStreamingChanged(false)`）；`PushCloud`（限频 `_nowMs()` 不足 `MinUiUpdateIntervalMs` 丢帧 → `_marshal(() => _onLiveCloud?.Invoke(cloud))`）；`StopAll`（锁内取出并清空 `_cts/_loop` → `_cts?.Cancel()` 不 Wait → 封送 `_onStreamingChanged(false)`，可重入）；`LogMarshaled`（`_marshal(() => _appendLog(level,msg))`）。齐全 XML 注释；异步不 `async void`。
      Files: 新增 `d:\kiro\Sz3D\src\Sz3D.Presentation.WPF\Services\LivePointCloudService.cs`
      Verify: `dotnet build d:\kiro\Sz3D\src\Sz3D.Presentation.WPF\Sz3D.Presentation.WPF.csproj -c Debug` → 0 error。

- [ ] 13. 接线 `MainViewModel`：把 `_livePointCloud` 接进构造/Run/Stop/New/Load/Release 与状态栏汇总（与 2D 协调）。
      内容（design §7）：
      - 字段 `private readonly LivePointCloudService _livePointCloud;`。构造（方案 A，不含 renderer 实参）：`_livePointCloud = new LivePointCloudService(onStreamingChanged: streaming => { Editor.SetLiveCloudStreaming(streaming); UpdateLiveStatus(); }, appendLog: (level,msg) => Logs.Add(new LogEntry(Now(),"3d_camera",level,msg)));` 然后 `Editor.AttachLivePointCloudSink(_livePointCloud);`。
      - 新增 `public void AttachLiveCloudRenderer(Action<PointCloud> renderer) => _livePointCloud.SetRenderer(renderer);`（供 `MainWindow` 构造末尾注入 `UpdateLiveCloud`）。
      - `StopCommand`：`{ _liveCapture.StopAll(); _livePointCloud.StopAll(); StatusText = "已停止"; }`。
      - `NewProject`/`LoadProject` 开头：现有 `_liveCapture.StopAll()` 后**追加** `_livePointCloud.StopAll()`。
      - `ReleaseLiveResources()`：`{ _liveCapture.StopAll(); _livePointCloud.StopAll(); }`。
      - 状态栏汇总：新增 `private void UpdateLiveStatus() => StatusText = (_liveCapture.IsCapturing || _livePointCloud.IsStreaming) ? "实时采集中" : "已停止";`（**仅 UI 线程调用**，design §7 线程约束）。`RunGraphAsync` 末尾的 `StatusText = _liveCapture.IsCapturing ? ...` 改为 `UpdateLiveStatus()`；`_liveCapture` 构造里的 `onCapturingChanged`（原 `capturing => StatusText = capturing ? ...`）改为 `_ => UpdateLiveStatus()`（避免 2D 停了但 3D 还在流时被误置「已停止」）。
      Files: `d:\kiro\Sz3D\src\Sz3D.Presentation.WPF\ViewModels\MainViewModel.cs`
      Verify: `dotnet build d:\kiro\Sz3D\Sz3D.sln -c Debug` → 0 error（至此步骤 10/11/13 全部就位，全解决方案可编译）。

## 阶段 F：服务层单测 + 集成验证 + 报告

- [ ] 14. 为 `LivePointCloudService` 补手写 fake 单测（类比 `LiveCaptureServiceTests`，同步封送 + 假 loopFactory）。
      内容（design §12）：`FakeLoop`（记录调用、暴露 `onStarted`/`onCloud` 句柄、`TaskCompletionSource` 模拟结束，类比 `FakeCapture`）+ `SyncMarshal = a => a()`。用例：`StartPointCloudStream` 开会话且 `IsStreaming` true、实参透传正确；重复 `StartPointCloudStream` 不叠加（始终最多一路活动任务，旧 Token 被取消、衔接后新会话就绪）；`StopAll` 复位 `IsStreaming`、回送 `onStreamingChanged(false)`、同步封送下不 Wait/死锁、可重入；循环自然结束 → `OnLoopEnded` 复位 + 回送 false；`PushCloud` 限频（注入固定 `_nowMs`，同时刻第二帧被丢弃、不触达 `_onLiveCloud`，用 `SetRenderer` 注入记录用的 `Action<PointCloud>`）。
      Files: 新增 `d:\kiro\Sz3D\tests\Sz3D.Presentation.WPF.Tests\Services\LivePointCloudServiceTests.cs`；（可选）`PointCloudGeometryBuilder` 纯数值部分测试放 `tests\Sz3D.Presentation.WPF.Tests\Services\PointCloudGeometryBuilderTests.cs`（仅测抽出的归一化/颜色映射纯函数，SharpDX 集合渲染标 `Category=Integration` 不在 CI 跑）。
      Verify: `dotnet test d:\kiro\Sz3D\Sz3D.sln --filter "Category!=Integration"` → 新测试全过，不破坏现有 40 个测试。

- [ ] 15. 集成验证（大点云实时流）+ 布局摘挂验证——**实现期必须运行验证**（design §9 步骤 2/3/4）。
      前置结束已存在实例后：
      (a) 构建全解决方案 `dotnet build d:\kiro\Sz3D\Sz3D.sln -c Debug` → 0 error。
      (b) 启动 exe（后台不阻塞）等 3-5s，确认进程存活、无启动异常、Viewport3DX 不抛 DX11 异常（无 GPU 环境按步骤 6(f) 处理）。
      (c) **老链路验证**：跑一个产出 `PointCloud` 的普通算子（如「加载点云」），确认在新 Viewport3DX 正常显示、占位 TextBlock 正确隐藏/显示。
      (d) **大点云实时流**：拖「3D 相机连接」到画布→点运行，`PointCount=5_000_000` 确认实时刷新、可见起伏/旋转、点停止即停、GC 平稳（任务管理器内存不持续暴涨）；再调 `6_000_000` 复测。给出 500~600 万点**帧率/内存定性说明**。
      (e) **布局摘挂验证**：运行时「隐藏 3D 面板再显示」、以及手动损坏/删除 `config/layout.xml` 触发 `ResetToDefaultLayout` 回退——两种路径确认 Viewport3DX 重挂后仍渲染、不抛异常、`_effectsManager` 未被提前 Dispose；若重挂后黑屏则启用步骤 10 的 `Loaded` 重赋 `EffectsManager` 回退分支复测。
      (f) 新建/加载项目时确认旧点云流被 `StopAll()`、占位恢复；2D 与 3D 同时运行时状态栏「实时采集中」、停其一不影响另一。
      Files: 无（纯运行验证）
      Verify: 上述各项逐条实跑；无法在真 GPU 验证的项按 §9/§10 环境条款在报告写明「需用户在有 GPU 机器实测」。**标注「实现期必须运行验证」。**

- [ ] 16. 收尾：清理临时验证文件/残留进程，逐条覆盖报告。
      内容：移除步骤 6 若残留的临时探针代码（应已被阶段 D 正式实现替换，确认无遗留）；结束 exe 进程；报告逐条覆盖验证清单 (1)~(8)：进程结束→最小硬门槛→WPF build 0 error + 原生 DLL 落地→exe 启动无异常→现有 40 测试不破 + 新单测→500~600 万点帧率/内存定性→逐条覆盖→清理。记录 HelixToolkit 最终锁定版本（及是否触发回退）。
      Files: 无（或清理临时文件）
      Verify: `dotnet build d:\kiro\Sz3D\Sz3D.sln -c Debug` + `dotnet test d:\kiro\Sz3D\Sz3D.sln --filter "Category!=Integration"` 最终全绿；工作区无临时验证残留、无遗留 Sz3D.Presentation.WPF 进程。

---

## 关于计划结构的说明

- **不拆分为多 FEAT**：本任务是单一高度线性依赖的功能——契约→（插件节点/循环）→NuGet+最小验证硬门槛→View 迁移→服务→Run/Stop 接线，每环都依赖前环产物，无可独立交付的子功能（节点离不开服务、服务离不开迁移、迁移离不开依赖）。复杂度落在步骤而非 feature 数量。故保留既有「实现-评审」循环按本 plan.md 逐步实现。
- **硬门槛位置**：步骤 6（NuGet + 最小验证）严格排在「依赖加入之后、大点云接入（步骤 15）之前」，含「第二帧刷新」硬约束与版本回退条款。
- **不可运行验证的项**（真 GPU 渲染/帧率）已标注「实现期必须运行验证」，无 GPU 环境按设计环境条款在报告写明需用户实测。
- **边界**：不碰 2D 链路/图像算子/算子过滤/其它面板既有行为；不做占位、不降采样（全量 500~600 万点）；SharpDX 仅出现在 View 层（`MainWindow.xaml.cs` + `PointCloudGeometryBuilder`），ViewModel/服务层不引用 SharpDX。
