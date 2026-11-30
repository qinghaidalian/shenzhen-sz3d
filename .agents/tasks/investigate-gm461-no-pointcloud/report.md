# GM461-E1 实时点云流启动后立即结束调查报告

## 摘要结论

从当前源码可以确定：截图中的“外部点云流已开始”后马上出现“外部点云流已结束”，并不能说明 3D 渲染器把点云丢掉。`LivePointCloudService` 只有在相机节点的后台连续任务进入 `finally` 时才会收到结束调用；而当前采集任务在取消、异常或自然退出时都会进入该清理路径。若同时确实没有“收到帧”“发布点云成功”或 `FetchFrame`/连接错误，最可能的直接原因是相机节点会话在首个 `FetchFrame` 完成前就被取消了，或者运行的不是包含当前修复的二进制。

当前代码没有发现“图执行返回后自动停止相机”的路径：图执行开始时会停止旧会话，运行按钮本身只调用图执行；连续会话随后由节点自己的 `CancellationTokenSource` 持有。首次运行在没有点击“停止”、新建、加载、删除节点、关闭窗口或再次运行的前提下，不应自行结束。因而“立即结束”首先应通过结束日志中的 `原因=取消请求` 或 `原因=采集任务退出` 定性，而不能继续从 3D 视图或点云归一化逻辑猜测。

若用户运行的是当前工作树生成的 Release 输出，SDK 初始化、GM461-E1 的 IP 选择、组件配置、自由运行触发、`StartCapture`、帧归还和点云发布链路均有代码覆盖。此前的网络/SDK 探测只能证明相机 `169.254.5.85` 与电脑网卡 `169.254.59.136/16` 可发现且可达，不能证明 RVS 已取到真实帧。当前最需要补的证据是：实际启动的 exe/插件版本、`rvs_kernel` 中节点后台日志、结束原因和收到帧计数。

## 证据

### 1. 外部流“结束”发生在哪里，以及它说明什么

- `src/Sz3D.Plugins.Percipio/Nodes/PercipioCameraNode.cs:353-363`：`ExecuteAsync` 发现 `Trigger` 未连接后调用 `StartContinuousCaptureAsync`，该方法启动后台任务后立即返回。未连接 Trigger 本身不是“一帧后退出”的语义。
- `src/Sz3D.Plugins.Percipio/Nodes/PercipioCameraNode.cs:371-423`：节点先调用 `BeginExternalPointCloudStream()`，然后用独立的 `sessionCts.Token` 调度 `RunContinuousCaptureAsync`。这解释了为什么图节点可以完成而 `3d_camera` 仍显示流已开始。
- `src/Sz3D.Plugins.Percipio/Nodes/PercipioCameraNode.cs:430-488`：后台任务循环执行 `CaptureFrameAsync`。只有取消、外层异常或任务退出时才进入 `finally`；`finally` 调用 `publisher.EndExternalPointCloudStream()`，随后记录 `Percipio 连续采集结束，原因=...，共收到 ... 帧`。因此“开始/结束”两条 `3d_camera` 日志只证明 publisher 生命周期走过了清理点，不证明收到过帧。
- `src/Sz3D.Presentation.WPF/Services/LivePointCloudService.cs:111-170`：`BeginExternalPointCloudStream` 记录开始，`EndExternalPointCloudStream` 记录结束；`PublishExternalPointCloud` 只有被调用并通过会话校验后才记录“首帧相机点云”。如果确实没有首帧日志，故障点在首帧之前，或者相机节点日志没有被查看到。
- `src/Sz3D.Plugins.Percipio/Nodes/PercipioCameraNode.cs:494-570`：连接、取帧调用异常、`FetchFrame` 失败、空帧以及帧处理异常都有日志，并且失败后断开以便下轮重连；当前实现不存在“超时无日志后直接结束”的正常分支。成功帧会在 `:623` 发布，在 `:664` 附近增加帧计数并记录“收到帧”。

**判断：** 如果 `rvs_kernel` 中最后一条节点结束日志是 `原因=取消请求，共收到 0 帧`，根因是首帧前的外部停止/重运行/节点释放；如果是 `原因=采集任务退出` 或有“连续采集任务异常”，则是运行时异常；如果任务仍在运行但只有 `FetchFrame 超时`，则是相机没有输出帧。三种情况必须用该日志区分。

