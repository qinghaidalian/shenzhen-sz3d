# 代码评审：3D 相机连接算子（HelixToolkit.Wpf.SharpDX 实时点云）

本次评审覆盖提交 `47de125`（基线 `977146a`）对「3D 相机连接」算子的全部改动：新增契约 `ILivePointCloudSink`、插件层节点 `Camera3DConnectNode` + 纯逻辑循环 `SimulatedPointCloudLoop`、UI 会话服务 `LivePointCloudService`、View 层 `PointCloudGeometryBuilder`，以及把 3D 视图从 WPF 软件渲染 `Viewport3D` 迁移到 HelixToolkit.Wpf.SharpDX 的 `Viewport3DX` + 常驻 `PointGeometryModel3D`。评审对照已定稿设计（design.md 第十一节改动清单、第十五节/Round 3 三条定案）与 plan.md 的 16 步逐条核验，并查阅 coder 的 verification.md 作为构建/测试证据。实现与定稿设计逐项吻合，未发现对 2D 链路或其它既有行为的破坏。

Watch for：无阻断项。真实 GPU/DX11 渲染（Viewport3DX 第二帧刷新、500~600 万点帧率/内存、布局摘挂重挂、老 CloudOutput 实际显示）属 headless 无法自动验证的环境限制 — coder 已在 verification.md 逐条列明「需用户在有 GPU 机器实测」，符合 design §9/§10 环境条款，不据此判负（confidence: confirmed）。

**Verdict**: APPROVED

## High-level view

契约层落实了方案锁定：`ILivePointCloudSink.StartPointCloudStream(int, double, int)` 三参签名、`INodeExecutionContext` 暴露可空 `LivePointCloudSink`，契约层不引用任何 WPF/SharpDX 类型。两处 `INodeExecutionContext` 实现（`ExecutionEngine.NodeExecutionContext`、`NodeEditorViewModel.UiContext`）都补齐了新成员。

插件层 `Camera3DConnectNode` 只 `using Sz3D.Core.Infrastructure` 与 `...Contracts`，规避了 `NodeParameterAttribute` 同名歧义（NIT 1）；无输入/输出端口，校验置于 `ExecuteAsync` 开头，sink 为 null 时优雅告警返回，启动即返回不阻塞整图。`SimulatedPointCloudLoop` 零 WPF/SharpDX，3 缓冲环轮转复用、正弦扰动 + 绕 Y 轴旋转 + 渐变上色，整循环单一 try/catch（取消记 info、异常记 error，不逐帧 try、不空吞、不逃逸）。

`LivePointCloudService` 采用方案 A 构造（无 renderer 形参，经 `SetRenderer` 后设），逐字对齐 `LiveCaptureService` 的生命周期/封送/停止语义：`StopAll` 非阻塞可重入、重复 Start 先取消旧流再异步衔接、`OnLoopEnded` 以 `ReferenceEquals` 单点复位、`PushCloud` 限频、`IsStreaming` 为单一数据源，且不引用 SharpDX。

View 层迁移到 `Viewport3DX` + 常驻 `PointGeometryModel3D`；`DefaultEffectsManager` 在构造期创建、仅 `Closing` Dispose，并预置 `Loaded` 幂等重赋回退分支。老 `CloudOutput` 链路改走 `UpdateCloudGeometry`，与实时流 `UpdateLiveCloud` 写同一 `_cloudGeometry`。占位 TextBlock 用两个并列 `DataTrigger`（`HasCloudOutput` 或 `HasLiveCloud`），未用 `MultiDataTrigger`。`PointCloudGeometryBuilder` 有 R/G/B 非空 + 长度≥Count 守卫与单色回退 + 一次性 warning，复用缓冲、固定缩放系数归一化。`PointCloudRenderer.cs` 已删除。MVVM 边界保持：ViewModel/服务层不触 SharpDX，SharpDX 仅在 `MainWindow.xaml.cs` + builder。

验证证据充分：verification.md 记录 NuGet 3.1.2 锁定（未回退）、全解决方案 0 error 0 warning、63 个单测全绿（原 40 未回归 + 新增 23）、exe 启动存活无新 crash 日志。真 GPU 渲染交互项已明确标注需用户实测。

<details>
<summary>Issues (0)</summary>

本次评审未发现阻断性或需修改的 finding。以下为非阻断观察（informational，不要求改动）：

