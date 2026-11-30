# Implementation Plan

## 调查结论与选定方案

当前工作树已经包含上一轮连续采集生命周期修复：未连接 `Trigger` 时，`PercipioCameraNode.ExecuteAsync` 创建独立的 `_continuousCaptureTask`，`LivePointCloudService` 先登记外部流，`RequestStop`/`NodeEditorViewModel.StopExecution` 负责取消，任务 `finally` 释放相机并结束外部流。现有 `LivePointCloudService` 的停止、迟到帧丢弃和 `MainWindow.UpdateLiveCloud` 渲染链路不需要新增算子或改端口。

**选定的阻断根因（高置信度）是 WPF 日志回调的线程错误。** `PercipioCameraNode` 的后台连续任务在首个取帧、发布点云或失败重试后调用 `INodeExecutionContext.LogInfo/LogWarning/LogError`；`NodeEditorViewModel.UiContext` 当前直接调用 `MainViewModel` 注入的日志委托，而该委托向绑定 WPF 的 `ObservableCollection<LogEntry>` 写入。后台线程写入该集合会抛出跨线程异常，随后连续任务仍进入 `finally`，因此实机只看到“外部点云流已开始/已结束”，却看不到“收到帧”、发布点云或真实错误。现有 Percipio 测试使用线程安全风险较低的假上下文，没有覆盖 WPF `UiContext`，所以能全部通过而无法发现该问题。

保留并验证以下竞争假设，而不是把它们冒充为已确认根因：

- **节点会话被取消或重复运行收尾。** `RequestStop`、新一轮执行、清空/加载工程和窗口关闭都可能取消 `_continuousCaptureCts`；增加会话启动、取消来源、任务异常和最终帧计数日志，区分正常停止与异常结束。
- **SDK 配置或 native ABI 阻断采集。** camport4 的 `SimpleView_FetchFrame`/`SimpleView_Point3D` 先停用已有图像组件、选择深度默认图像模式、按 `TYHasFeature` 判断扩展触发参数，再分配/入队缓冲并 `TYStartCapture`；当前代码没有选择默认深度图像模式，且无条件设置扩展触发参数。按 SDK 语义补齐这两个步骤，并把接口、组件、触发、缓冲、StartCapture 和 FetchFrame 的失败阶段写入日志。
- **帧到点云或 UI renderer 阶段无输出。** 取帧后先记录 `validCount`、组件/深度可用性和尺寸，再区分标定失败、深度缓冲缺失、native 映射失败、发布成功和 renderer 收到首帧。现有非有限 XYZ 过滤和点云 renderer 保持不变。

实现不修改 `169.254.5.85`、网卡 `169.254.59.136/16`、任何网络配置、节点端口或点云匹配功能；默认行为仍是 Trigger 不连接时持续采集，停止仍为非阻塞请求并最终释放设备。

## 实施步骤

- [ ] 1. 修复 WPF 执行上下文的后台日志封送，阻止首帧/错误日志异常终止相机任务。
      修改 `NodeEditorViewModel.UiContext`，在创建上下文时捕获当前 UI `SynchronizationContext`，使 `LogInfo`、`LogWarning`、`LogError` 从后台线程通过 UI 上下文顺序投递；UI 线程调用仍同步执行，测试/无 UI 上下文时保留直接调用。日志投递不得改变节点执行输出、取消语义或阻塞相机取帧线程。这样 `MainViewModel` 对 `Logs` 的写入只发生在 WPF UI 线程，后台采集异常可以继续进入现有 `rvs_kernel` 日志。
      文件：`src/Sz3D.Presentation.WPF/ViewModels/NodeEditorViewModel.cs`
      验证：新增的后台日志回归测试和现有 WPF 测试通过；`dotnet build src\\Sz3D.Presentation.WPF\\Sz3D.Presentation.WPF.csproj -c Release --no-restore -p:PercipioSdkPath='C:\\Users\\aisha\\OneDrive\\デスクトップ\\3D视觉开发项目\\图漾相机\\camport4-main'` 成功。