### 2. 当前运行按钮和取消路径没有自动结束首个连续会话

- `src/Sz3D.Presentation.WPF/ViewModels/MainViewModel.cs:130-136`：停止命令显式调用 `Editor.StopExecution()` 和两个实时服务的 `StopAll()`。
- `src/Sz3D.Presentation.WPF/ViewModels/NodeEditorViewModel.cs:148-156`：`StopExecution` 取消图执行令牌，并对所有实现 `IExecutionSessionController` 的节点调用 `RequestStop()`；Percipio 节点的 `RequestStop` 位于 `src/Sz3D.Plugins.Percipio/Nodes/PercipioCameraNode.cs:663-666`，它会取消节点拥有的 session CTS。
- `src/Sz3D.Presentation.WPF/ViewModels/NodeEditorViewModel.cs:632-668`：图执行开始时会调用一次 `StopExecution()`，之后按拓扑序调用节点；它没有在 `ExecuteAsync` 返回后调用实时服务的 `StopAll()`。`MainViewModel.RunGraphAsync` 在 `:260-280` 只等待图执行并刷新状态栏。
- 同一组清理路径还包括 `NodeEditorViewModel.DeleteNode`、`Clear`、`MainViewModel` 的新建/加载/关闭资源释放，以及再次运行时的旧会话停止。源码中未看到普通首次运行完成后自动请求停止的调用。

**因此：** 用户没有主动停止或触发这些生命周期操作时，当前源码不能解释“首个任务自然立即结束”。应优先确认是否发生了重复运行、Stop 命令、项目加载/新建、窗口关闭流程，或截图对应的是旧会话的结束日志。

### 3. SDK 连接和采集配置与 camport4 示例的对照

- `src/Sz3D.Plugins.Percipio/Nodes/PercipioCameraNode.cs:117-179`：`Connect()` 初始化 SDK，枚举网络接口，并按设备 IP 的前两个 IPv4 字节优先选网卡。给定相机 `169.254.5.85` 时会优先选 `169.254.59.136` 所在接口；随后通过 `OpenDeviceWithIP` 使用完整的 `169.254.5.85` 打开设备。
- `src/Sz3D.Plugins.Percipio/Nodes/PercipioCameraNode.cs:186-234`：读取可用/已启用组件，去掉 `DEVICE` 位，选择 SDK 报告的第一个有效深度图像模式，按实际存在且用户勾选的深度、彩色、红外组件启用，并设置自由运行模式。
- `src/Sz3D.Plugins.Percipio/Nodes/PercipioCameraNode.cs:246-261`：读取深度尺度和深度标定；尺度或标定读取失败会保留错误/告警状态，其中标定失败会使点云发布被禁用但不应让外部流无故结束；最后调用 `StartCapture()`，成功后才标记连接建立。
- `src/Sz3D.Plugins.Percipio/PercipioDevice.cs:262-335`：`StartCapture()` 取 SDK 所需 buffer size，分配并入队 3 个缓冲区，再调用 `TYStartCapture`；入队或启动失败返回带阶段和 SDK 状态的错误。
- `src/Sz3D.Plugins.Percipio/PercipioDevice.cs:340-369`：`FetchFrame()` 调用 `TYFetchFrame`，超时和非超时错误分别返回；帧释放时通过 `PercipioFrame` 归还 `frameData.userBuffer`。`src/Sz3D.Plugins.Percipio/Nodes/PercipioCameraNode.cs:646-659` 会检查归还结果并记录 `阶段=buffer.enqueue`。
- SDK 官方样例 `C:\Users\aisha\OneDrive\デスクトップ\3D视觉开发项目\图漾相机\camport4-main\sample\sample_v1\SimpleView_Point3D\main.cpp` 和 `SimpleView_FetchFrame\main.cpp` 的顺序是：选择深度模式、启用组件、读取尺度、分配/入队缓冲区、将 `TY_TRIGGER_PARAM_EX.mode` 设为 `TY_TRIGGER_MODE_OFF`、`TYStartCapture`、循环 `TYFetchFrame`、处理后 `TYEnqueueBuffer`。RVS 当前顺序与此一致。
- SDK 头文件 `C:\Users\aisha\OneDrive\デスクトップ\3D视觉开发项目\图漾相机\camport4-main\include\TYDefs.h:183-254, 807-1027` 显示 GM461-E1 使用的组件/特性值与当前声明一致，触发模式是 `int16_t`，扩展触发结构是 2 字节 mode 加 128 字节 union。RVS 的 `TY_TRIGGER_MODE : short` 在 `src/Sz3D.Plugins.Percipio/Native/TYEnums.cs:120`，`TY_TRIGGER_PARAM_EX` 在 `src/Sz3D.Plugins.Percipio/Native/TYStructs.cs:291-301` 使用 `Pack=1`，测试锁定大小 130 字节。