- **`AppendRenderLog` / `AppendRenderLog` 超出改动清单但无害** — `MainViewModel` 新增了设计第十一节未逐字列出的 `AppendRenderLog(level,msg)` 公共方法，用于把 builder 的颜色回退 warning 接入日志视图（`MainWindow` 构造时注入）。它是对 §4 builder 可测日志委托的合理落地，来源标签 `3d_camera` 与服务一致，不改变任何既有行为。无需处理。

</details>

<details>
<summary>Details</summary>

### 契约层三参锁定与零渲染依赖

`ILivePointCloudSink` 单方法 `StartPointCloudStream(int pointCount, double animationAmplitude, int randomSeed)`，与 design §3.1 的三参锁定逐字一致，XML 注释齐全（`<summary>`/三个 `<param>`），文件仅 `namespace Sz3D.Core.Infrastructure.Contracts;`，无任何 WPF/SharpDX 引用。`INodeExecutionContext` 新增 `ILivePointCloudSink? LivePointCloudSink { get; }`，与 `LiveFrameSink` 并列、注释说明可空。两处真实实现均补齐：`ExecutionEngine.NodeExecutionContext` 返回 `null`（该引擎不支持实时推送），`NodeEditorViewModel.UiContext` 经第 5 入参返回注入实例。契约与引擎的改动面最小，未触及其它成员（confidence: confirmed）。

### 节点：命名空间歧义规避与非阻塞启动

`Camera3DConnectNode` 只 `using Sz3D.Core.Infrastructure;` 与 `using Sz3D.Core.Infrastructure.Contracts;`，未 `using Sz3D.Core.Operators` — 这正是 Round 3 NIT 1 钉死的实现约束，确保三个 `[NodeParameter]`（`PointCount=5_000_000` / `AnimationAmplitude=0.15` / `RandomSeed=1234`）被属性面板反射入口（只识别 Contracts 版）正确识别。`InputPorts`/`OutputPorts` 均为 `[]`，避免 `ExtractOutputs` 把它当 `CloudOutput` 抢显示。`ExecuteAsync` 顺序严格对齐 design §8.1：`ArgumentNullException.ThrowIfNull(context)` → `PointCount<=0` 则 `LogError` 不启动 → sink null 则 `LogWarning` 优雅返回 → 否则调 `StartPointCloudStream(...)` 后 `return Task.CompletedTask`（启动即返回，单测 `task.IsCompleted` 断言其不阻塞）。校验放 `ExecuteAsync` 开头而非依赖引擎调 `Validate()`，与 2D 现状一致（confidence: confirmed）。

### 生成循环：隔离不变量与异常语义

`SimulatedPointCloudLoop.RunAsync` 零 WPF/SharpDX（仅引用 `...Models`）。循环外用 `Random(seed)` 生成稳定基准点集，预分配 3 缓冲环（`RingSize=3`，A/B/C 各一套 `float[] x/y/z` + `byte[] r/g/b`，仅后台线程读写），每帧原地覆写当前环组：正弦扰动 `amp*sin(phase + 3*(bx+by+bz))` + 绕 Y 轴旋转（`x'=px·cosθ-pz·sinθ`、`z'=px·sinθ+pz·cosθ`），按高度 Y 渐变写 R/G/B，纯数组无 LINQ 逐点分配。每帧 `new PointCloud { X=x,... }` 复用环组引用经 `onCloud` 推出，推完 `ring=(ring+1)%3`。design §8.2 允许退回双缓冲，此处保留 3 环为保守余量，正确性等价。

异常处理钉死为**整循环单一 try/catch**（design §10）：`OperationCanceledException`（由 `Task.Delay(ct)` 触发）记 `info`「3D 点云流已停止」正常退出；其它 `Exception` 记 `error`「点云生成异常：{msg}」后结束 — 无逐帧 try、不空吞、不逃逸。开头 `ArgumentNullException.ThrowIfNull` 三个委托，`RunAsync` 命名 + `CancellationToken cancellationToken`、非 async void（confidence: confirmed）。

撕裂隔离不变量成立：后台覆写 A/B/C 与 UI 侧 `PointCloudGeometryBuilder` 的 `_positions`/`_colors` 是不同内存；builder 在 UI 线程把 `cloud.X[i]` 逐元素拷入自己的复用缓冲后才赋回 `geometry.Positions`，推出的那组在 UI 消费完成前不被复用（confidence: confirmed）。