- [ ] 2. 让 Percipio 连接/采集配置与 camport4 样例一致，并把每个阻断阶段变成可见错误。
      在 `PercipioDevice` 中增加默认深度图像模式选择所需的 enum-entry P/Invoke/结构声明，连接时在启用深度前选择 SDK 返回的第一个有效模式；把 `SetFreeRunMode` 改为先调用 `TYHasFeature`，仅在相机提供 `STRUCT_TRIGGER_PARAM_EX` 时写入 130-byte、`Pack=1` 的参数，不支持该特性的设备保持默认 free-run。保留现有组件清理，但记录 available/enabled/requested component bitmask，并检查曝光、增益、触发、深度尺度、标定、缓冲分配/入队、`TYStartCapture` 的结果；任何阻断错误返回包含阶段和 SDK 状态文本，非阻断设置失败只写 warning。
      在 `PercipioCameraNode.Connect`、`RunContinuousCaptureAsync` 和 `CaptureFrameAsync` 增加连接阶段、后台任务启动/取消/异常/最终原因、FetchFrame 超时与非超时错误、帧计数、`validCount`、深度图尺寸、点云映射失败原因、发布成功的明确日志。连接失败必须继续走现有 `Disconnect` 和短暂重试；取消只走正常收尾，不被记成 SDK 错误。不要让日志记录本身的异常破坏清理路径。
      文件：`src/Sz3D.Plugins.Percipio/Native/TYApi.cs`、`src/Sz3D.Plugins.Percipio/Native/TYStructs.cs`、`src/Sz3D.Plugins.Percipio/PercipioDevice.cs`、`src/Sz3D.Plugins.Percipio/Nodes/PercipioCameraNode.cs`、必要时 `src/Sz3D.Plugins.Percipio/PercipioFrame.cs`
      验证：`dotnet build src\\Sz3D.Plugins.Percipio\\Sz3D.Plugins.Percipio.csproj -c Release --no-restore -p:PercipioSdkPath='C:\\Users\\aisha\\OneDrive\\デスクトップ\\3D视觉开发项目\\图漾相机\\camport4-main'` 成功；输出目录仍包含 `tycam.dll`、`tyimgproc.dll`、`opencv_world4100.dll`，且现有触发 ABI 测试通过。

- [ ] 3. 补齐不依赖硬件的采集、取消、WPF 日志和外部点云生命周期测试。
      在 `PercipioCameraNodeTests` 保留现有 fake `Connect`/`FetchFrame`/mapper/publisher seam，并增加：执行返回后连续任务仍活跃、首帧发布后仍活跃、`RequestStop` 后只结束一次、连接/取帧失败会记录阶段并重试、空/无深度帧会给出明确日志；增加 `TY_IMAGE_DATA`/`TY_FRAME_DATA`/enum-entry 与 camport4 布局的托管 ABI 断言，不能把 fake 结果描述成硬件成功。在 `NodeEditorViewModelOutputTests` 增加一个从后台线程调用 `context.LogInfo` 的测试，用可控 `SynchronizationContext` 证明日志委托被封送而不会让执行任务 fault。扩展 `LivePointCloudServiceTests`（只在需要时）锁定正常 Begin/首帧/End、`StopAll` 后迟到帧丢弃、重复 End 不重复结束通知，确保新的诊断不改变现有外部流生命周期。
      文件：`tests/Sz3D.Plugins.Percipio.Tests/PercipioCameraNodeTests.cs`、`tests/Sz3D.Presentation.WPF.Tests/ViewModels/NodeEditorViewModelOutputTests.cs`、`tests/Sz3D.Presentation.WPF.Tests/Services/LivePointCloudServiceTests.cs`
      验证：`dotnet test tests\\Sz3D.Plugins.Percipio.Tests\\Sz3D.Plugins.Percipio.Tests.csproj -c Release --no-restore -p:PercipioSdkPath='C:\\Users\\aisha\\OneDrive\\デスクトップ\\3D视觉开发项目\\图漾相机\\camport4-main'` 和 `dotnet test tests\\Sz3D.Presentation.WPF.Tests\\Sz3D.Presentation.WPF.Tests.csproj -c Release --no-restore` 成功；新增测试必须覆盖“后台日志异常不会结束连续任务”和“停止后设备/外部流最终收尾”。

