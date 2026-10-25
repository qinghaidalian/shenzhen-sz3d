# 2D 相机连接算子（OpenCvSharp4 本地摄像头实时视频 → 2D 视图）

新增一个「相机 SDK」分类下的 `Camera2DConnectNode`，拖到画布点「运行」后用 OpenCvSharp4 打开本地摄像头，后台循环抓帧编码为 JPEG，经封送在 2D 视图实时刷新。核心设计是绕开「`ExecuteAsync` 跑一次就返回」的引擎契约与「无限视频流」的矛盾：节点只调 `ILiveFrameSink.StartCapture` 启动一路由 UI 侧 `LiveCaptureService` 统管的后台会话，立即返回，不阻塞整图拓扑执行。停止/关闭/新建/加载都经 `StopAll()` 非阻塞取消采集，设备由采集循环的 `using var capture` finally 释放。版本固定、原生 DLL 落点、MVVM 分层、错误处理、限频、单测都与设计/计划一致，并有实证。

Watch for:
- （likely）`StartCapture` 的异步衔接续延在锁外调用 `StartInternal`，后者裸写 `_cts`/`_loop`，与设计「三处方法同一把锁串行化」的不变量不符，存在与 `StopAll`/`OnLoopEnded` 竞态的窗口。单用户实验场景影响很小，非阻断。
- （confirmed）本提交夹带了两处与「2D 相机连接」无关的改动：`MainWindow` 选中节点自动激活属性面板（`ActivatePropertiesPanelForSelection`）、帮助/官网菜单 URL 改为 baidu。它们对应更早的用户请求，不影响相机功能，但混进了同一 commit。
- （confirmed）`PushFrame` 的限频字段 `_lastUiUpdateTicks`/`_hasPushed` 在后台线程读写且不在锁内，理论上有可见性竞态；单路采集下仅影响个别丢/留帧判断，无正确性危害。

**Verdict**: APPROVED

## High-level view

ExecuteAsync 不会阻塞：节点体只做校验 + `StartCapture` + `return Task.CompletedTask`，单测 `ExecuteAsync_ValidIndexWithSink_StartsCaptureOnceAndCompletes` 断言返回的 Task 已完成。实时流的生命周期完全移出执行引擎，由 UI 侧服务承担，引擎拓扑循环一行未改语义。

停止与释放是真释放，不是只改 StatusText：`StopCommand` 现在先 `_liveCapture.StopAll()` 再置文本；`StopAll` 取消 `_cts`，设备由 `LocalCameraCaptureLoop` 的 `using var capture` finally 释放。`MainWindow.Closing` 追加 `_viewModel.ReleaseLiveResources()`，`NewProject`/`LoadProject` 开头也各调一次 `StopAll`。

重复运行不叠加：`StartCapture` 在锁内判活动会话，先取消旧 `_cts`，再以 `ContinueWith` 等旧循环结束后才启动新会话，保证同一时刻单路、绝不两次 `VideoCapture.Open` 抢设备。单测 `RepeatedStartCapture_DoesNotRunTwoActiveSessions` 覆盖。唯一瑕疵是续延里的 `StartInternal` 跑在锁外（见下）。

采集循环可取消、限频、帧 Freeze 后封送：`while (!cancellationToken.IsCancellationRequested)` + `Task.Delay(intervalMs, token)` 响应取消；源头 15fps + UI 侧 50ms 丢帧两道闸；帧经 `ImageHelper.BytesToBitmap`（内部 Freeze）判空后 `_marshal` 回 UI 线程调 `PushLiveFrame`，并 `OnPropertyChanged(HasImageOutput)`。

摄像头打不开优雅收场：`IsOpened()==false` 即 `log("error", …)` 直接 return，不抛不崩，`OnLoopEnded` 复位状态，2D 视图保持「无图像输出」。每个 catch 都写日志，无空吞。

依赖与分层：OpenCvSharp4 两包固定 `4.10.0.20241108`，只加到插件工程；`CopyLocalLockFileAssemblies=true` 使原生 `OpenCvSharpExtern.dll` 随插件与 WPF 输出（已实测落点）。采集/设备代码只在插件层，ViewModel 不引用 `System.Windows.Controls`，WPF 源码无直接 `using OpenCvSharp`。

