# 实现计划：2D 相机连接算子（本地摄像头实时视频 → 2D 视图）

依据已批准设计 `d:\kiro\Sz3D\.agents\tasks\camera2d-connect\design.md`（方案 A + 方案 Y），按依赖顺序排列。每步做完后整个解决方案应处于可编译状态。

## 探查得到的关键事实（实现者须知）

- 解决方案：`d:\kiro\Sz3D\Sz3D.sln`，7 个源工程 + 2 个测试工程（`tests\Sz3D.Core.Infrastructure.Tests`、`tests\Sz3D.Core.Operators.Tests`），均 `net10.0-windows`。
- **当前无 `Sz3D.Plugins.Cameras.Tests` 工程**；现有测试工程只引用 `xunit` 2.9.2 + `xunit.runner.visualstudio` 2.8.2 + `Microsoft.NET.Test.Sdk` 17.12.0 + `coverlet.collector` 6.0.2，**未装 Moq / FsCheck**。本任务按设计第九节只做纯逻辑单测，用 xUnit 手写假实现（fake）即可，不强制引入 Moq。
- 节点靠 `[NodeType]` 特性被 `NodeLibrary.ScanPlugins()`（`src\Sz3D.Presentation.WPF\Services\NodeLibrary.cs`）反射发现，TypeId = `"{程序集名}:{类型名}"` → 本节点运行时 TypeId 为 **`Sz3D.Plugins.Cameras:Camera2DConnectNode`**。`CameraPlugin.NodeTypes` 对左侧列表无实际作用，**不改 `CameraPlugin.cs`**。
- `NodeEditorViewModel.ExecuteAsync` 的拓扑循环**从不调用 `node.Instance.Validate()`**，且传 `CancellationToken.None`；`UiContext` 现有构造为 `new UiContext(node, store, log)`，内含 `log` 闭包直接 `Logs.Add`（无 Dispatcher 封送）。
- `ImageHelper.BytesToBitmap(byte[])`（`src\Sz3D.Presentation.WPF\Services\ImageHelper.cs`）返回 `BitmapImage?`，内部已 `Freeze()`，异常/空返回 `null`。
- `NodeEditorViewModel.ImageOutput` 为 `BitmapImage?`、setter 为 `private`；`HasImageOutput => ImageOutput is not null`；2D 视图 XAML（`MainWindow.xaml`，ContentId `panel.view2d`）绑定 `<Image Source="{Binding Editor.ImageOutput}"/>` 与 `Editor.HasImageOutput`。
- `MainWindow`（`src\Sz3D.Presentation.WPF\MainWindow.xaml.cs`）自身 `new MainViewModel()` 存于字段 `_viewModel`，已有 `Closing += (_, _) => SaveLayout();`。`App.xaml.cs` 无 `MainViewModel` 引用、无 DI 容器 —— **不改 `App.xaml.cs`**。
- `MainViewModel`（`src\Sz3D.Presentation.WPF\ViewModels\MainViewModel.cs`）：`StopCommand` 现仅 `StatusText="已停止"`；`RunCommand`/`RunOnceCommand` 都指向 `RunGraphAsync`，其末尾无条件 `StatusText="已停止"`；`NewProject()`/`LoadProject()` 已存在；日志写法 `Logs.Add(new LogEntry(Now(), channel, level, msg))`，`Now()` 为私有静态。
- OpenCvSharp4 与 OpenCvSharp4.runtime.win 在 NuGet 上共有的稳定正式版（非预览）包括 `4.10.0.20241108`（也有 4.11.0.20250507、4.13.0.20260627）。**本计划锁定两包同为 `4.10.0.20241108`**；若实现时该版本不可用，改选两包共有的同一精确稳定版并在步骤 1 的提交说明/`findings` 中记录实际版本。
- **构建前先关掉正在运行的 RVS 应用**：基线 `dotnet build` 曾因运行中的 `Sz3D.Backend.AiService` / `RVS.App` 进程锁定输出 DLL 而报 MSB3027/MSB3021。这是进程占用，不是代码问题；验证编译前确保无 RVS 相关 `dotnet`/exe 进程在跑。

---

# Implementation Plan