- [ ] 4. 构建部署并完成可执行的自动验证，随后记录真实硬件验收边界。
      先构建插件和 WPF 的 Debug 输出供用户启动，再以 Release 构建整个解决方案并运行所有测试。检查生成的 WPF `plugins` 目录中插件 DLL 与三个 Percipio native DLL 的时间/长度来自同一次构建，不修改已有网络配置。自动验证只能证明托管路径、日志封送、SDK ABI 声明和 fake seam；不能声称真实帧或 HelixToolkit 画面已验证。
      文件：不新增运行时配置；只验证上述源码和构建输出。
      验证：`dotnet build src\\Sz3D.Plugins.Percipio\\Sz3D.Plugins.Percipio.csproj -c Debug -p:PercipioSdkPath='C:\\Users\\aisha\\OneDrive\\デスクトップ\\3D视觉开发项目\\图漾相机\\camport4-main'`；`dotnet build src\\Sz3D.Presentation.WPF\\Sz3D.Presentation.WPF.csproj -c Debug --no-restore -p:PercipioSdkPath='C:\\Users\\aisha\\OneDrive\\デスクトップ\\3D视觉开发项目\\图漾相机\\camport4-main'`；`dotnet build Sz3D.sln -c Release --no-restore -p:PercipioSdkPath='C:\\Users\\aisha\\OneDrive\\デスクトップ\\3D视觉开发项目\\camport4-main'`；`dotnet test Sz3D.sln -c Release --no-build`。预期为构建成功、所有测试通过，允许保留现有非阻断 warning。

- [ ] 5. 由用户手动验收 GM461-E1 的真实窗口路径，不把硬件结果写成自动测试结果。
      用同一 Debug 构建直接启动 `src\\Sz3D.Presentation.WPF\\bin\\Debug\\net10.0-windows\\Sz3D.Presentation.WPF.exe`；节点只保留 Percipio Camera，IP 仍为 `169.254.5.85`，深度保持启用，`Trigger` 不连接任何算子，点击运行。预期 `rvs_kernel` 日志至少出现所选接口 `169.254.59.136`、组件/触发配置、StartCapture 成功、收到帧和发布点云，`3d_camera` 出现外部流开始、首帧和持续更新，3D 视图不再显示“无点云输出”。点击停止后确认出现外部流结束、帧停止和设备释放；再次运行确认可以重新连接。
      文件：无源文件修改；仅操作用户的真实 WPF 窗口和 GM461-E1。
      验证：当前代理不能可靠打开/操作真实 WPF 窗口，也不能确认该相机实际返回帧、标定或 HelixToolkit 画面；必须由用户在上述网卡/相机已连接的机器上手动完成。ping、SDK `ListDevices.exe` 发现和自动测试都不能替代这项验收，最终报告必须明确写“硬件验证未完成”或附上用户实际日志/画面证据。

## Digest

