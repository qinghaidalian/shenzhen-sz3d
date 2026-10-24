# 技术设计：2D 相机连接算子（本地摄像头实时视频 → 2D 视图）

## 概述

在「相机 SDK」分类下新增一个 `Camera2DConnectNode`（放在 `Sz3D.Plugins.Cameras/Local2D/Camera2DConnectNode.cs`），在节点类上标注 `[NodeType(Category="相机 SDK", Name="2D 相机连接", …)]`——这就是它被 `NodeLibrary.ScanPlugins()` 反射发现、出现在左侧算子列表、可拖到画布的唯一必要条件（详见第七节与第十一节对注册机制的更正）。用户把它拖到画布、点「运行」后，走和其它算子完全相同的执行流程；节点内部用 OpenCvSharp4 打开本地默认摄像头（设备索引默认 0），持续抓帧并把实时画面推送到应用已有的「2D 视图」停靠面板（`panel.view2d` 里绑定 `Editor.ImageOutput` 的 `<Image>`）。其运行时 TypeId 由 `NodeLibrary` 计算为 `"Sz3D.Plugins.Cameras:Camera2DConnectNode"`（程序集名 + 类型名），`.rvsp` 持久化/加载按此 TypeId 匹配。

根本矛盾：现有执行模型是「按拓扑序 `await node.ExecuteAsync(...)` 跑一次就返回」（见 `NodeEditorViewModel.ExecuteAsync`），而实时视频是无限连续流。若在 `ExecuteAsync` 里跑 `while(抓帧)` 循环，会永久阻塞 `await`、整图执行永不返回、UI 卡死。设计的核心就是解决这个冲突，同时满足：点「停止」能停采集并释放摄像头、关闭应用能释放摄像头、重复点「运行」不叠加采集循环、摄像头独占设备不冲突、帧跨线程安全推送到 UI 且不被高帧率压垮、MVVM 分层不被破坏（ViewModel 不引用 `System.Windows.Controls`，采集/设备代码留在插件层）。

技术栈（批准后锁定）：.NET 10 / C# 13 / `net10.0-windows`；采集库 **OpenCvSharp4**（含 `OpenCvSharp4.runtime.win` 原生运行时）；UI 为既有 WPF + AvalonDock + Nodify；帧编码走 OpenCvSharp 的 `Cv2.ImEncode(".jpg", ...)` 产出 `byte[]`，UI 侧复用既有 `ImageHelper.BytesToBitmap` 解码为已 `Freeze()` 的 `BitmapImage`。不引入 OpenCvSharp 之外的任何新采集库。

---

## 一、避免 ExecuteAsync 无限阻塞：方案选型

**选定方案 A（倾向方案）：`ExecuteAsync` 只负责「启动一个后台可取消的采集循环并尽快返回」，循环持续推帧直到收到停止信号；设备与循环的生命周期由一个 UI 侧的「实时采集会话」服务统一持有，负责 Stop/Dispose。**

拒绝方案 B（给执行引擎引入真正的 `CancellationTokenSource`、`ExecuteAsync` 内 `while(!ct.IsCancellationRequested)` 抓帧）的理由：方案 B 虽然让「停止」语义天然成立，但它会让 `await node.ExecuteAsync(...)` 阻塞直到用户点停止——而 `NodeEditorViewModel.ExecuteAsync` 是**按拓扑序串行 await 每个节点**的。只要相机节点不是图里最后一个、或用户在它之后还挂了别的算子，整图执行就会卡在相机节点上，下游节点永远不执行，`ExtractOutputs` 永远不被调用，`RunGraphAsync` 永不返回、状态栏永远停在「运行中」。这与「走和其它算子一样的执行流程、跑完返回」的要求直接冲突。方案 A 让 `ExecuteAsync` 快速返回（只做「启动采集」这一件事），整图拓扑执行照常走完，实时帧通过独立的旁路通道持续更新 2D 视图，二者解耦，符合现有「跑一次就返回」的引擎契约且无需改动拓扑执行循环本身。

方案 A 的代价是「停止」不能再只依赖 `CancellationToken.None`（现有引擎传的就是 `None`），必须额外引入一个贯穿 UI 的、与具体某次采集绑定的停止句柄。本设计用一个 **`LiveCaptureService`（UI 侧单例服务，注入进执行上下文）** 来持有后台采集任务、`CancellationTokenSource` 与「当前活动会话」登记表，实现 Stop/Dispose 与「重复运行不叠加」。

### 执行时序（方案 A）

1. 用户点「运行」→ `MainViewModel.RunGraphAsync` → `Editor.ExecuteAsync(log)`。
2. 拓扑序执行到 `Camera2DConnectNode.ExecuteAsync(ctx, ct)`：
   - 校验 `CameraIndex`（节点内自行校验，见第四节——引擎不调用 `Validate()`）；
   - 通过 `ctx` 拿到 `ILiveFrameSink`（见第三节），调用 `sink.StartCapture(cameraIndex)`（**不传 nodeId、也不传 logger**——日志职责留 UI 侧，见第三节 Finding 2 方案 Y）；
   - **立即 `return Task.CompletedTask`**（或 `await Task.CompletedTask`），不等待任何帧。
3. `ExecuteAsync` 继续执行图里其余节点并正常返回。`RunGraphAsync` 结束时**不再无条件置「已停止」**，而是查询 `LiveCaptureService.IsCapturing`：若已有活动采集会话则置「实时采集中」，否则置「已停止」（见下「关于状态栏语义」——此为单一数据源，不依赖消息队列顺序）。
4. 后台采集任务在 `LiveCaptureService` 内持续 `cap.Read(mat)` → 编码 → 推帧到 `Editor.PushLiveFrame(...)`，直到取消。
5. 用户点「停止」→ `MainViewModel.StopCommand` → `LiveCaptureService.StopAll()` → 取消采集任务、`VideoCapture.Release()/Dispose()`，状态栏复位「已停止」。
6. 关闭应用 → 主窗口 `Closing` → `MainViewModel.ReleaseLiveResources()` → `LiveCaptureService.StopAll()` 同样释放（挂钩落点更正见第七节 8）。

> **关于节点 Id（Finding 1，round 1 已采纳并保持）**：`NodeBase` 没有 `Id` 属性，`Guid` 只存在于 `NodeModel`，而节点实例执行时拿到的 `UiContext` 并不向节点暴露自身 `Guid`，因此节点内**无法**取得 nodeId。本设计据此把 `ownerNodeId` 从 `ILiveFrameSink.StartCapture` 契约中彻底移除。round 2 进一步按 Finding 2 方案 Y 把 logger 也移出签名，最终签名定稿为 **`void StartCapture(int cameraIndex)`**。这与本设计「同一时刻单路采集、后者赢」的约定自洽——会话归属无需按节点 Id 区分，日志由 UI 侧服务用固定标签「2D 相机连接」产出即可（见第三节）。

> **关于状态栏语义（更正 Finding 6，round 2 改为单一数据源）**：方案 A 下 `RunGraphAsync` 会立即走完，若放任 `StatusText` 回「已停止」而画面仍在刷新，会造成「状态=已停止但视频在动」的交互矛盾。round 1 曾设想「靠 `Dispatcher.InvokeAsync` 排队让『实时采集中』覆盖『已停止』」，但该顺序**不成立**：`RunGraphAsync` 的末尾本身已是 `await ExecuteAsync(...)` 之后的 continuation（同样排在 UI 消息队列里），而「打开摄像头成功」发生在后台线程、其封送何时入队取决于摄像头打开耗时（通常几十~几百 ms，**碰巧**晚到但无保证）。因此 round 2 改为**单一数据源判定**，彻底不依赖消息队列顺序：
>
> - `LiveCaptureService` 暴露 `public bool IsCapturing { get; }`（在 `lock` 内按「是否有活动会话」返回），作为状态文本的权威事实源。
> - `RunGraphAsync` 末尾不再无条件写「已停止」，改为 `StatusText = _liveCapture.IsCapturing ? "实时采集中" : "已停止";`。
> - 仍保留 `Action<bool> onCapturingChanged` 回送通道，但职责收窄为处理「**迟到**」场景：若 `RunGraphAsync` 收尾时设备尚未打开完（此刻 `IsCapturing` 仍为 false、文本先置「已停止」），稍后 `LocalCameraCaptureLoop` 确认 `IsOpened()==true` 时经封送回送 `true`，`MainViewModel` 再把 `StatusText` 刷成「实时采集中」；`StopAll` 结束回送 `false` 复位「已停止」。无论回送先到还是 `RunGraphAsync` 末尾先执行，最终态都由「是否真的在采集」决定，不再是竞态。
> - `RunCommand` 与 `RunOnceCommand` 当前都指向同一 `RunGraphAsync`，本设计不改变这一点（两者对采集节点行为一致：都启动采集）；状态语义由上述单一数据源 + 回送统一处理，不依赖区分两个命令。