<details>
<summary>Issues (3)</summary>

1. **StartInternal 锁外执行** — 重复运行时的续延 `ContinueWith(_ => StartInternal(...))` 跑在 `TaskScheduler.Default`，`StartInternal` 裸写 `_cts`/`_loop` 不持 `_gate`，与设计的「单锁串行化」不变量冲突，和 `StopAll`/`OnLoopEnded`/`IsCapturing` 有竞态窗口。建议在 `StartInternal` 内对字段写入加 `lock (_gate)`。非阻断（单用户实验）。
2. **夹带无关改动** — 同一 commit 含选中节点自动激活属性面板、帮助/官网 URL 改 baidu 两处与本算子无关的改动。建议知悉；若走严格提交规范应拆分。非阻断。
3. **限频字段非锁保护** — `_lastUiUpdateTicks`/`_hasPushed` 在后台线程读写不在锁内，有可见性竞态；单路采集下仅影响个别帧的丢/留判断，无正确性危害。可选加 `volatile` 或并入锁。非阻断。

</details>

<details>
<summary>Details</summary>

## ExecuteAsync 不阻塞整图

`Camera2DConnectNode.ExecuteAsync` 的三条路径都同步返回 `Task.CompletedTask`：索引 `< 0` 时 `LogError` 返回；`LiveFrameSink is null` 时 `LogWarning` 返回；否则 `StartCapture(CameraIndex)` 后返回。`StartCapture` 契约明确「调用后尽快返回、不阻塞」，`LiveCaptureService.StartCapture` 实现也只是启动后台 Task 并挂续延，不等待。这解决了设计第一节点出的根本矛盾——若在节点里跑 `while` 抓帧会永久卡住 `await node.ExecuteAsync`，使下游节点永不执行、`RunGraphAsync` 永不返回。单测 `Assert.True(task.IsCompleted)` 固化了这一行为。

## 停止/关闭/切项目真正释放设备

`StopAll` 在锁内取出并清空 `_cts`/`_loop`（`IsCapturing` 当即变 false），然后锁外 `cts?.Cancel()`，不 `Wait`。真正的设备释放发生在 `LocalCameraCaptureLoop.RunAsync` 的 `using var capture = new VideoCapture(index)`：取消令牌触发后 `Task.Delay(intervalMs, token)` 抛 `OperationCanceledException`，循环退出，`using` 的 finally 释放原生句柄。设计第二节点明 `StopAll` 必须非阻塞——若在 UI 线程 `Wait` 后台任务，而后台收尾又经 `Dispatcher.InvokeAsync` 回 UI，会死锁；当前实现不 `Wait`，避开了。

四个停止入口齐备：`StopCommand`（`StopAll()` 再置「已停止」）、`MainWindow.Closing`（`SaveLayout()` 后 `ReleaseLiveResources()` → `StopAll()`）、`NewProject`/`LoadProject` 开头各 `StopAll()`。关闭挂钩落在 `MainWindow.Closing` 而非 `App.OnExit`，与设计一致（`App` 拿不到 `MainViewModel` 引用）。

## 重复运行不叠加 —— 以及锁外 StartInternal 的竞态

`StartCapture` 进锁后，若 `_loop is { IsCompleted: false }` 则取消旧 `_cts`，挂 `oldLoop.ContinueWith(_ => StartInternal(cameraIndex), …, TaskScheduler.Default)`——等旧循环真正结束才启动新会话，全程不阻塞 UI。这保证了同一时刻单路、不会两次 `VideoCapture.Open` 抢同一设备。`RepeatedStartCapture_DoesNotRunTwoActiveSessions` 断言旧会话收到取消、`first.Complete()` 后新会话才起、始终恰一路活动。

瑕疵在于这条续延跑在 `TaskScheduler.Default`（线程池），其调用的 `StartInternal` 直接写 `_cts = cts; _loop = loop;` 而**不持 `_gate`**：