- [ ] 1. 给 `Sz3D.Plugins.Cameras` 加 OpenCvSharp4 依赖（两包同一精确稳定版）。
      用 `dotnet add package` 加 `OpenCvSharp4` 与 `OpenCvSharp4.runtime.win`，两包指定**同一精确版本** `4.10.0.20241108`（`--version 4.10.0.20241108`，非预览）；完成后 `dotnet list package` 确认两条均为固定版本、无 `(*)` 浮动标记。原生运行时资产随该工程输出。
      Files: `src\Sz3D.Plugins.Cameras\Sz3D.Plugins.Cameras.csproj`
      Verify: `dotnet add src\Sz3D.Plugins.Cameras package OpenCvSharp4 --version 4.10.0.20241108` 与 `dotnet add src\Sz3D.Plugins.Cameras package OpenCvSharp4.runtime.win --version 4.10.0.20241108` 均成功；`dotnet list src\Sz3D.Plugins.Cameras package` 列出两包且版本恰为 `4.10.0.20241108`；`dotnet build src\Sz3D.Plugins.Cameras -c Debug` 成功。

- [ ] 2. 在契约层新增 `ILiveFrameSink` 接口，并给 `INodeExecutionContext` 增加可空 `LiveFrameSink` 成员。
      新建 `ILiveFrameSink`：仅含 `void StartCapture(int cameraIndex)`，带完整 XML 文档注释（`<summary>`/`<param>`，说明「实现方负责打开设备、后台循环抓帧、重复调用先停旧会话再开新会话、调用后尽快返回不阻塞、日志由实现方自行产出」）。在 `INodeExecutionContext` 末尾新增 `ILiveFrameSink? LiveFrameSink { get; }`（可空、带 XML 注释，不提供默认实现）。**不**新增 `CaptureLogger` 成员，**不**把任何 logger 接口放进契约层。
      Files: 新建 `src\Sz3D.Core.Infrastructure\Contracts\ILiveFrameSink.cs`；修改 `src\Sz3D.Core.Infrastructure\Contracts\INodeExecutionContext.cs`
      Verify: `dotnet build src\Sz3D.Core.Infrastructure -c Debug` 成功（此时下游未实现 `LiveFrameSink` 的类型会编译报错，故本步会导致 WPF 工程暂不可编译 —— 下一步修复；本步只验证契约工程自身编译通过）。

- [ ] 3. 在 `NodeEditorViewModel` 实现帧接收入口，并把 `LiveFrameSink` 透传进 `UiContext`，恢复 WPF 工程可编译。
      新增字段 `private ILiveFrameSink? _liveFrameSink;` 与公开方法 `public void AttachLiveFrameSink(ILiveFrameSink sink) => _liveFrameSink = sink;`（带 XML 注释）。新增 `public void PushLiveFrame(BitmapImage frame)`（带 XML 注释）：`ImageOutput = frame; OnPropertyChanged(nameof(HasImageOutput));`（复用现有 private setter）。给嵌套类 `UiContext` 主构造加第 4 入参 `ILiveFrameSink? liveFrameSink` 并实现 `public ILiveFrameSink? LiveFrameSink => liveFrameSink;`（其余成员不动）；`ExecuteAsync` 循环内构造改为 `new UiContext(node, store, log, _liveFrameSink)`。
      Files: `src\Sz3D.Presentation.WPF\ViewModels\NodeEditorViewModel.cs`
      Verify: `dotnet build src\Sz3D.Presentation.WPF -c Debug` 成功（确认契约新成员已被真实实现消化、无 CS 编译错误）。