---

## 二、设备独占、停止、释放、不叠加

摄像头是独占设备：同一索引的 `VideoCapture` 不能被同时打开两次，重复 `Open` 会抛错或拿到黑帧/失败。`LiveCaptureService` 负责全部生命周期：

- **单活动会话登记表**：`LiveCaptureService` 内维护「当前活动会话」。约定**同一时刻整个应用只允许一路 2D 实时采集**（本次实验目标是单摄像头）。`StartCapture` 进入时先 `StopAll()` 掉已有会话（含 `Release` 设备、等待旧任务退出），再开新会话。这样**重复点「运行」只会替换而不会叠加**采集循环，也不会出现两个 `VideoCapture.Open` 抢同一设备。
- **停止（`StopAll()` 的非阻塞语义，更正 Finding 5）**：`StopCommand`、`ReleaseLiveResources`、`NewProject`/`LoadProject`、`MainWindow.Closing` 都在 **UI 线程同步**调用 `StopAll()`。若 `StopAll()` 用 `_loop.Wait(timeout)` 在 UI 线程阻塞，而后台循环收尾（首帧/打开成功回送、日志封送）又用 `Dispatcher.InvokeAsync` 回 UI，就会**死锁**（UI 线程 Wait 住、封送排不进来）。因此定稿 `StopAll()` 为**不阻塞 UI 线程**的实现：
>
>   1. 加锁，取出当前 `_cts`/`_loop`，清空字段（登记立即复位，`IsCapturing` 变 false）；
>   2. `_cts?.Cancel()`；
>   3. **不在 UI 线程上 `Wait`**。设备的真正释放由 `LocalCameraCaptureLoop` 的 `finally`（`using var cap`）保证——取消后循环会在下一轮检查到 `ct` 退出并释放，略有延迟但必然发生；
>   4. 为「等旧会话退出再开新会话」的场景（`StartCapture` 入口），改用**异步衔接**：`StartCapture` 内部不同步等旧任务，而是把「取消旧会话 → 待其 `Task` 结束 → 再 new 新会话」串成一个 `async` 续延（`_pendingStart = oldLoop.ContinueWith(_ => StartInternal(index))` 或在服务内维护一个 `await oldLoop` 后再启动的私有 `async` 方法），全程不阻塞 UI 线程；
>   5. 所有回送（`onOpened`/`onCapturingChanged`/日志）一律 `Dispatcher.InvokeAsync`（非阻塞），**绝不**在取消收尾路径里用阻塞的 `Dispatcher.Invoke`。
>
>   `StopCommand` 现状只改 `StatusText="已停止"`，改为「先 `LiveCaptureService.StopAll()`（非阻塞）→ 置 `StatusText="已停止"`」。因 `StopAll()` 已在锁内即时复位登记、`IsCapturing` 当即为 false，状态文本无需等后台任务真正结束即可正确显示。
- **应用关闭释放（更正 Finding 3）**：`MainViewModel` 由 `MainWindow` 自己 `new MainViewModel()` 并作为 `DataContext` 持有，`App` 没有 `MainViewModel` 引用，也没有 DI 容器；因此不在 `App.OnExit` 里释放。改为利用 `MainWindow` 已有的 `Closing += (_, _) => SaveLayout();` 钩子，在 `Closing` 处理里追加 `_viewModel.ReleaseLiveResources()`（`_viewModel` 在 `MainWindow` 字段中现成可取）。`ReleaseLiveResources()` 内部调 `LiveCaptureService.StopAll()`，确保进程退出前摄像头被释放、不残留设备占用。
- **采集循环自身的清理**：后台任务用 `try/finally`，`finally` 中确保 `mat.Dispose()` 与 `capture` 释放，即使中途异常或取消也不泄漏原生句柄。
- **循环自停与服务状态一致（更正 Finding 4）**：`LocalCameraCaptureLoop.RunAsync` **自身绝不「停止会话」或触碰服务状态**——它只负责「打开设备、循环抓帧推帧、致命时正常返回或抛出、`finally` 释放设备」。会话登记的清空与 `onCapturingChanged(false)` 回送**统一发生在服务侧**：`LiveCaptureService` 在 `StartCapture` 里以 `_loop = LocalCameraCaptureLoop.RunAsync(...)` 持有任务后，挂一个续延 `_loop.ContinueWith(t => OnLoopEnded(t))`（`OnLoopEnded` 加锁判断「该任务仍是当前活动会话」后才清登记并回送 `false`，经封送）。这样无论循环是「被 `StopAll` 取消而退出」「连续读帧失败自然返回」还是「异常抛出」，**循环结束与服务状态复位都在同一处（`OnLoopEnded`）发生**，杜绝「画面已停、设备已释放，但状态栏仍显示『实时采集中』」的不一致。第六节「连续读帧失败阈值」行为据此改为「循环 `return`（正常结束），由 `OnLoopEnded` 收尾」，而非循环内自行改服务状态。
- **线程安全**：`StartCapture`/`StopAll`/`OnLoopEnded` 用同一把 `lock` 串行化，避免「停止」与「再次运行」并发导致双重释放或竞态；`OnLoopEnded` 在锁内用「任务身份比对」（`t == _loop`）避免误清掉已被新会话替换的登记。

---

## 三、帧推送通道（相机节点 → NodeEditorViewModel.ImageOutput）

这是跨层设计的关键，必须同时满足：(a) 插件层不能引用 `System.Windows.*`（`PortDescriptor.DataType` 里出现 `byte[]` 是现有惯例，但不能出现 WPF 类型）；(b) `INodeExecutionContext` 在 `Sz3D.Core.Infrastructure` 里，该程序集不引用 WPF；(c) ViewModel 不引用 WPF **控件**类型（即 `System.Windows.Controls`）；`BitmapImage` 属于 `System.Windows.Media.Imaging`、`NodeEditorViewModel` 现已 `using System.Windows`/`System.Windows.Media.Imaging`，这是 coding-standards 允许的（约束只禁控件类型，不禁 `System.Windows`/`Media.Imaging`，更正 NIT 8 的措辞）。

**选定方案：扩展 `INodeExecutionContext` 增加一个「实时帧接收器」入口 `ILiveFrameSink`，帧以编码后的 `byte[]`（JPEG）形式跨层传递；UI 侧 `LiveCaptureService` 实现 `ILiveFrameSink`，负责解码、`Freeze()`、`Dispatcher` 封送与限频，最终调 `NodeEditorViewModel.PushLiveFrame(BitmapImage)`（参数类型统一为 `BitmapImage`，与 `ImageOutput`/`BytesToBitmap` 一致，更正 NIT 9）。**

**日志职责归属（Finding 2 定案 = 方案 Y）**：节点调用 `StartCapture` 时**不**传入 logger，`StartCapture` 签名收敛为 `void StartCapture(int cameraIndex)`。采集过程日志完全由 UI 侧 `LiveCaptureService` 产出——它本就在 UI 层、持有 `NodeEditorViewModel`，能拿到 `Application.Current.Dispatcher` 并以封送安全的方式写 `Logs`（具体封送机制见本节末「后台线程写 Logs 的封送」）。采用方案 Y 的理由：(1) 它让「节点 → `StartCapture` 实参」在签名层面**闭合**——节点只需一个 `int`，无须从 `ctx` 取一个接口未暴露的 `ICaptureLogger`（round 1 曾把 logger 塞进签名却无来源，造成断链，见 Finding 2）；(2) 彻底消除对 `UiContext` 的构造改造压力（`UiContext` 只需多透传一个 `ILiveFrameSink?`，无须再 `new` 并长期持有 `MarshaledCaptureLogger`，解 Finding 1）；(3) `ICaptureLogger` 不再需要跨层，可不进 `Sz3D.Core.Infrastructure/Contracts`（解 Finding 7）。拒绝方案 X（给 `INodeExecutionContext` 加 `ICaptureLogger? CaptureLogger`）的理由：那会为「仅采集节点用、且日志实现天然属 UI 层」的职责在通用执行契约上增加一个成员，污染面更大，且 logger 的生命周期（需活过 `ExecuteAsync` 返回、长跑于后台）与「一次节点执行上下文」语义不符。