### 会话服务：方案 A 构造 + 逐字对齐 2D 生命周期

`LivePointCloudService` 实现 `ILivePointCloudSink`，构造签名为方案 A（design 第十五节 MEDIUM）：主构造 `(Action<bool> onStreamingChanged, Action<string,string> appendLog)` 转发到可注入 `(…, Action<Action>? marshal, Func<…>? loopFactory, Func<long>? nowMs)` 的重载，**不含 renderer 形参**；renderer 经 `SetRenderer(Action<PointCloud>) => _onLiveCloud = renderer` 后设。服务不引用 SharpDX（只转发 `PointCloud`）。

生命周期/封送/停止语义逐字对齐 `LiveCaptureService`：`IsStreaming` 锁内 `_loop is { IsCompleted:false }` 为单一数据源；`StartPointCloudStream` 锁内若有活动流则先 `LogMarshaled` + `_cts.Cancel()` 再 `oldLoop.ContinueWith(_ => StartInternal(...), TaskScheduler.Default)` 异步衔接不 Wait，否则直接 `StartInternal`；`StartInternal` 以 `onStarted=()=>_marshal(()=>_onStreamingChanged(true))`、`onCloud=PushCloud`、`log=LogMarshaled`、`TargetFps=15` 构造循环并挂 `OnLoopEnded`；`OnLoopEnded` 以 `ReferenceEquals(completed,_loop)` 守卫、单点清 `_cts`/`_loop` 再回送 false；`PushCloud` 以 `_nowMs()` + `MinUiUpdateIntervalMs=50` 限频，封送 `_onLiveCloud?.Invoke(cloud)`（未注入静默丢帧）；`StopAll` 锁内取出清空 `_cts`/`_loop`（`IsStreaming` 当即 false）→ `cts?.Cancel()` 不 Wait → 回送 false，可重入。默认封送走 `Application.Current?.Dispatcher.InvokeAsync`，null 时直接执行。XML 注释齐全、无 async void（confidence: confirmed）。

### View 层迁移：Viewport3DX 常驻几何体与 EffectsManager 生命周期

`MainWindow.xaml` 的 `panel.view3d` 由 `<Viewport3D>` 整体替换为 `<hx:Viewport3DX x:Name="CloudViewport">`（`BackgroundColor="#111214"`、关坐标系/视图立方），内含 `x:Name="CloudModel"` 的 `<hx:PointGeometryModel3D Size="2,2" Color="Cyan">` 与 `hx:PerspectiveCamera`（`Position=0.5 0.5 2.2`/`LookDirection=0 0 -1`/`UpDirection=0 1 0`/`FieldOfView=60`）；旧 `AmbientLight`/`DirectionalLight`/`ModelVisual3D` 已移除，根元素加 `xmlns:hx`。

`MainWindow.xaml.cs` 构造在 `InitializeComponent()` 后、`Loaded`/`LoadLayout` 前 `new DefaultEffectsManager()` 赋给 `CloudViewport.EffectsManager`、挂 `_cloudGeometry` 到 `CloudModel.Geometry`；`_effectsManager` 长期持有，**仅 `Closing` Dispose**（顺序：`SaveLayout()` → `ReleaseLiveResources()` → `_effectsManager?.Dispose()`），绝不随面板摘挂 Dispose。预置 `CloudViewport.Loaded += …` 幂等重赋回退分支（仅在 `EffectsManager is null` 时重赋已存活实例，不新建不 Dispose）。`Editor.PropertyChanged` 的 `CloudOutput` 分支由旧 `UpdateCloudVisual()` 改为 `UpdateCloudGeometry(CloudOutput)`；构造末尾 `AttachLiveCloudRenderer(UpdateLiveCloud)` 注入实时 renderer（早于任何 Run）。`UpdateCloudGeometry`（老链路，`useFixedScale:false`）与 `UpdateLiveCloud`（实时，`useFixedScale:true`）都经同一 builder 写同一 `_cloudGeometry`，后写覆盖（confidence: confirmed）。

占位 TextBlock 保留，`Style.Triggers` 下两个**并列独立** `DataTrigger`（A 绑 `Editor.HasCloudOutput`、B 绑 `Editor.HasLiveCloud`，`Value="True"` 同置 `Visibility=Collapsed`），即「或」语义；未用 `MultiDataTrigger`（design Round 3 NIT 4）。`PointCloudRenderer.cs` 已整文件删除，全仓无残留引用（confidence: confirmed）。