```csharp
oldLoop.ContinueWith(
    _ => StartInternal(cameraIndex),   // 锁外执行
    CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
...
private void StartInternal(int cameraIndex)
{
    var cts = new CancellationTokenSource();
    _cts = cts;      // 无 lock
    ...
    _loop = loop;    // 无 lock
    loop.ContinueWith(OnLoopEnded, ...);
}
```

设计第二节明确要求「`StartCapture`/`StopAll`/`OnLoopEnded` 用同一把 `lock` 串行化」。走 else 分支（无活动会话）时 `StartInternal` 确实在锁内；但续延路径在锁外。若此刻用户点「停止」或旧会话的 `OnLoopEnded` 恰好并发，可能出现「StopAll 先把字段置 null、随后续延又把 `_loop` 写成新会话」导致停止被覆盖，或字段写入与 `IsCapturing` 读取的内存可见性问题。单用户手动点按的实验场景触发概率极低，故列为 likely、非阻断；修法是把 `StartInternal` 体内对 `_cts`/`_loop` 的写入包进 `lock (_gate)`。

## 采集循环：可取消、限频、Freeze、封送

`LocalCameraCaptureLoop.RunAsync` 主循环 `while (!cancellationToken.IsCancellationRequested)`，末尾 `await Task.Delay(intervalMs, cancellationToken)` 既做 15fps 源头限速又响应取消。读帧失败计数到 `ReadFailureThreshold=30` 则 `log("error")` 后 `return`，由服务侧 `OnLoopEnded` 统一复位状态——循环自身不碰服务状态，符合设计 Finding 4。

UI 侧第二道闸在 `PushFrame`：`nowMs - _lastUiUpdateTicks < 50ms` 则丢弃，首帧 `_hasPushed=false` 必过。帧经 `ImageHelper.BytesToBitmap`（内部 Freeze，失败返回 null），null 则记 warning 丢弃、不改 `ImageOutput`（避免 2D 视图闪回「无图像」）。非空则 `_marshal(() => _editor.PushLiveFrame(bitmap))` 回 UI 线程，`PushLiveFrame` 赋 `ImageOutput` 并 `OnPropertyChanged(HasImageOutput)`。`PushFrame_ThrottlesRapidFrames_SecondFrameDropped` 用固定时钟确定性地验证了限频。

限频字段 `_lastUiUpdateTicks`/`_hasPushed` 由后台线程读写且不在 `_gate` 内，严格说有可见性竞态；单路采集下只影响个别帧的丢/留判断，无数据损坏或崩溃风险，列为 possible-impact 的 confirmed 事实、非阻断。

## 错误处理与日志封送

打不开摄像头 `IsOpened()==false` → `log("error", "打不开摄像头(index=…)…")` → `return`（finally 释放），节点早已返回，`OnLoopEnded` 复位，2D 视图保持空；不抛不崩。单帧 `Read`/`ImEncode` 异常被内层 catch 记 warning 后继续，`OperationCanceledException` 重抛由外层处理；外层 catch 分「取消→info」「其它异常→error」。每个 catch 都写 `log`，无空吞，符合编码规范。

日志封送正确：后台线程产日志经 `LogMarshaled` → `_marshal` → UI 线程 `_appendLog`（`Logs.Add`，来源标签「2d_camera」），避免后台直写绑定 UI 的 `ObservableCollection`。设计明令「严禁后台直接 Logs.Add / 复用 UiContext 未封送的 log 闭包」，实现遵守。

## 依赖、原生 DLL、MVVM 分层

两包 `OpenCvSharp4` 与 `OpenCvSharp4.runtime.win` 在插件 csproj 固定为精确稳定正式版 `4.10.0.20241108`（非预览、非开区间），与计划锁定值一致。`CopyLocalLockFileAssemblies=true` 让托管与原生资产随插件输出。实测确认 `OpenCvSharpExtern.dll`（win-x64/win-x86）与 `OpenCvSharp.dll`、`opencv_videoio_ffmpeg4100_64.dll` 均落到 WPF 主程序输出目录，避免运行时 `DllNotFoundException`。