与「扩展 `IProgress<图像帧>`」相比，选 `ILiveFrameSink` 的理由：实时采集的生命周期（Start/Stop/设备持有）不属于「一次节点执行的进度」语义，硬塞进 `IProgress<NodeProgress>` 会让进度通道承担它不该管的设备生命周期；且采集需要「启动即返回、后台长跑」，`IProgress` 只能报告点状事件，无法表达「启动一个会话、绑定一个可停止的循环」。独立的 `ILiveFrameSink` 把「启动采集会话」和「推送一帧」两件事表达清楚，职责单一。

帧为什么用 `byte[]` 而非 `BitmapSource` 跨层：`Sz3D.Core.Infrastructure`（`INodeExecutionContext` 所在程序集）不引用 WPF，`BitmapSource` 不能出现在该层接口上；而 `byte[]` 是现有端口数据惯例（`Percipio3DCameraNode` 的 `ColorImage` 就是 `byte[]`），`ImageHelper.BytesToBitmap` 已能把 `byte[]`→已 `Freeze` 的 `BitmapImage`。因此采集循环在插件层把 `Mat` 用 `Cv2.ImEncode(".jpg", mat, out byte[] buf)` 编码为 JPEG 字节，经 `ILiveFrameSink.PushFrame(byte[])` 传出；WPF 侧统一解码。编码在后台采集线程做（CPU 占用留在后台，不压 UI 线程）。

### 新增契约（`Sz3D.Core.Infrastructure/Contracts`）

只需在契约层新增 `ILiveFrameSink` 一个接口（`ICaptureLogger` 不再跨层，见下）：

```csharp
/// <summary>实时帧接收器——由 UI 侧实现，供需要持续推帧的采集节点使用。</summary>
public interface ILiveFrameSink
{
    /// <summary>启动一路实时采集会话。实现方负责打开设备、后台循环抓帧、
    /// 重复调用先停旧会话再开新会话（同一时刻仅一路）。调用后应尽快返回，不阻塞。
    /// 采集过程日志由实现方（UI 侧服务）自行产出并封送，节点无须传入 logger。</summary>
    /// <param name="cameraIndex">本地摄像头设备索引。</param>
    void StartCapture(int cameraIndex);
}
```

> **`ICaptureLogger` 归属（更正 Finding 7）**：方案 Y 下 `ICaptureLogger` 只有 UI 侧 `LiveCaptureService`/`LocalCameraCaptureLoop` 之间使用，不跨程序集边界，因此它**不再**放入 `Sz3D.Core.Infrastructure/Contracts`。有两种落点：(i) 若 `LocalCameraCaptureLoop` 在插件层（`Sz3D.Plugins.Cameras`）需要一个「写日志」的回调，但又不能引用 WPF，则把它收敛成一个最朴素的委托 `Action<string,string> log`（(level,message)）传入 `RunAsync`，无需定义 `ICaptureLogger` 接口；(ii) 若仍想要强类型接口，`ICaptureLogger` 定义在 `Sz3D.Plugins.Cameras` 内部即可。**定案取 (i)**：`LocalCameraCaptureLoop.RunAsync` 收一个 `Action<string,string> log` 委托（插件层零 WPF 依赖），`LiveCaptureService` 传入一个「封送后写 `Logs`」的委托实现。这样契约层只新增 `ILiveFrameSink`，不引入任何只有 UI 用的类型。

`INodeExecutionContext` 增加一个可空属性（可空以保持对现有不需要实时帧的节点与测试的兼容）：

```csharp
public interface INodeExecutionContext
{
    // …现有成员不动…
    /// <summary>实时帧接收器；仅实时采集节点使用，其余节点可忽略。可能为 null（如单元测试上下文）。</summary>
    ILiveFrameSink? LiveFrameSink { get; }
}
```

> 兼容性：新增成员会让 `INodeExecutionContext` 的其它实现（如测试里的假上下文）需要补一个 `LiveFrameSink => null`。全仓目前真实实现只有 `NodeEditorViewModel.UiContext` 一处；测试里若有 mock 用 Moq 默认返回 null 即可。设计上把它做成可空属性而非方法，正是为了让「不关心实时帧」的实现零成本（返回 null）。**注意**：方案 Y 下 `INodeExecutionContext` **只新增 `LiveFrameSink` 这一个成员**，不新增 `CaptureLogger`（logger 不跨层），这也是 `UiContext` 改造最小化的关键（见下「装配与注入」）。

### 谁负责 Dispatcher 封送

**`LiveCaptureService`（UI 侧）负责封送。** 后台采集循环在非 UI 线程产出 `byte[]`；`LiveCaptureService.PushFrame(byte[])` 内部：
1. 限频判断（见第五节），决定是否丢弃该帧；
2. `ImageHelper.BytesToBitmap(bytes)` 解码为已 `Freeze()` 的 `BitmapImage`（`Freeze` 后可跨线程安全传递）。**该方法返回 `BitmapImage?`，空字节或解码异常时返回 `null`**；因此这里必须判空：`if (bmp is null) { LogWarningMarshaled("帧解码失败，已丢弃"); return; }`——丢弃该帧、**不封送、不改 `ImageOutput`**（避免把 2D 视图瞬间闪回「无图像输出」），见 Finding 4。
3. `Application.Current?.Dispatcher.InvokeAsync(() => _editor.PushLiveFrame(bmp))` 把 UI 更新封送回 UI 线程（`bmp` 此时已非空）。

插件层（采集节点与采集循环）**完全不碰 `Dispatcher`、不碰 WPF**，只产出 `byte[]`。这样 MVVM 分层清晰：设备与编码在插件层/服务层，UI 封送在 UI 服务层，ViewModel 只暴露一个线程中立的 `PushLiveFrame`。

### 后台线程写 Logs 的封送（更正 Finding 7，务必遵守）

现状 `UiContext.LogInfo/Warning/Error` 直接调用构造时传入的 `log` 闭包，而该闭包的真实实现是 `MainViewModel.RunGraphAsync` 里的 `(level,msg) => Logs.Add(new LogEntry(...))`——**直接 `Logs.Add`、没有任何 Dispatcher 封送**。现状之所以安全，是因为所有节点 `ExecuteAsync` 都在 UI 线程同步跑完；但实时采集的日志来自**后台采集线程**，若直接复用这个 `log` 闭包，会从后台线程改写绑定到 UI 的 `ObservableCollection<LogEntry> Logs`，触发跨线程修改异常。

方案 Y 下日志由 UI 侧 `LiveCaptureService` 产出，封送责任就落在它身上，天然避开了 round 1 「把 logger 经 ctx 泄漏到后台线程」的复杂度。具体约定：

- `LiveCaptureService` 持有一个**自己的**封送写日志方法（记为 `LogMarshaled(level, msg)`），内部 `Application.Current?.Dispatcher.InvokeAsync(() => _appendLog(level, msg))`，其中 `_appendLog` 是 `MainViewModel` 在装配时注入的「写 `Logs` 的委托」（即 `(level,msg) => Logs.Add(new LogEntry(Now(),"2d_camera",level,msg))`，固定来源标签「2D 相机连接」）。
- `LiveCaptureService` 把 `(level,msg) => LogMarshaled(level,msg)` 作为 `Action<string,string> log` 委托传给 `LocalCameraCaptureLoop.RunAsync`；采集循环在后台线程调用这个委托时，实际写入已被封送回 UI 线程。
- **严禁**在后台线程直接 `Logs.Add`，也**严禁**复用 `UiContext` 那个未封送的 `log` 闭包。
- `Application.Current` 为 null（测试/设计期）时，封送跳过或走注入的同步执行委托（见第九节可测试性），不崩。

### NodeEditorViewModel 改动：ImageOutput setter 与实时更新入口

现状 `ImageOutput` 的 setter 是 `private`，只在 `ExtractOutputs` 里赋值。新增一个公开方法而非放开 setter，语义更清楚、也避免外部随意改写。参数类型统一为非空 `BitmapImage`（与 `ImageOutput` 字段类型 `BitmapImage?`、`BytesToBitmap` 返回类型 `BitmapImage?` 一致；调用点 `PushFrame` 已保证非空，见上，避免 CS8604 可空性警告），不用 `BitmapSource`（更正 Finding 9 的文内类型不一致）：

```csharp
/// <summary>由实时采集服务在 UI 线程调用，推送一帧到 2D 视图。</summary>
public void PushLiveFrame(BitmapImage frame)
{
    ImageOutput = frame;                       // 复用现有 private setter
    OnPropertyChanged(nameof(HasImageOutput)); // 触发「无图像输出」提示隐藏
}
```