**判断：** 代码层面此前指出的组件、触发 ABI、默认深度模式和 buffer 归还问题已经有对应修复。若日志能到达“连接成功”和“StartCapture=OK”，触发配置或 StartCapture 失败就不是首要嫌疑；应转而看实际 `FetchFrame` 返回状态或会话取消。

### 4. 点云发布和 HelixToolkit 视图链路

- `src/Sz3D.Plugins.Percipio/Nodes/PercipioCameraNode.cs:585-630`：只有存在 publisher、启用深度、存在标定且帧包含有效深度图时才生成点云；映射成功后调用 `PublishExternalPointCloud` 并记录点数。
- `src/Sz3D.Presentation.WPF/MainWindow.xaml.cs:108-143`：窗口构造时先把 `UpdateLiveCloud` 注入 publisher，再将点云更新到长期持有的 `PointGeometry3D` 和 `CloudModel`。`MainWindow.xaml:340-355` 的“无点云输出”占位由 `Editor.HasLiveCloud` 或一次性 `HasCloudOutput` 控制。
- `src/Sz3D.Presentation.WPF/Services/PointCloudGeometryBuilder.cs:54-116`：当前实现会跳过 XYZ 中任意非有限值，全部无效时清空几何体并记录“点云不包含有限的 XYZ 坐标”。这已经覆盖了 SDK 将零深度映射为 NaN 的情况。

**判断：** 如果日志没有“发布点云成功”或 `3d_camera` 的“首帧相机点云”，尚未进入 renderer，不能把“无点云输出”归因于 HelixToolkit。只有确认已发布首帧后仍无画面，才应检查 `PointCloudGeometryBuilder` 告警、点数和 viewport。

### 5. 运行二进制和部署证据

本次只读检查得到以下文件事实：

- `src/Sz3D.Presentation.WPF/bin/Release/net10.0-windows/plugins/` 中存在 `Sz3D.Plugins.Percipio.dll`（60,416 字节，时间戳 2026-11-21 06:53:55）以及 `tycam.dll`、`tyimgproc.dll`、`opencv_world4100.dll`。
- `src/Sz3D.Presentation.WPF/bin/Debug/net10.0-windows/plugins/Sz3D.Plugins.Percipio.dll` 仍是 54,272 字节，时间戳 2026-11-17 06:24:14；Debug 目录同样有 SDK DLL，但该插件明显早于当前 Release 输出。
- 当前 Git HEAD 为 `049e8fc fix: surface Percipio frame buffer requeue failures`；`git status --short --branch` 显示跟踪源码没有修改，只有任务/审查文档等未跟踪项。没有修改网络配置或相机 IP。

**这是一个重要的现场风险：** 如果用户实际从旧 Debug exe 启动，截图看到的行为可能来自 11 月 17 日的旧插件，而不是当前包含连续会话、诊断和 buffer 归还修复的 Release 插件。仅凭源码测试通过不能排除运行版本不一致。

## 结论排序