- [ ] 4. 新增插件层采集循环 `LocalCameraCaptureLoop`（纯 OpenCvSharp，零 WPF 依赖）。
      新建静态类，定稿签名：`static async Task RunAsync(int index, Action onOpened, Action<byte[]> onFrame, Action<string,string> log, int targetFps, CancellationToken cancellationToken)`（公共 API 带 XML 注释）。逻辑：`try { using var cap = new VideoCapture(index); if (!cap.IsOpened()) { log("error", $"打不开摄像头(index={index})：设备不存在或被占用"); return; } onOpened(); log("info","摄像头已打开，开始采集"); 连续读帧失败计数=0; using var mat = new Mat(); int intervalMs = Math.Max(1, 1000/targetFps); while (!cancellationToken.IsCancellationRequested) { try { if (!cap.Read(mat) || mat.Empty()) { 失败计数++; 首次 log("warning",...); if (失败计数>=30) { log("error","连续读帧失败，结束采集"); return; } continue; } 失败计数=0; if (!Cv2.ImEncode(".jpg", mat, out var buf)) { log("warning","帧编码失败，已跳过"); } else { onFrame(buf); } } catch (OperationCanceledException) { throw; } catch (Exception ex) { log("warning", $"读帧/编码异常，已跳过：{ex.Message}"); } await Task.Delay(intervalMs, cancellationToken); } } catch (OperationCanceledException) { log("info","采集已停止，摄像头已释放"); } catch (Exception ex) { log("error", $"采集循环异常：{ex.Message}"); }`。**不自行停止会话、不碰任何服务状态**；致命时 `return`/结束，设备释放由 `using var cap` 的 `finally` 保证。不得空吞异常（每个 catch 都写 `log`）。
      Files: 新建 `src\Sz3D.Plugins.Cameras\Local2D\LocalCameraCaptureLoop.cs`
      Verify: `dotnet build src\Sz3D.Plugins.Cameras -c Debug` 成功（OpenCvSharp 类型 `VideoCapture`/`Mat`/`Cv2` 可解析）。

- [ ] 5. 新增相机节点 `Camera2DConnectNode`（`[NodeType]` + `[NodeParameter]` + 运行时自校验 + 启动采集即返回）。
      新建 `public sealed class Camera2DConnectNode : NodeBase`，标注 `[NodeType(Category="相机 SDK", Name="2D 相机连接", Description="连接本地摄像头，实时视频显示到 2D 视图（OpenCvSharp4）")]`。成员：`[NodeParameter] public int CameraIndex { get; set; } = 0;`（XML 注释）；`public override IReadOnlyList<PortDescriptor> InputPorts => [];` 与 `OutputPorts => [];`（不加输出端口，避免 `ExtractOutputs` 抢显示）；`public override ValidationResult Validate() => CameraIndex >= 0 ? ValidationResult.Success : ValidationResult.Fail("摄像头索引非法（需 >= 0）");`（注释说明「当前引擎未调用，仅用于契约与单元测试」）。`ExecuteAsync(INodeExecutionContext ctx, CancellationToken cancellationToken)`：开头 `if (CameraIndex < 0) { ctx.LogError("摄像头索引非法（需 >= 0）"); return Task.CompletedTask; }`；再 `if (ctx.LiveFrameSink is null) { ctx.LogWarning("当前环境不支持实时采集"); return Task.CompletedTask; }`；否则 `ctx.LiveFrameSink.StartCapture(CameraIndex); return Task.CompletedTask;`（**不传 nodeId、不传 logger**，立即返回不阻塞）。节点自身不持有 `VideoCapture`。
      Files: 新建 `src\Sz3D.Plugins.Cameras\Local2D\Camera2DConnectNode.cs`
      Verify: `dotnet build src\Sz3D.Plugins.Cameras -c Debug` 成功。