`ImageOutput` 的 setter 保持 `private`；`PushLiveFrame` 是同类内方法，可直接写 private setter。`HasImageOutput` 计算属性不变，仅需在推帧时主动 `OnPropertyChanged(nameof(HasImageOutput))`（与 `ExtractOutputs` 现有做法一致）。`<Image Source="{Binding Editor.ImageOutput}"/>` 绑定不变，每次 `PushLiveFrame` 赋新 `BitmapImage` 即触发 `Set(ref ...)` 的属性通知刷新画面。

> 注意：每帧都 new 一个 `BitmapImage` 会产生 GC 压力，但帧已限频（见第五节）且 `BitmapImage` 会被 UI 刷新后尽快回收，实验场景（单路、限频 ~15–20fps）可接受。若后续有性能问题，可改用可写回的 `WriteableBitmap` 复用缓冲——本次不做。

### `LiveCaptureService` 的装配与注入

`LiveCaptureService` 在 UI 层创建（它要引用 `NodeEditorViewModel` 和 WPF）。它既实现 `ILiveFrameSink`（对插件暴露），又实现采集生命周期（对 `MainViewModel`/`App` 暴露 `StopAll()`）。装配链：

- `MainViewModel` 构造时创建 `LiveCaptureService(Editor, onCapturingChanged, appendLog)` 并持有引用（供 `StopCommand`/关闭时 `StopAll()`）。其中 `onCapturingChanged = capturing => StatusText = capturing ? "实时采集中" : "已停止"`；`appendLog = (level,msg) => Logs.Add(new LogEntry(Now(),"2d_camera",level,msg))`（见第三节「后台线程写 Logs 的封送」）。
- `NodeEditorViewModel.ExecuteAsync` 构造 `UiContext` 时，把 `_liveFrameSink` 作为**第 4 个构造入参**传入（见下「UiContext 构造签名定稿」）。为此 `NodeEditorViewModel` 需要一个字段 `private ILiveFrameSink? _liveFrameSink;` 与 `public void AttachLiveFrameSink(ILiveFrameSink sink) => _liveFrameSink = sink;`，由 `MainViewModel` 在创建 `LiveCaptureService` 后回设 `Editor.AttachLiveFrameSink(service)`。
- 采集节点在 `ExecuteAsync` 里 `ctx.LiveFrameSink?.StartCapture(CameraIndex)`（**既不传 nodeId、也不传 logger**——方案 Y，签名闭合）。节点无须从 `ctx` 取任何 logger，这正是方案 Y 相对 round 1 的闭合点。

#### UiContext 构造签名定稿（更正 Finding 1）

源码里 `UiContext` 是在 `ExecuteAsync` 的拓扑循环里以 `new UiContext(node, store, log)` 构造的（`private sealed class UiContext(NodeModel node, Dictionary<PortId, object?> store, Action<string, string> log) : INodeExecutionContext`）。方案 Y 下改造**最小**：只加一个 `ILiveFrameSink?` 入参，**不**需要在 `UiContext` 内创建、也不需要任何对象长期持有 `MarshaledCaptureLogger`（round 1 评审 Finding 1 质疑的「谁持有 logger 活过 ExecuteAsync 返回」问题随方案 Y 直接消失——logger 归 `LiveCaptureService` 持有）。定稿：

```csharp
// NodeEditorViewModel 字段
private ILiveFrameSink? _liveFrameSink;
public void AttachLiveFrameSink(ILiveFrameSink sink) => _liveFrameSink = sink;

// ExecuteAsync 循环内：把 sink 透传给 ctx（第 4 入参）
var ctx = new UiContext(node, store, log, _liveFrameSink);

// 嵌套类：主构造参数加第 4 个 liveFrameSink
private sealed class UiContext(
    NodeModel node,
    Dictionary<PortId, object?> store,
    Action<string, string> log,
    ILiveFrameSink? liveFrameSink) : INodeExecutionContext
{
    public ILiveFrameSink? LiveFrameSink => liveFrameSink;
    // …现有成员（GetInput/SetOutput/Log*/Progress）完全不变…
}
```

节点通过 `ctx.LiveFrameSink?.StartCapture(CameraIndex)` 调用。`UiContext` **不再**承担任何 logger 构造/封送职责，封送全部在 `LiveCaptureService` 内部完成（见第三节「后台线程写 Logs 的封送」）。

---

## 四、设备索引参数

节点上按现有 `[NodeParameter]` 惯例声明：

```csharp
/// <summary>本地摄像头设备索引（默认 0 为系统默认摄像头）。</summary>
[NodeParameter] public int CameraIndex { get; set; } = 0;
```

属性面板已能反射编辑 int（`ParameterViewModel.Text` 走 `Convert.ChangeType`），无需改属性面板。

**校验落点（round 1 Finding 5，已采纳并保持）**：现有执行引擎 `NodeEditorViewModel.ExecuteAsync` 的拓扑循环**从不调用 `node.Instance.Validate()`**（`NodeBase.Validate()` 的「执行前由引擎调用」注释与实际引擎行为不符）。因此若把索引校验只放进 `Validate()`，运行时形同虚设——用户填 `-1` 也会照常进入采集流程。采用的方案：在 `Camera2DConnectNode.ExecuteAsync` **开头自行校验**：

```csharp
if (CameraIndex < 0)
{
    ctx.LogError("摄像头索引非法（需 >= 0）");
    return Task.CompletedTask;   // 不启动采集，优雅返回
}
```

`Validate()` 仍保留（返回 `CameraIndex >= 0` 的 `ValidationResult`），但**注明「当前引擎未调用，仅用于契约与单元测试」**，不作为运行时校验依赖。不在本算子范围内改动引擎去统一调用 `Validate()`（那会影响所有节点、需单独回归评估）。`VideoCapture` 打不开（设备不存在/被占用）的真实失败仍在运行时按第六节处理。

---

## 五、帧率控制（限频/丢帧），Freeze + Dispatcher

**两处节流的分工（更正 Finding 8）**：采集侧 `Task.Delay` 与 UI 侧时间戳丢帧是**两道独立且互补**的闸，不是冗余：

- **采集侧节流（第一道，防后台 CPU 满载）**：后台循环按目标间隔读帧，目标 ~15 fps（`targetFps` 作为 `RunAsync` 参数传入，当前实现传 15，便于日后调整），循环末尾 `await Task.Delay(targetIntervalMs, ct)`。它的职责是**别让后台线程以摄像头原生最高帧率全速 `Read`+`ImEncode`**，把 CPU 压满——这是「源头限速」。
- **UI 侧丢帧（第二道，防 Dispatcher 积压的兜底闸）**：`LiveCaptureService.PushFrame` 维护「UI 上一次实际更新的时间戳」，若距上次更新不足最小间隔则**直接丢弃该帧不解码不封送**。它的职责是防「突发/UI 线程卡顿时 `InvokeAsync` 在 Dispatcher 队列里堆积」。为避免与采集侧节流**互相误伤导致实际帧率腰斩**，约定 **UI 侧阈值略宽于采集间隔**：采集侧 15fps（≈66ms/帧），UI 侧阈值取 ~50ms（≈20fps 上限），即 UI 阈值比采集间隔更短/更宽松，正常情况下几乎不触发（仅在突发积压时作为兜底才丢帧），不会把稳定的 15fps 误削成更低。
- **每帧 `Freeze()`**：解码走 `ImageHelper.BytesToBitmap`，它内部已 `img.Freeze()`。冻结后的 `BitmapImage` 可安全从后台线程传入 `Dispatcher.InvokeAsync` 闭包，在 UI 线程赋给 `ImageOutput`，不触发跨线程访问异常。
- **封送用 `InvokeAsync` 不用 `Invoke`**：避免后台采集线程被 UI 线程卡顿反压（`InvokeAsync` 不阻塞后台线程）。

---

## 六、错误处理（逐操作、可恢复性、日志、不空吞）

下表中 `log(...)` 指 `LocalCameraCaptureLoop.RunAsync` 收到的 `Action<string,string> log` 委托（由 `LiveCaptureService` 传入、封送安全，见第三节方案 Y）；循环**不自行停止会话/改服务状态**，致命时只 `return`/抛出，收尾统一由 `LiveCaptureService.OnLoopEnded` 处理（更正 Finding 4）。