- `src/Sz3D.Presentation.WPF/ViewModels/NodeEditorViewModel.cs`：`UiContext` 的构造、`LogInfo`/`LogWarning`/`LogError` 实现；捕获 UI `SynchronizationContext` 并封送后台日志，避免 `ObservableCollection<LogEntry>` 跨线程写入使 Percipio 连续任务在首帧后 fault。由 `NodeEditorViewModelOutputTests` 的后台日志测试覆盖。
- `src/Sz3D.Plugins.Percipio/Native/TYApi.cs`：特性/采集声明附近增加 `TYGetEnumEntryCount`、`TYGetEnumEntryInfo`、`TYSetEnum`（若采用 wrapper 的默认模式选择），并保持 `TYHasFeature`、`TYSetStruct` 的 StdCall 签名与 camport4 `TYApi.h` 一致；由插件编译和 ABI seam 验证。
- `src/Sz3D.Plugins.Percipio/Native/TYStructs.cs`：`TY_ENUM_ENTRY`（64-byte description、uint value、3 个 uint reserved）及与 camport4 `#pragma pack(1)` 对应的 frame/image/trigger 结构布局；由 `PercipioCameraNodeTests` 的 `Marshal.SizeOf`/offset 断言覆盖。
- `src/Sz3D.Plugins.Percipio/PercipioDevice.cs`：`SetFreeRunMode`、新增默认深度图像模式配置、`StartCapture`、`FetchFrame`；按 SDK 样例在缓冲入队后 StartCapture，在 FetchFrame 成功后由 `PercipioFrame.Dispose` 重新入队，并返回包含 SDK status 的错误。
- `src/Sz3D.Plugins.Percipio/Nodes/PercipioCameraNode.cs`：`Connect`、`StartContinuousCaptureAsync`、`RunContinuousCaptureAsync`、`CaptureFrameAsync`、`GeneratePointCloud`；保留独立会话 CTS、RequestStop 和外部 publisher 生命周期，补齐阶段/取消/异常/帧/点云日志，不改变 IP、Trigger 语义或点云渲染链路。
- `src/Sz3D.Plugins.Percipio/PercipioFrame.cs`：`TryFindImage`/帧元数据访问（仅在实现需要时修改）；保证无效 component/status/buffer 不进入 Mat 或 depth mapping，并把空/无深度帧交给节点明确告警。
- `src/Sz3D.Presentation.WPF/Services/LivePointCloudService.cs`：保持 `BeginExternalPointCloudStream`、`PublishExternalPointCloud`、`EndExternalPointCloudStream`、`StopAll` 的现有会话门控和迟到帧丢弃；只有在实现诊断需要时增加有限的丢帧原因日志，不改变 UI renderer、限频或停止语义。其现有 lifecycle tests 已通过。
- `tests/Sz3D.Plugins.Percipio.Tests/PercipioCameraNodeTests.cs`：覆盖连续任务存活、请求停止、连接/取帧重试、发布/结束一次性和 camport4 ABI；不执行真实 native SDK。
- `tests/Sz3D.Presentation.WPF.Tests/ViewModels/NodeEditorViewModelOutputTests.cs`：覆盖后台节点日志经 UI synchronization context 封送且不会 fault。
- `tests/Sz3D.Presentation.WPF.Tests/Services/LivePointCloudServiceTests.cs`：覆盖外部流正常生命周期与 StopAll/迟到帧门控；现有基线已经覆盖首帧 renderer 转发和停止丢弃迟到帧。

当前已验证基线：`dotnet test tests\\Sz3D.Plugins.Percipio.Tests\\Sz3D.Plugins.Percipio.Tests.csproj -c Release --no-restore -p:PercipioSdkPath='C:\\Users\\aisha\\OneDrive\\デスクトップ\\3D视觉开发项目\\图漾相机\\camport4-main'` 为 12/12 通过；`dotnet test tests\\Sz3D.Presentation.WPF.Tests\\Sz3D.Presentation.WPF.Tests.csproj -c Release --no-restore` 为 94/94 通过；`dotnet build Sz3D.sln -c Release --no-restore -p:PercipioSdkPath='C:\\Users\\aisha\\OneDrive\\デスクトップ\\3D视觉开发项目\\图漾相机\\camport4-main'` 成功。以上均未连接或操作真实 GM461-E1，硬件帧、标定映射和 3D 画面仍待用户手动验证。