1. **最可能：首帧前会话被取消或旧会话日志与当前运行混在一起。** 代码中“结束”在后台任务清理 `finally` 产生；结束原因和帧计数是直接判据。触发者应是 Stop/新建/加载/删除/关闭/重复运行，或运行时加载的旧插件行为。若结束原因为 `取消请求` 且帧数为 0，这一结论基本确定。
2. **次可能：RVS 实际启动了旧 Debug 输出。** 当前 Debug 插件与 Release 插件时间和大小不同，而用户之前只报告“构建通过”，没有提供实际启动 exe 和插件路径。先确认输出目录可快速排除这一类问题。
3. **若结束原因为 `采集任务退出` 或记录连续任务异常：** 这是后台任务运行时异常，应以那一条异常和 SDK 状态为准；当前代码设计了错误日志，但现场截图没有给出 `rvs_kernel` 频道内容。
4. **若任务没有结束而只是没有帧：** 再考虑 GM461-E1 设备触发状态、SDK `FetchFrame` 超时/无缓冲、组件模式或网络流量问题。当前 free-run/StartCapture 配置与 camport4 示例基本一致，不能从现有证据断言硬件已经出帧。
5. **最低可能：单纯 HelixToolkit/NaN 渲染故障。** 这只会发生在已经有“发布点云成功”和“首帧相机点云”日志之后；截图没有这些日志，证据不支持它是当前首要根因。

## 最小验证步骤（不修改源码、网络配置或相机 IP）

1. **固定运行版本。** 使用当前 SDK 根目录重新生成 Release 输出，然后直接启动 `src\\Sz3D.Presentation.WPF\\bin\\Release\\net10.0-windows\\Sz3D.Presentation.WPF.exe`，不要启动旧 Debug exe。构建命令按项目约定为：
   ```powershell
   dotnet build "d:\\kiro\\Sz3D\\Sz3D.sln" -c Release --no-restore -p:PercipioSdkPath="C:\\Users\\aisha\\OneDrive\\デスクトップ\\3D视觉开发项目\\图漾相机\\camport4-main"
   ```
   只确认输出目录中的插件 DLL 与上述 3 个 SDK DLL 同批生成；不要使用 `dotnet run` 启动 WPF。
2. **把图缩到最小。** 仅保留一个 Percipio Camera 节点，`DeviceIP=169.254.5.85`，启用深度，暂时关闭彩色和红外，`Trigger` 保持未连接；运行期间不点击停止、不新建/加载项目、不再次运行。这样只验证深度帧和点云，不引入额外算子或触发输入。
3. **同时观察两个日志频道至少几秒。** 预期顺序是：`rvs_kernel` 的“开始执行节点” → “Percipio 节点开始连续采集” → “正在连接” → “连接成功” → 组件配置中 `StartCapture=OK` → 重复“Percipio 收到帧”和“点云输入”/“发布点云成功” → `3d_camera` 的“首帧相机点云”。首帧日志出现后，3D 占位应隐藏。
4. **只点击停止来结束，并记录结束行。** 正常结束应是 `原因=取消请求` 且帧数大于 0；停止后应出现外部流结束、状态“已停止”，不再有新的发布日志。
5. **按结束证据分支处理，不要先改代码。**
   - `原因=取消请求，共收到 0 帧`：检查是否误触发 Stop/重复运行/项目生命周期调用；这证明不是点云渲染问题。
   - `原因=采集任务退出` 或“连续采集任务异常”：保存该异常全文和内部 SDK 状态；这才是代码异常路径。
   - “连接失败”：保存接口、组件、触发、图像模式或 `StartCapture` 的具体状态；确认 Release 插件及三份 SDK DLL来自同一构建输出。
   - “连接成功”后反复 `FetchFrame 超时`/`NO_BUFFER`：说明会话没有结束但硬件没有产生可取帧，下一步才比较 GM461-E1 的 free-run/触发状态，必要时用 SDK 现有 `SimpleView_FetchFrame.exe -ip 169.254.5.85 -color=off` 做独立硬件验证。
   - 有“收到帧”和“发布点云成功”但无画面：再查看 `PointCloudGeometryBuilder` 的有限坐标告警、点数及 `3d_camera` 首帧日志，最后才检查 HelixToolkit viewport。

## 当前调查边界

本次未启动 RVS、未运行 WPF server/进程、未执行 SDK 采集程序、未运行构建/测试，也未修改源代码、网络配置、相机 IP 或提交。已读取当前源码、camport4 `TYDefs.h`、官方 `SimpleView_Point3D`/`SimpleView_FetchFrame` 样例、现有测试和部署目录。此前报告的自动测试/构建结果被作为已有证据，不当作本次真实硬件帧验证；真实 GM461-E1 帧、标定映射和 HelixToolkit 画面仍待现场按上述步骤确认。