| 操作 | 失败条件 | 可恢复性 | 调用方收到什么 | 日志 |
|---|---|---|---|---|
| `VideoCapture.Open(index)` | 无此设备 / 设备被占用 / 驱动失败（`cap.IsOpened() == false`） | 致命于本次采集（无法开始） | 循环**不调 `onOpened`**、直接 `return`（走 `finally` 释放）；节点 `ExecuteAsync` 已返回不受影响；`OnLoopEnded` 清登记、回送 `false`，状态栏不进入「实时采集中」；2D 视图保持「无图像输出」 | `log("error", $"打不开摄像头(index={i})：设备不存在或被占用")`，优雅结束，不抛、不崩 |
| 设备打开成功 | —（正常） | — | `cap.IsOpened()==true` 后**立即调一次 `onOpened()`**（见第七节 2 的 `RunAsync` 签名）；`LiveCaptureService` 据此回送 `onCapturingChanged(true)`（经封送） | `log("info", "摄像头已打开，开始采集")` |
| 单次 `cap.Read(mat)` | 偶发读帧失败 / 空帧（`mat.Empty()`） | 可恢复 | 跳过该帧，继续下一轮；连续 N 次（如 30 次）失败则**循环正常 `return`**（不自行「停止会话」，见 Finding 4），由 `OnLoopEnded` 统一清登记 + 回送 `false` | 首次 `log("warning", …)`；连续失败到阈值 `log("error", "连续读帧失败，结束采集")` |
| `Cv2.ImEncode` | 编码异常 | 可恢复 | 跳过该帧继续 | `log("warning", …)`（限频，避免刷屏） |
| 采集循环未捕获异常 | 任意 `Exception` | 致命于本次采集 | `try/catch` 包住整个循环，`catch` 记 `log("error", …)` 后让循环结束，`finally` 释放设备；`OnLoopEnded` 从 `_loop` 的完成状态感知并统一收尾；绝不让后台任务异常逃逸成 `UnobservedTaskException`（循环内 `catch` 已兜住，`ContinueWith` 续延亦观察任务结果） | `log("error", $"采集循环异常：{ex.Message}")` + `CrashLogger.Write(ex)` |
| `StartCapture` 时已有会话 | 正常（重复运行） | — | 先取消旧会话、异步衔接 `await oldLoop` 后再开新会话（不阻塞 UI，见第二节 Finding 5） | `log("info", "已停止上一路采集，重新开始")` |
| 取消（Stop / 关闭应用） | `OperationCanceledException` / `ct.IsCancellationRequested` | 正常终止 | 循环退出，`finally` 释放设备；`OnLoopEnded` 清登记 + 回送 `false` | `log("info", "采集已停止，摄像头已释放")` |

原则（遵循编码规范）：采集相关失败一律**不抛异常中断**（节点 `ExecuteAsync` 早已返回，抛了也没人接），而是记录日志并优雅降级/结束；**不得空吞异常**，每个 `catch` 都写日志；不可恢复时确保 `finally` 释放设备。`OpenCvSharp` 的 `Cv2`/`VideoCapture` 调用用 `try/catch`，不裸调。循环结束（无论何因）到服务状态复位的收尾**只在 `OnLoopEnded` 一处**，保证状态一致（Finding 4）。

---

## 七、预期改动文件清单（每个文件改什么）

### 新增

1. **`src/Sz3D.Plugins.Cameras/Local2D/Camera2DConnectNode.cs`**（新建）
   - `[NodeType(Category="相机 SDK", Name="2D 相机连接", Description="连接本地摄像头，实时视频显示到 2D 视图（OpenCvSharp4）")]`
   - `public sealed class Camera2DConnectNode : NodeBase`
   - `[NodeParameter] public int CameraIndex { get; set; } = 0;`
   - `InputPorts => []`；`OutputPorts => []`（实时帧走旁路 `ILiveFrameSink`，不走端口数据流；也可选保留一个 `byte[]` 输出端口留作未来下游接帧，本次不加以免 `ExtractOutputs` 抢显示——**决定：不加输出端口**）
   - `Validate()`：`CameraIndex >= 0`。
   - `ExecuteAsync`：先自行校验 `CameraIndex < 0 → LogError 返回`（见第四节，引擎不调 `Validate()`），再 `ctx.LiveFrameSink?.StartCapture(CameraIndex)`（**不传 nodeId、不传 logger**——方案 Y，签名闭合，见第三节 Finding 1/2）然后立即返回。若 `ctx.LiveFrameSink is null`，`ctx.LogWarning("当前环境不支持实时采集")` 并返回（不崩）。
   - 注意：节点自身**不持有** `VideoCapture`（设备与循环归 `LiveCaptureService`），保证「重复运行不叠加」由服务集中管控。

2. **`src/Sz3D.Plugins.Cameras/Local2D/LocalCameraCaptureLoop.cs`**（新建，可选拆分）
   - 纯 OpenCvSharp 采集循环，签名定稿（含 `onOpened` 回调，更正 Finding 3；logger 收敛为 `Action<string,string>`，更正 Finding 2/7）：

     ```csharp
     static async Task RunAsync(
         int index,
         Action onOpened,               // IsOpened()==true 后立即调一次；服务据此回送「实时采集中」
         Action<byte[]> onFrame,        // 每成功读到并编码一帧回调一次（byte[] = JPEG）
         Action<string, string> log,    // (level, message)，由服务封送后写 Logs
         int targetFps,
         CancellationToken ct);
     ```

   - 封装 `using var cap = new VideoCapture(index)`、`IsOpened` 判定（成功后 `onOpened()`）、`Read`/`ImEncode`/节流/`try-catch-finally` 释放。**不自行停止会话、不碰服务状态**——致命时 `return`（见第六节、Finding 4）。
   - 放在插件层，**不引用任何 WPF 类型**，也**不**依赖 `ICaptureLogger` 接口（只用 `Action<string,string>` 委托）。`LiveCaptureService` 调它并提供 `onOpened`/`onFrame`/`log`/`ct`。
   - （若不单独拆文件，这段逻辑可内联进 `LiveCaptureService`，但那样会把 OpenCvSharp 依赖拉进 WPF 工程——见下「依赖归属」决定，故**倾向独立放插件层**。）

### 注册机制（更正 Finding 2）

2b. **无需改 `CameraPlugin.cs` 即可让节点出现在算子列表。** 左侧算子列表由 `NodeLibrary.ScanPlugins()`（`src/Sz3D.Presentation.WPF/Services/NodeLibrary.cs`）驱动，它**仅靠反射带 `[NodeType]` 特性的 `NodeBase` 子类**来发现算子，**完全不消费 `INodePlugin.NodeTypes` 列表**（全仓没有任何代码用 `CameraPlugin.NodeTypes` 填充 `NodeLibrary`）。因此：
   - 真正「触发注册」的就是在 `Camera2DConnectNode` 上标注 `[NodeType(Category="相机 SDK", Name="2D 相机连接", Description=…)]`——这一步做了，节点就会出现在左侧列表、可拖到画布。
   - `NodeLibrary` 计算的运行时 TypeId 为 `$"{asm.GetName().Name}:{type.Name}"`，即 **`"Sz3D.Plugins.Cameras:Camera2DConnectNode"`**（程序集名 + 类型名），**不是**此前设计误写的 `"{PluginId}:Camera2DConnect"`。`.rvsp` 的持久化与加载（`NodeEditorViewModel.LoadProjectFile` 用 `NodeLibrary.Operators.ToDictionary(o => o.TypeId)` 匹配）都走这个程序集名 TypeId。
   - 可选：为与现有 `Percipio3DCameraNode` 等在 `CameraPlugin.NodeTypes` 的登记风格保持一致，也可在 `NodeTypes` 里补一条，但**须明确这对左侧列表无实际作用**（仅为将来 `PluginLoader` 对齐），不是出现在列表的前提——避免误导实现者以为不加就看不到节点。本次**不强制**加这条。

### 新增（契约层）

3. **`src/Sz3D.Core.Infrastructure/Contracts/ILiveFrameSink.cs`**（新建）
   - **只含 `ILiveFrameSink`**（`void StartCapture(int cameraIndex)`）。XML 文档注释齐全。**不含 `ICaptureLogger`**（方案 Y 下 logger 不跨层，见第三节 Finding 7；采集循环的日志走 `Action<string,string>` 委托，不需要契约层接口）。

### 修改

4. **`src/Sz3D.Core.Infrastructure/Contracts/INodeExecutionContext.cs`**
   - 接口**只新增** `ILiveFrameSink? LiveFrameSink { get; }`（可空，默认实现返回 null 的负担留给实现方；接口不提供默认实现以保持简单）。**不新增** `CaptureLogger` 成员（方案 Y）。