### 逐点颜色守卫与归一化

`PointCloudGeometryBuilder.Update` 的逐点颜色守卫：`cloud.R is {} r && cloud.G is {} g && cloud.B is {} b && r.Length >= count && g.Length >= count && b.Length >= count` 才填 `Color4Collection`，否则 `geometry.Colors = null` 单色回退并以 `_loggedColorFallback` 保证只记一次 warning，绝不逐点越界（design Round 3 NIT 2）。位置缓冲 `_positions`/`_colors` 容量不足时重建、否则原地覆写，末尾 `UpdateVertices()` + 重新指派 `Positions` 引用双保险触发刷新（design §4.2 主路径 + 回退合并落地）。实时流 `useFixedScale:true` 首帧算一次 min/max 固定系数后沿用，老链路 `useFixedScale:false` 各帧自算；归一化到 `[0.05,0.95]` 立方体沿用旧 `PointCloudRenderer` 思路。纯数值部分（`ComputeNormalization`/`ByteToFloat`）抽为静态可测函数（confidence: confirmed）。

### MVVM 接线与状态栏汇总

`MainViewModel` 方案 A 构造 `_livePointCloud`（`onStreamingChanged` 调 `Editor.SetLiveCloudStreaming` + `UpdateLiveStatus`、`appendLog` 标签 `3d_camera`）+ `Editor.AttachLivePointCloudSink`；新增 `AttachLiveCloudRenderer` 转交 `SetRenderer`。`StopCommand`/`NewProject`/`LoadProject`/`ReleaseLiveResources` 均追加 `_livePointCloud.StopAll()`。`UpdateLiveStatus()` 汇总 `_liveCapture.IsCapturing || _livePointCloud.IsStreaming`，`RunGraphAsync` 末尾与 2D 的 `onCapturingChanged`（改为 `_ => UpdateLiveStatus()`）都走它 — 避免 2D 停了但 3D 还在流时被误置「已停止」。`NodeEditorViewModel` 新增 `HasLiveCloud`（`private set`，`OnPropertyChanged` 经 `Set`）+ `SetLiveCloudStreaming`，`UiContext` 加第 5 入参透传，`CloudOutput`/`HasCloudOutput`/`ExtractOutputs`/`Clear()` 未改（实时流不进 `CloudOutput`）。ViewModel 与服务层均不引用 `System.Windows.Controls`/SharpDX（confidence: confirmed）。

### 未破坏既有行为

2D 链路（`Camera2DConnectNode`/`LocalCameraCaptureLoop`/`LiveCaptureService`/`ILiveFrameSink`）唯一改动是 `MainViewModel` 的 2D 状态回送改走 `UpdateLiveStatus()`（状态栏汇总需要），不改变 2D 采集/显示本身。`Camera2DConnectNodeTests` 的 FakeContext 仅加一行 `LivePointCloudSink => null` 以满足接口，无行为变化。图像算子、算子过滤、持久化 DTO、`panel.view2d` 链路均未触及。未降采样、未占位 — 全量 500~600 万点真实生成（confidence: confirmed）。

### 验证证据

verification.md 记录了经运行验证的项：NuGet 3.1.2 锁定（含传递 SharpDX 4.2.0，未触发回退）、命名空间经编译器坐实、WPF 工程 + 全解决方案 `dotnet build -c Debug` 0 error 0 warning、托管 SharpDX/HelixToolkit DLL 落地输出目录、exe 启动存活 5s `Responding=True` 无新 crash 日志、63 个单测通过（原 40 未回归 + 新增 23：Camera3DConnectNode 6、SimulatedPointCloudLoop 3、LivePointCloudService 8、PointCloudGeometryBuilder 6）。按评审约束未重跑 coder 已执行的构建/测试套件。证据具体且与 diff 一致，无「证据缺失」情形。真 GPU 渲染交互项（第二帧刷新肉眼确认、老 CloudOutput 实际显示、布局摘挂重挂、500~600 万点帧率/内存、2D+3D 并行状态栏）headless 无法自动确认，coder 已逐条列明需用户在有 GPU 机器实测 — 符合 plan 步骤 6(f)/15 与 design §9/§10 环境条款，不据此判负（confidence: confirmed）。

</details>