- [ ] 6. 新增 UI 层 `LiveCaptureService`（实现 `ILiveFrameSink`，集中管采集生命周期、封送、限频、日志）。
      新建 `public sealed class LiveCaptureService : ILiveFrameSink`（放 `src\Sz3D.Presentation.WPF\Services\`）。构造：`LiveCaptureService(NodeEditorViewModel editor, Action<bool> onCapturingChanged, Action<string,string> appendLog, Action<Action>? marshal = null)`，其中 `marshal` 默认 `a => System.Windows.Application.Current?.Dispatcher.InvokeAsync(a)`（可注入同步版供测试）。为可测试性，把采集循环抽成可注入委托 `Func<int, Action, Action<byte[]>, Action<string,string>, int, CancellationToken, Task> captureFactory`（可选构造参数，默认 `LocalCameraCaptureLoop.RunAsync`）。字段：`_editor`、`_onCapturingChanged`、`_appendLog`、`_marshal`、`_captureFactory`、`CancellationTokenSource? _cts`、`Task? _loop`、`readonly object _gate = new()`、`long _lastUiUpdateTicks`。
      成员（均带 XML 注释，公共 API 尤甚）：
      - `public bool IsCapturing`：`lock(_gate)` 内返回 `_loop is { IsCompleted: false }`（状态栏单一数据源）。
      - 私有 `LogMarshaled(level,msg)`：`_marshal(() => _appendLog(level, msg))`。
      - `public void StartCapture(int cameraIndex)`：`lock(_gate)` → 若已有活动会话则取消旧 `_cts`、以**异步衔接**（`await oldLoop` 后再 `StartInternal`，不在 UI 线程 `Wait`）启动；否则直接 `StartInternal(cameraIndex)`。`StartInternal` 内：`new _cts` → `_loop = _captureFactory(index, onOpened:() => _marshal(() => _onCapturingChanged(true)), onFrame:PushFrame, log:(l,m)=>LogMarshaled(l,m), targetFps:15, _cts.Token)` → `_loop.ContinueWith(OnLoopEnded, TaskScheduler.Default)`。
      - 私有 `OnLoopEnded(Task t)`：`lock(_gate)` → 若 `ReferenceEquals(t, _loop)` → 清空 `_cts`/`_loop` → `_marshal(() => _onCapturingChanged(false))`。
      - 私有 `PushFrame(byte[] bytes)`（后台线程调用）：限频（当前 tick 与 `_lastUiUpdateTicks` 差 < ~50ms 则 return 丢弃）→ `ImageHelper.BytesToBitmap(bytes)` → `if (bmp is null) { LogMarshaled("warning","帧解码失败，已丢弃"); return; }` → 记录 tick → `_marshal(() => _editor.PushLiveFrame(bmp))`。
      - `public void StopAll()`：`lock(_gate)` 取出并清空 `_cts`/`_loop`（`IsCapturing` 即变 false）→ `_cts?.Cancel()`（**不 `Wait`**）→ `_marshal(() => _onCapturingChanged(false))`。可重入（无会话时空操作）。
      本类**不直接 `using OpenCvSharp`、不直接持 `VideoCapture`**，采集走 `LocalCameraCaptureLoop`。日志一律经 `LogMarshaled` 封送，**严禁**后台线程直接 `_appendLog`/`Logs.Add`。
      Files: 新建 `src\Sz3D.Presentation.WPF\Services\LiveCaptureService.cs`
      Verify: `dotnet build src\Sz3D.Presentation.WPF -c Debug` 成功。

- [ ] 7. 在 `MainViewModel` 装配 `LiveCaptureService` 并接好 运行/停止/新建/加载/状态 的生命周期。
      构造函数内（在 `Editor` 已初始化后）创建 `_liveCapture = new LiveCaptureService(Editor, capturing => StatusText = capturing ? "实时采集中" : "已停止", (level, msg) => Logs.Add(new LogEntry(Now(), "2d_camera", level, msg)))` 并 `Editor.AttachLiveFrameSink(_liveCapture);`，字段 `private readonly LiveCaptureService _liveCapture;`。改 `StopCommand` 为 `new RelayCommand<object>(_ => { _liveCapture.StopAll(); StatusText = "已停止"; })`。新增 `public void ReleaseLiveResources() => _liveCapture.StopAll();`（XML 注释，供窗口关闭调用）。在 `NewProject()` 与 `LoadProject()` 方法开头各加一行 `_liveCapture.StopAll();`。把 `RunGraphAsync` 末尾的 `StatusText = "已停止";` 改为 `StatusText = _liveCapture.IsCapturing ? "实时采集中" : "已停止";`（单一数据源；`RunCommand`/`RunOnceCommand` 主体不变）。
      Files: `src\Sz3D.Presentation.WPF\ViewModels\MainViewModel.cs`
      Verify: `dotnet build src\Sz3D.Presentation.WPF -c Debug` 成功。

- [ ] 8. 应用关闭时释放摄像头：在 `MainWindow.Closing` 钩子追加释放调用。
      把 `Closing += (_, _) => SaveLayout();` 改为 `Closing += (_, _) => { SaveLayout(); _viewModel.ReleaseLiveResources(); };`（先保存布局再释放采集资源）。不改 `App.xaml.cs`。
      Files: `src\Sz3D.Presentation.WPF\MainWindow.xaml.cs`
      Verify: `dotnet build Sz3D.sln -c Debug` 成功（先确保无运行中的 RVS 进程锁定输出 DLL）。

- [ ] 9. 新增 `Sz3D.Plugins.Cameras.Tests` 测试工程并加入解决方案。
      新建工程 `tests\Sz3D.Plugins.Cameras.Tests\Sz3D.Plugins.Cameras.Tests.csproj`，`net10.0-windows`、`Nullable=enable`、`ImplicitUsings=enable`、`IsPackable=false`，`PackageReference` 对齐现有测试工程（`xunit` 2.9.2、`xunit.runner.visualstudio` 2.8.2、`Microsoft.NET.Test.Sdk` 17.12.0、`coverlet.collector` 6.0.2），`<Using Include="Xunit" />`，`ProjectReference` 到 `src\Sz3D.Plugins.Cameras\Sz3D.Plugins.Cameras.csproj`。用 `dotnet sln Sz3D.sln add` 加入解决方案（置于 tests 解决方案文件夹下即可，不强制）。
      Files: 新建 `tests\Sz3D.Plugins.Cameras.Tests\Sz3D.Plugins.Cameras.Tests.csproj`；修改 `Sz3D.sln`
      Verify: `dotnet sln Sz3D.sln add tests\Sz3D.Plugins.Cameras.Tests\Sz3D.Plugins.Cameras.Tests.csproj` 成功；`dotnet build tests\Sz3D.Plugins.Cameras.Tests -c Debug` 成功。

- [ ] 10. 为 `Camera2DConnectNode` 写纯逻辑单元测试（用手写假 `INodeExecutionContext`，不依赖摄像头/WPF）。
      在测试工程新建 `Local2D\Camera2DConnectNodeTests.cs`，用手写 fake 实现 `INodeExecutionContext`（记录 `LogError`/`LogWarning` 调用、提供可控 `LiveFrameSink`：一个记录 `StartCapture(index)` 实参的 fake `ILiveFrameSink`）。用例：(a) `Validate()` 边界 —— `CameraIndex=-1` 返回 `IsValid=false`，`=0`/正数 `IsValid=true`；(b) `ExecuteAsync` 在 `CameraIndex=0` 且 `LiveFrameSink` 非 null 时调用了 `StartCapture(0)` 恰一次且方法已完成（`Task` 立即完成，不阻塞）；(c) `CameraIndex=-1` 时走 `LogError`、**不**调 `StartCapture`；(d) `LiveFrameSink` 为 null 时走 `LogWarning`、不抛异常。
      Files: 新建 `tests\Sz3D.Plugins.Cameras.Tests\Local2D\Camera2DConnectNodeTests.cs`
      Verify: `dotnet test tests\Sz3D.Plugins.Cameras.Tests --filter "FullyQualifiedName~Camera2DConnectNodeTests"` 全部通过。

- [ ] 11. 为 `LiveCaptureService` 写纯逻辑单元测试（注入同步 `marshal` + 假采集循环，不依赖真实 Dispatcher/摄像头）。
      因 `LiveCaptureService` 在 WPF 工程，测试需放到可引用 WPF 工程的测试工程中 —— 若 `Sz3D.Plugins.Cameras.Tests` 不便引用 WPF，则另建 `tests\Sz3D.Presentation.WPF.Tests`（`net10.0-windows`、`UseWPF=true`、同样的测试包、`ProjectReference` WPF 工程）并加入 `Sz3D.sln`；否则复用。构造 `LiveCaptureService` 时注入同步 `marshal`（`a => a()`）与可控假 `captureFactory`（记录 `onOpened` 调用、可按需推若干假 `byte[]` 帧、等待取消后完成）。用例：重复 `StartCapture` 不产生两个活动任务（旧会话被停）；`StopAll` 后 `IsCapturing==false` 且回送 `onCapturingChanged(false)`；假循环自然结束后 `OnLoopEnded` 复位 `IsCapturing` 并回送 false；`StopAll` 在同步 marshal 下不阻塞/不死锁（不 `Wait`）；`PushFrame` 限频 —— 极短间隔连续两次，第二次被丢弃（通过注入可观察的 editor/钩子断言 UI 更新次数）。涉及 `ImageHelper.BytesToBitmap`/`PushLiveFrame` 的真解码路径标 `Category=Integration` 或用注入钩子绕开真实 WPF 解码。
      Files: 新建 `tests\...\LiveCaptureServiceTests.cs`（及可能新建的 `tests\Sz3D.Presentation.WPF.Tests` 工程与 `Sz3D.sln` 改动）
      Verify: `dotnet test <该测试工程> --filter "FullyQualifiedName~LiveCaptureServiceTests"` 全部通过（如引入 Integration 分类，默认 `--filter "Category!=Integration"` 排除真机用例）。

- [ ] 12. 全量构建 + 测试回归 + 原生 DLL 落点实测。
      先确保无运行中的 RVS 进程。全量构建解决方案并跑全部单测（排除 Integration）。构建后检查 OpenCvSharp 原生运行时 DLL（如 `OpenCvSharpExtern.dll`）确实随依赖传递落到 WPF 主程序输出目录 `src\Sz3D.Presentation.WPF\bin\Debug\net10.0-windows\`（或 `runtimes\win-x64\native\` 下）；若未落到，则在 WPF 工程显式加 `OpenCvSharp4.runtime.win`（同 `4.10.0.20241108`）的 `PackageReference` 或用 `<Content>`/运行时资产设置强制复制，并复验。
      Files: 视实测结果可能回改 `src\Sz3D.Presentation.WPF\Sz3D.Presentation.WPF.csproj`
      Verify: `dotnet build Sz3D.sln -c Debug` 成功；`dotnet test Sz3D.sln --filter "Category!=Integration"` 全绿；在 WPF 输出目录能找到 `OpenCvSharpExtern.dll`（PowerShell：`Get-ChildItem -Recurse src\Sz3D.Presentation.WPF\bin\Debug -Filter OpenCvSharpExtern.dll`）。

- [ ] 13. 手动冒烟验证（有摄像头环境，非 CI）。
      构建并运行 `RVS.App`（或 `Sz3D.Presentation.WPF` 生成的 exe，不用 `dotnet run`）。左侧「相机 SDK」分类下应出现「2D 相机连接」算子；拖到画布、点「运行」→ 2D 视图出现本地摄像头实时画面、状态栏显示「实时采集中」；点「停止」→ 画面停止、设备释放、状态栏「已停止」；重复点「运行」不叠加、无设备抢占报错；关闭应用进程退出、摄像头指示灯熄灭（设备被释放）。无摄像头时点「运行」→ 日志出现「打不开摄像头」且应用不崩、2D 视图保持「无图像输出」。
      Files: 无（纯手动验证）
      Verify: 上述现象逐条满足；日志面板来源标签为「2d_camera」；无跨线程异常弹窗/崩溃日志（`logs\crash_*.log` 无新增）。

---

## 备注与假设

- **版本锁定假设**：计划锁定 `OpenCvSharp4` 与 `OpenCvSharp4.runtime.win` 同为 `4.10.0.20241108`（NuGet 上两包共有的稳定正式版）。若实现时不可用，选两包共有的同一精确稳定版（如 `4.11.0.20250507`）并在提交说明中记录。
- **测试工程归属假设**：`LiveCaptureService` 依赖 WPF，其单测工程需能引用 WPF 工程。计划倾向复用 `Sz3D.Plugins.Cameras.Tests`；若其不便引用 WPF（WPF 专有类型 `BitmapImage`/`Application`），则按步骤 11 新建 `Sz3D.Presentation.WPF.Tests`。实现者按实际可编译性二选一，保持「纯逻辑可测、WPF 依赖段用注入 `marshal` 替换」的原则。
- **不做的事**：不改其它算子行为、不动拖拽/过滤/其它面板、不改执行引擎去统一调用 `Validate()`、不引入 OpenCvSharp 之外的采集库、不改 `App.xaml.cs`、不改 `CameraPlugin.cs`。
- **构建前置**：任何 `dotnet build`/`dotnet test` 前确认无运行中的 RVS 进程锁定输出 DLL（基线构建已验证此为唯一的非代码性失败原因）。