5. **`src/Sz3D.Presentation.WPF/Services/LiveCaptureService.cs`**（新建，UI 层服务）
   - 实现 `ILiveFrameSink`，签名为 `void StartCapture(int cameraIndex)`（无 nodeId、无 logger；方案 Y）。
   - 字段：`NodeEditorViewModel _editor`、回送状态委托 `Action<bool> _onCapturingChanged`（见 Finding 6）、写日志委托 `Action<string,string> _appendLog`（`MainViewModel` 注入，用于封送后写 `Logs`，见第三节 Finding 7）、`CancellationTokenSource? _cts`、`Task? _loop`、`object _gate`（lock）、`long _lastUiUpdateTicks`（限频）。`VideoCapture` 由 `LocalCameraCaptureLoop` 内用 `using` 持有，服务不直接持设备、不直接 `using OpenCvSharp`。
   - `public bool IsCapturing { get; }`：在 `lock (_gate)` 内返回「`_loop != null && !_loop.IsCompleted`」（或「有活动会话登记」）。作为状态栏文本的**单一数据源**（见 Finding 6）。
   - 内部封送日志方法 `LogMarshaled(level, msg)`：`Application.Current?.Dispatcher.InvokeAsync(() => _appendLog(level, msg))`；传给 `RunAsync` 的 `log` 委托即 `(l,m) => LogMarshaled(l,m)`（见第三节 Finding 7）。
   - `StartCapture(int index)`：加锁 → 若已有活动会话，取消旧 `_cts` 并以**异步衔接**（`await oldLoop` 后再启动，不在 UI 线程 `Wait`，见 Finding 5）→ new `_cts` → `_loop = LocalCameraCaptureLoop.RunAsync(index, onOpened: () => Marshal(() => _onCapturingChanged(true)), onFrame: PushFrame, log: (l, m) => LogMarshaled(l, m), targetFps:15, _cts.Token)` → 挂续延 `_loop.ContinueWith(OnLoopEnded)`（统一收尾，见 Finding 4）。`onOpened` 的回送经 `Dispatcher.InvokeAsync` 封送（见 Finding 3）。
   - `OnLoopEnded(Task t)`：加锁 → 若 `t == _loop`（仍是当前会话）→ 清空 `_cts`/`_loop` 登记 → 封送回送 `_onCapturingChanged(false)`。无论循环因取消/读帧失败阈值/异常结束，均在此一处复位（Finding 4）。
   - `PushFrame(byte[])`（作为 `onFrame` 回调，在后台线程被调用）：限频判断（见第五节）→ `ImageHelper.BytesToBitmap`（返回 `BitmapImage?`）→ **判空丢弃**（`if (bmp is null) { LogMarshaled("warning", "帧解码失败，已丢弃"); return; }`，见 Finding 4/round 1 Finding 4）→ `Application.Current?.Dispatcher.InvokeAsync(() => _editor.PushLiveFrame(bmp))`。
   - `StopAll()`：加锁 → 取出并清空 `_cts`/`_loop` 登记（`IsCapturing` 当即变 false）→ `_cts?.Cancel()` → **不在 UI 线程 `Wait`**（设备释放由循环 `finally` 保证、状态复位由 `OnLoopEnded` 保证；见 Finding 5）→ 封送回送 `_onCapturingChanged(false)`。可重入（无会话时空操作）。
   - 构造：`LiveCaptureService(NodeEditorViewModel editor, Action<bool> onCapturingChanged, Action<string,string> appendLog)`，由 `MainViewModel` 装配。封送委托（`Marshal`）默认走 `Application.Current.Dispatcher.InvokeAsync`，可注入同步版供测试（见第九节）。

6. **`src/Sz3D.Presentation.WPF/ViewModels/NodeEditorViewModel.cs`**
   - 新增字段 `private ILiveFrameSink? _liveFrameSink;` 与 `public void AttachLiveFrameSink(ILiveFrameSink sink) => _liveFrameSink = sink;`。
   - 新增 `public void PushLiveFrame(BitmapImage frame)`（见第三节）。
   - `UiContext` 主构造参数**加第 4 个** `ILiveFrameSink? liveFrameSink`，实现 `INodeExecutionContext.LiveFrameSink => liveFrameSink`；`ExecuteAsync` 循环内改为 `new UiContext(node, store, log, _liveFrameSink)`（见第三节「UiContext 构造签名定稿」）。`UiContext` **不再**创建或持有任何 logger 对象（方案 Y；round 1 的 `MarshaledCaptureLogger` 取消）。
   - `Clear()` 已有把 `ImageOutput=null`——与实时帧无直接冲突，但新建/加载项目时应确保已 `StopAll()`（由 `MainViewModel.NewProject/LoadProject` 调一次，见下，防止旧采集继续往 2D 推帧）。

7. **`src/Sz3D.Presentation.WPF/ViewModels/MainViewModel.cs`**
   - 构造函数创建 `_liveCapture = new LiveCaptureService(Editor, capturing => StatusText = capturing ? "实时采集中" : "已停止", (level,msg) => Logs.Add(new LogEntry(Now(),"2d_camera",level,msg)))` 并 `Editor.AttachLiveFrameSink(_liveCapture)`。回送委托即 Finding 6 的「迟到场景」状态呈现通道（由 `LiveCaptureService` 经 UI 封送调用）；`appendLog` 委托即第三节 Finding 7 的封送写日志目标。
   - `StopCommand` 改为：`_liveCapture.StopAll(); StatusText = "已停止";`（`StopAll` 非阻塞、即时复位 `IsCapturing`，见 Finding 5）。
   - 新增 `public void ReleaseLiveResources() => _liveCapture.StopAll();`（供 `MainWindow.Closing` 调用，见第 8 项）。
   - `NewProject()`/`LoadProject()` 开头调用 `_liveCapture.StopAll()`（避免切项目后旧采集继续推帧到 2D）。
   - `RunGraphAsync` 末尾（更正 Finding 6）：把现状无条件 `StatusText="已停止"` 改为 `StatusText = _liveCapture.IsCapturing ? "实时采集中" : "已停止";`（单一数据源判定，不依赖消息队列顺序）。`RunCommand`/`RunOnceCommand` 主体不变——启动采集由节点在 `ExecuteAsync` 里触发；二者都指向同一 `RunGraphAsync`，状态语义由上述单一数据源 + 迟到回送统一处理，不区分 Run/RunOnce。

8. **`src/Sz3D.Presentation.WPF/MainWindow.xaml.cs`**（更正 Finding 3，不改 `App.xaml.cs`）
   - `MainViewModel` 由 `MainWindow` 自己 `new` 并作为 `DataContext`（字段 `_viewModel`），`App` 无其引用、无 DI 容器，故不在 `App.OnExit` 释放。
   - 在 `MainWindow` 已有的 `Closing += (_, _) => SaveLayout();` 钩子里**追加** `_viewModel.ReleaseLiveResources()`（改为 `Closing += (_, _) => { SaveLayout(); _viewModel.ReleaseLiveResources(); };` 或在同一处理方法内先保存布局再释放采集资源），确保进程退出前摄像头被释放。`_viewModel` 在此现成可取，无需脆弱转型。

9. **`src/Sz3D.Plugins.Cameras/Sz3D.Plugins.Cameras.csproj`**（当前无任何 `PackageReference`）
   - 新增 `PackageReference`：`OpenCvSharp4` 与 `OpenCvSharp4.runtime.win`，**两包取同一系列的同一精确版本号**（不用占位 `x`、不用开区间）。实现时锁定一个当下真实存在的同系列稳定版本（例如同为 `4.10.0.20240616`，以 NuGet 上两包实际共同存在的版本为准），并在 csproj 里写死该精确版本、在提交说明里记录所锁版本。
   - 采集逻辑（`LocalCameraCaptureLoop` + 节点）在此工程内，OpenCvSharp 依赖只落在插件层。

### 依赖归属决定