分层干净：OpenCvSharp 只被 `Sz3D.Plugins.Cameras` 直接引用；WPF 工程源码无任何 `using OpenCvSharp`（grep 仅命中 obj/bin 生成物），依赖经 `ProjectReference` 传递。`LiveCaptureService` 通过 `LocalCameraCaptureLoop` 间接用采集库，自身不持 `VideoCapture`。ViewModel 层未引用 `System.Windows.Controls`；`BitmapImage`（`System.Windows.Media.Imaging`）为规范允许。属性面板自动激活逻辑放在 code-behind `MainWindow.xaml.cs` 操作 AvalonDock 布局，属 View 关注点，未侵入 ViewModel。

## 引擎改动的性质

`ExecutionEngine.cs` 的 `NodeExecutionContext` 新增 `public ILiveFrameSink? LiveFrameSink => null;`。计划说「不改执行引擎」，但这是给 `INodeExecutionContext` 加成员后另一实现必须补齐的编译性修复，返回 `null` 不引入行为变化，非执行语义改动——不构成计划偏离。

## 规范与测试

规范符合：公共 API 有 XML 注释、私有字段 `_camelCase`、异步 `Async` 后缀 + `Task`、`CancellationToken cancellationToken`、`ArgumentNullException.ThrowIfNull`、无 `async void`（`ContinueWith` 回调为同步 `Action<Task>`）。

测试覆盖节点四条路径（Validate 边界、有效索引起采恰一次且即返、负索引走 LogError 不起采、null sink 走 LogWarning 不抛）与服务生命周期六例（起采置 IsCapturing、重复起采不叠加、StopAll 非阻塞复位、自然结束经 OnLoopEnded 复位、StopAll 可重入、限频丢帧）。

Not tested（已在 verification.md 声明并有理由）：GUI 端到端（拖拽→运行→2D 出画面→停止/关闭释放设备）无法自动截图，需人工冒烟；真机 `VideoCapture(0)` 抓帧 + JPEG 编码链路由临时探针用例实测通过后删除。锁外 `StartInternal` 的并发竞态未有针对性测试（现有重复起采测试走的是「旧循环 Complete 后」的时序，不触发与 StopAll 的并发交叉）。

</details>

<details>
<summary>File map</summary>

- `src/Sz3D.Core.Infrastructure/Contracts/ILiveFrameSink.cs`（新）— `StartCapture(int)` 契约。
- `src/Sz3D.Core.Infrastructure/Contracts/INodeExecutionContext.cs` — 新增可空 `LiveFrameSink`。
- `src/Sz3D.Core.Infrastructure/Execution/ExecutionEngine.cs` — `NodeExecutionContext.LiveFrameSink => null`（编译性补齐）。
- `src/Sz3D.Plugins.Cameras/Local2D/Camera2DConnectNode.cs`（新）— `[NodeType]` 节点，校验 + StartCapture 即返。
- `src/Sz3D.Plugins.Cameras/Local2D/LocalCameraCaptureLoop.cs`（新）— OpenCvSharp 采集循环，可取消、using 释放、限速、不空吞。
- `src/Sz3D.Plugins.Cameras/Sz3D.Plugins.Cameras.csproj` — OpenCvSharp4 两包固定版 + CopyLocalLockFileAssemblies。
- `src/Sz3D.Presentation.WPF/Services/LiveCaptureService.cs`（新）— `ILiveFrameSink` 实现，生命周期/封送/限频/日志；StartInternal 续延锁外（见 Issue 1）。
- `src/Sz3D.Presentation.WPF/ViewModels/NodeEditorViewModel.cs` — `AttachLiveFrameSink`/`PushLiveFrame`，UiContext 透传 sink。
- `src/Sz3D.Presentation.WPF/ViewModels/MainViewModel.cs` — 装配服务、Stop/New/Load/状态单一数据源、ReleaseLiveResources。
- `src/Sz3D.Presentation.WPF/MainWindow.xaml.cs` — Closing 释放采集；另夹带属性面板自动激活 + baidu URL（见 Issue 2）。
- `tests/Sz3D.Plugins.Cameras.Tests/*`（新）— 节点纯逻辑单测 + 工程。
- `tests/Sz3D.Presentation.WPF.Tests/*`（新）— LiveCaptureService 单测 + 工程。

完整 diff：`git show 977146a`
</details>