OpenCvSharp 依赖**只加到 `Sz3D.Plugins.Cameras`**，不加到 `Sz3D.Presentation.WPF`。这样 WPF 工程保持无 OpenCvSharp 直接依赖，符合「采集/设备代码放插件层」。因 WPF 工程 `ProjectReference` 了 `Sz3D.Plugins.Cameras`，`OpenCvSharp4.runtime.win` 的原生运行时资产（`runtimes/win-x64/native/*.dll`，如 `OpenCvSharpExtern.dll` 及其依赖）**预期**随生成流入 WPF 工程输出目录、运行期可用。此为常规 SDK 工程的 build 资产传递行为，但**实现后须实测确认**原生 DLL 确实落到 `Sz3D.Presentation.WPF`/`RVS.App` 的输出目录（否则运行时 `VideoCapture` 会因找不到原生 extern DLL 抛 `DllNotFoundException`）；若未传递，则在 WPF 工程显式加 `OpenCvSharp4.runtime.win` 的 `PackageReference` 或用 `<Content>`/运行时资产设置强制复制。`LiveCaptureService`（UI 层）通过 `LocalCameraCaptureLoop`（插件层）间接使用 OpenCvSharp，自己不直接 `using OpenCvSharp`——保持 UI 层对采集库零直接引用。

---

## 八、帧通道「具体连接方式」小结（端到端一条线）

```
[运行] → NodeEditorViewModel.ExecuteAsync → Camera2DConnectNode.ExecuteAsync(ctx, ct)
      → (校验 CameraIndex>=0) → ctx.LiveFrameSink.StartCapture(CameraIndex)   // 无 nodeId/无 logger(方案Y), 立即返回
                                   │
                    LiveCaptureService.StartCapture (UI层, 加锁, 异步衔接停旧会话)
                                   │  启动后台任务 + 挂 ContinueWith(OnLoopEnded) 统一收尾
                    LocalCameraCaptureLoop.RunAsync(index, onOpened, onFrame=PushFrame, log, fps=15, ct)   // 插件层, OpenCvSharp
                                   │  IsOpened()==true → onOpened() → 回送 onCapturingChanged(true)(封送)→状态「实时采集中」
                                   │  while(!ct): cap.Read(mat) → Cv2.ImEncode(".jpg") → onFrame(byte[])
                                   ▼
          LiveCaptureService.PushFrame(byte[])  // 限频丢帧
                                   │  ImageHelper.BytesToBitmap(bytes) → BitmapImage?（null 则丢弃该帧）
                                   │  非空 → 已 Freeze 的 BitmapImage
                                   │  Application.Current?.Dispatcher.InvokeAsync(...)
                                   ▼
          NodeEditorViewModel.PushLiveFrame(bmp) → ImageOutput = bmp; OnPropertyChanged(HasImageOutput)
                                   ▼
          MainWindow.xaml  <Image Source="{Binding Editor.ImageOutput}"/>  实时刷新
```

停止/释放挂钩位置：
- 「停止」按钮 → `MainViewModel.StopCommand` → `LiveCaptureService.StopAll()`（非阻塞，即时复位 `IsCapturing`，见 Finding 5）。
- 关闭应用 → `MainWindow.Closing`（既有钩子内追加）→ `MainViewModel.ReleaseLiveResources()` → `StopAll()`（不走 `App.OnExit`，App 拿不到 VM，见 round 1 Finding 3）。
- 新建/加载项目 → `MainViewModel.NewProject/LoadProject` 开头 → `StopAll()`。
- 重复运行 → `LiveCaptureService.StartCapture` 入口先取消旧会话并**异步衔接**（不阻塞 UI，见 Finding 5），天然不叠加。
- 循环结束到服务状态复位的收尾 → `LiveCaptureService.OnLoopEnded`（`_loop.ContinueWith`）**唯一**处理，含取消/读帧失败阈值/异常各路径（见 Finding 4）。
- 设备 `Release/Dispose` 的真正发生点 → `LocalCameraCaptureLoop.RunAsync` 的 `finally`（`using var cap`）。

---

## 九、可测试性

- **单元测试（纯逻辑，可测）**：
  - `Camera2DConnectNode.Validate()`：`CameraIndex` 边界（负数失败、0/正数成功）——测方法本身；注意引擎运行时不调用它（见 Finding 5），运行时校验由 `ExecuteAsync` 开头承担。
  - `Camera2DConnectNode.ExecuteAsync`：用 Moq 造 `INodeExecutionContext`，验证 `CameraIndex>=0` 时调用了 `LiveFrameSink.StartCapture(0)`（**单参，无 nodeId、无 logger**——方案 Y）且方法快速返回（不阻塞）；`CameraIndex<0` 时走 `LogError` 且不调 `StartCapture`；`LiveFrameSink` 为 null 时走 `LogWarning` 分支不抛。
  - `LiveCaptureService` 的「重复 StartCapture 先停旧」「StopAll 可重入不报错」「`IsCapturing` 反映真实会话状态」逻辑：把采集循环抽象成可注入的委托（`Func<int, Action /*onOpened*/, Action<byte[]> /*onFrame*/, Action<string,string> /*log*/, int, CancellationToken, Task>`，与 `RunAsync` 定稿签名一致），测试注入一个假循环（调 `onOpened`、推几帧假 `byte[]` 后等待取消）。断言：重复 Start 不产生两个活动任务、Stop 后 `IsCapturing` 为 false、循环自然结束（模拟读帧失败阈值 `return`）后 `OnLoopEnded` 复位 `IsCapturing` 且回送 `onCapturingChanged(false)`（Finding 4）、`StopAll` 在**同步调用**下不阻塞/不死锁（Finding 5，用注入的同步封送委托验证不 `Wait`）。
  - `PushFrame` 限频：注入可控时钟或直接调两次间隔很短，断言第二次被丢弃（不触达 editor）。
  - 状态栏单一数据源（Finding 6）：构造 `LiveCaptureService` 使 `IsCapturing==true`，断言 `RunGraphAsync` 末尾逻辑据此置「实时采集中」；`IsCapturing==false` 时置「已停止」——该判定可抽成不依赖真实 `RunGraphAsync` 的纯函数/小方法以便单测。
- **集成测试（需真实摄像头/DX，标 `Category=Integration`，CI 默认不跑）**：真机打开 index 0、抓到非空帧、`ImageOutput` 被更新、Stop 后设备释放。无摄像头环境应断言走 `LogError` 优雅结束。
- **难测部分**：`Dispatcher.InvokeAsync`/`BitmapImage.Freeze` 依赖 WPF 运行时——按 `build-and-test` 指南用 WPF TestHost 或 `Dispatcher.Invoke` 包装；`LiveCaptureService` 的 Dispatcher 封送段**抽成可替换的 `Action<Action>` 封送委托**（默认 `Application.Current.Dispatcher.InvokeAsync`），测试注入同步执行版（`a => a()`），既避免依赖真实 Dispatcher，也让 `StopAll` 的非阻塞/无死锁语义（Finding 5）、`OnLoopEnded` 收尾（Finding 4）与状态回送（Finding 3/6）可在单测里确定性验证。

---

## 十、边界情形

- `Application.Current` 为 null（设计期/测试）：`PushFrame` 里对 `Application.Current?.Dispatcher` 判空，null 则跳过封送（或走注入的同步执行委托）。
- 用户快速连点「运行」多次：`StartCapture` 的 `lock` + 入口取消旧会话并异步衔接（Finding 5）保证始终最多一路采集，且 UI 线程不阻塞。
- 图里放了多个「2D 相机连接」节点：按「同一时刻单路」约定，后执行的节点 `StartCapture` 会停掉前一个的会话（后者赢）。日志提示「已停止上一路采集」。符合单摄像头实验预期；多路并行不在本次范围。
- 停止后再次运行：旧会话取消后设备在循环 `finally` 释放，`StartCapture` 重新 `new VideoCapture(index)` 正常重开；若旧设备尚未释放完，异步衔接（`await oldLoop`）确保新会话在旧设备释放后才打开，避免抢占。
- 循环因连续读帧失败自停（非用户点停止）：`OnLoopEnded` 复位 `IsCapturing` 并回送「已停止」，状态栏与「画面已停、设备已释放」一致（Finding 4），不会残留「实时采集中」。
- 摄像头被其它程序占用：`IsOpened()==false` → `LogError` 优雅结束，2D 视图维持「无图像输出」。

---

## 对设计要点的逐条落实核对

1. ExecuteAsync 不阻塞：方案 A，启动即返回 ✓（第一节）
2. 停止/关闭释放设备、重复运行不叠加：`LiveCaptureService` 集中管生命周期 + 入口先 StopAll + `finally` 释放 ✓（第二节）
3. 帧通道：扩展 `INodeExecutionContext` 加 `ILiveFrameSink`（`StartCapture(int)` 单参，方案 Y；帧以 `byte[]` 跨层），`LiveCaptureService` 负责解码/判空丢弃/Freeze/Dispatcher 封送/日志封送，`NodeEditorViewModel.PushLiveFrame(BitmapImage)` 保持 setter private、触发 `HasImageOutput` 通知；MVVM 分层守住（ViewModel 不引用 WPF 控件类型，采集在插件层）✓（第三节）
7. 状态栏单一数据源（`IsCapturing`）、`StopAll` 非阻塞无死锁、循环收尾统一于 `OnLoopEnded`、`onOpened` 回送通道 ✓（第一/二/六节）
4. `[NodeParameter] public int CameraIndex { get; set; } = 0;` ✓（第四节）
5. 每帧 Freeze + Dispatcher 回 UI + 限频/丢帧 ✓（第五节）
6. 打不开/占用 → LogError 优雅结束不崩不卡、不空吞 ✓（第六节）

不做的事核对：不改其它算子行为、不动拖拽/过滤/其它面板、非占位（真 OpenCvSharp 采集）、不引入 OpenCvSharp 之外的采集库 ✓。

---

## 十二、对设计评审（design-review）findings 的逐条回应

### Round 2 findings（本轮，依据 `design-review.json`/`design-review.md` round 2）

均已对照真实源码核实后处理。

- **Finding 1（HIGH，`UiContext` 如何拿 `LiveFrameSink`/`MarshaledCaptureLogger` 未定义、与构造签名冲突）——已采纳**。核实 `UiContext(node, store, log)` 现有构造。采用 Finding 2 方案 Y 后，`UiContext` 只需加第 4 入参 `ILiveFrameSink? liveFrameSink`，**无须**再创建或持有 `MarshaledCaptureLogger`（logger 归 `LiveCaptureService` 持有，评审质疑的「谁持有 logger 活过 ExecuteAsync 返回」随之消失）。第三节「UiContext 构造签名定稿」给出完整构造与字段定稿代码；第七节 6 同步。
- **Finding 2（HIGH，节点取 `ICaptureLogger` 来源断链）——已采纳，选定方案 Y**。`StartCapture` 签名收敛为 `void StartCapture(int cameraIndex)`，节点只传一个 `int`，实参在签名层面闭合；logger 职责完全移到 UI 侧 `LiveCaptureService`。理由与对方案 X 的取舍见第三节「日志职责归属」。第三节契约、第七节 1/3/5、第八节、第九节同步。
- **Finding 3（HIGH，「打开成功」回送缺物理通道）——已采纳**。给 `LocalCameraCaptureLoop.RunAsync` 增加 `Action onOpened` 回调，`IsOpened()==true` 后立即调一次；`LiveCaptureService` 传 `() => Marshal(() => _onCapturingChanged(true))`（经封送）。删除「循环够不着的『打开成功处触发』」旧措辞，统一第一/五/六节与第七节 2/5。签名定稿见第七节 2。
- **Finding 4（MEDIUM，循环自停与会话登记状态不一致）——已采纳**。`LocalCameraCaptureLoop` **不自行停止会话/改服务状态**，致命时只 `return`/抛出；`LiveCaptureService` 用 `_loop.ContinueWith(OnLoopEnded)` 在循环结束后**统一**清登记 + 回送 `onCapturingChanged(false)`，并用「任务身份比对」避免误清新会话。第二节、第六节表、第十节同步。
- **Finding 5（MEDIUM，UI 线程同步 `StopAll` 等待的死锁/超时语义未定义）——已采纳**。定稿 `StopAll()` 为**非阻塞**：锁内即时清登记（`IsCapturing` 立即为 false）+ `Cancel()`，**不在 UI 线程 `Wait`**；设备释放靠循环 `finally`、状态复位靠 `OnLoopEnded`；「停旧再开新」改用异步衔接（`await oldLoop`）。所有封送一律 `InvokeAsync`，收尾不 `Invoke`。第二节「停止」条目、第七节 5、第十节同步。
- **Finding 6（MEDIUM，状态栏竞态、「靠消息队列顺序兜底」不可靠）——已采纳，改为单一数据源**。`LiveCaptureService.IsCapturing` 作为权威事实源；`RunGraphAsync` 末尾改为 `StatusText = _liveCapture.IsCapturing ? "实时采集中" : "已停止"`；回送通道退为处理「打开成功迟到」场景。彻底不依赖 `InvokeAsync` 排队顺序。第一节「关于状态栏语义」、第七节 7 同步。
- **Finding 7（NIT，`ICaptureLogger`/`ILiveFrameSink` 放 Contracts 的必要性随方案变化）——已采纳**。方案 Y 下 `ICaptureLogger` 不跨层，**不进** `Sz3D.Core.Infrastructure/Contracts`；契约层只新增 `ILiveFrameSink`。采集循环的日志走 `Action<string,string>` 委托（插件层零 WPF、零接口依赖）。第三节「新增契约」、第七节 3/4 同步。
- **Finding 8（NIT，两处节流耦合/无分工说明）——已采纳**。第五节说明两道闸的分工（采集侧防 CPU 满载的源头限速；UI 侧防 Dispatcher 积压的兜底闸），并约定 UI 阈值略宽于采集间隔以免误削稳定帧率。

### Round 1 findings（上一轮，保留存档）

均已阅读相关源码核实后处理。

- **Finding 1（HIGH，节点拿不到 nodeId）——已采纳**。核实 `NodeBase` 无 `Id`、`UiContext` 不暴露 `Guid`。从 `ILiveFrameSink.StartCapture` 契约移除 `ownerNodeId`（round 2 进一步移除 logger 参数，最终 `StartCapture(int)`）；日志用固定标签「2D 相机连接」。
- **Finding 2（HIGH，注册机制与 TypeId 错误）——已采纳**。核实 `NodeLibrary.ScanPlugins` 仅反射 `[NodeType]`、不消费 `NodeTypes`，TypeId=`"Sz3D.Plugins.Cameras:Camera2DConnectNode"`。改写第七节 2b 为「只需加 `[NodeType]` 特性」，删除「必须在 `NodeTypes` 注册否则看不到」的错误因果，全文 TypeId 更正为程序集名形式（概述、第七节）。
- **Finding 3（HIGH，关闭释放落点）——已采纳**。核实 `MainViewModel` 由 `MainWindow new` 持有、`App` 无引用、已有 `Closing` 钩子。改为在 `MainWindow.Closing` 追加 `_viewModel.ReleaseLiveResources()`，不改 `App.xaml.cs`。第二节、第七节 8、第八节已同步。
- **Finding 4（MEDIUM，null 帧未处理）——已采纳**。核实 `BytesToBitmap` 返回 `BitmapImage?`。`PushFrame` 内判空丢弃（不封送、不改 `ImageOutput`），`PushLiveFrame` 参数保持非空 `BitmapImage`。第三节、第七节 5、第八节已同步。
- **Finding 5（MEDIUM，Validate 死代码）——已采纳**。核实执行引擎拓扑循环不调 `Validate()`。改为在 `ExecuteAsync` 开头自行校验 `CameraIndex<0 → LogError 返回`；`Validate()` 保留并注明引擎未调用。第四节、第七节 1、第九节已同步。
- **Finding 6（MEDIUM，状态栏语义矛盾）——已采纳**。round 1 用「`onCapturingChanged` 回送 + `InvokeAsync` 排队覆盖」；round 2 评审指出排队顺序不可靠，已升级为**单一数据源 `IsCapturing`** 方案（见上 round 2 Finding 6）。
- **Finding 7（MEDIUM，后台线程写 Logs 跨线程风险）——已采纳**。核实 `UiContext` 的 `log` 闭包直接 `Logs.Add` 无封送。必须 `Dispatcher.InvokeAsync` 后再写 `Logs`。round 2 方案 Y 把日志封送职责落到 `LiveCaptureService.LogMarshaled`（`Action<string,string>` 委托），取消了 round 1 的 `MarshaledCaptureLogger`/`ICaptureLogger` 跨层设计。
- **Finding 8（NIT，MVVM 论据措辞）——已采纳**。第三节 (c) 改为「ViewModel 不引用 WPF 控件类型（`System.Windows.Controls`）」，允许 `System.Windows`/`Media.Imaging`。落实核对第 3 条同步。
- **Finding 9（NIT，PushLiveFrame 类型不一致）——已采纳**。全文统一为 `PushLiveFrame(BitmapImage)`，删除 `BitmapSource` 措辞。第三节、落实核对第 3 条同步。
- **Finding 10（NIT，版本占位）——已采纳**。第七节 9 去掉 `4.10.0.xxxxx` 占位，改为「实现时锁定一个真实存在的同系列精确版本（两包一致）并记录」，并补充原生 DLL 落点「实现后须实测、未传递则在 WPF 工程显式引用/强制复制」的兜底。

