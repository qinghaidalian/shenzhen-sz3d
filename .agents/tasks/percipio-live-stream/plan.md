# Implementation Plan

## 调查结论

当前工作树已经包含一轮 Percipio 连续采集实现：`MainViewModel.RunGraphAsync` 调用 `NodeEditorViewModel.ExecuteAsync`，后者按拓扑序调用节点，并把 `_executionCts.Token` 传入 `PercipioCameraNode.ExecuteAsync`；未连接 `Trigger` 时，节点通过 `StartContinuousCaptureAsync` 创建 `_continuousCaptureTask`，在后台连接相机、取帧、生成点云并调用 `ILivePointCloudPublisher`。`LivePointCloudService` 的 `BeginExternalPointCloudStream`、`PublishExternalPointCloud` 和 `EndExternalPointCloudStream` 将点云转给 `MainWindow.UpdateLiveCloud`，最终写入现有 `PointGeometry3D`。

剩余的生命周期风险在执行边界：连续任务使用与图执行令牌绑定的 `_continuousCaptureCts`，而显式停止时 `MainViewModel` 只同时取消图令牌和 UI 点云服务，服务的 `StopAll()` 会先清掉 `_externalStreaming`，但没有直接拥有或取消 Percipio 节点任务。连续采集任务的外部 publisher 状态又在 `RunContinuousCaptureAsync` 的后台任务内部登记，可能晚于 `ExecuteAsync` 返回。需要把连续会话的停止权明确交给节点生命周期控制器，先登记外部 publisher，再异步采集；图执行返回不能成为流结束条件，停止、新建/加载项目和关闭应用仍必须能取消任务并由 `finally` 释放设备、结束 publisher。

当前已有测试不能完整证明 WPF 图执行边界：Percipio 测试覆盖了节点直接执行后的发布，但没有断言 `ExecuteAsync` 返回时后台任务仍活跃后再由显式停止结束；`MainViewModelRunGuardTests` 只覆盖普通可取消节点；`LivePointCloudServiceTests` 覆盖正常外部流，但没有覆盖 UI `StopAll()` 与相机任务收尾之间的交接。当前基线验证为 Percipio 测试 12/12、WPF 测试 87/87 通过；插件 Release 构建成功但有已存在的 `CS9113` 警告，WPF Release 构建成功。

## 实施步骤

- [ ] 1. 建立独立的节点会话停止契约，并让 Percipio 连续采集脱离图执行返回生命周期。
      新增 Core 基础设施中的节点会话控制接口（只提供非阻塞的停止请求），由 `PercipioCameraNode` 实现。连续采集使用节点拥有的会话 `CancellationTokenSource`，图执行令牌只用于拒绝已取消的启动和一次性执行；`StartContinuousCaptureAsync` 在调度后台任务前完成外部 publisher 的开始登记，后台循环继续重试连接/取帧，`finally` 统一结束 publisher、等待后续清理并断开设备。显式停止请求只发出取消信号，不在 UI 线程等待；保留 `Dispose` 的最终资源释放和现有 `169.254.5.85`、GM461-E1 ABI、节点端口及点云映射逻辑不变。
      文件：`src/Sz3D.Core.Infrastructure/Contracts/IExecutionSessionController.cs`（新建）、`src/Sz3D.Plugins.Percipio/Nodes/PercipioCameraNode.cs`
      验证：`dotnet build src\\Sz3D.Plugins.Percipio\\Sz3D.Plugins.Percipio.csproj -c Release --no-restore -p:PercipioSdkPath='C:\\Users\\aisha\\OneDrive\\デスクトップ\\3D视觉开发项目\\图漾相机\\camport4-main'` 成功；现有一次性 Trigger=true/false 行为和插件 ABI 测试仍可编译。

- [ ] 2. 把节点会话停止接入图编辑器和外部点云服务的生命周期。
      修改 `NodeEditorViewModel.StopExecution`，在取消图执行令牌之外遍历当前节点并调用会话控制器的停止请求；新一轮执行替换旧令牌、清空项目和节点删除前也必须走同一停止路径。保持这些调用非阻塞，避免用 `Wait` 或同步阻塞 UI 线程。调整 `LivePointCloudService` 的外部流收尾为幂等状态转换：`StopAll` 结束外部流状态并拒绝迟到点云，节点任务随后调用 `EndExternalPointCloudStream` 时不得重复破坏新会话或重复回送停止状态；现有模拟点云流逻辑不变。`MainViewModel` 继续让停止、新建、加载和窗口关闭先调用 `Editor.StopExecution`，再停止 UI 服务，确保相机任务和 native 设备最终都能在节点 `finally` 中释放。
      文件：`src/Sz3D.Presentation.WPF/ViewModels/NodeEditorViewModel.cs`、`src/Sz3D.Presentation.WPF/Services/LivePointCloudService.cs`、必要时 `src/Sz3D.Presentation.WPF/ViewModels/MainViewModel.cs`
      验证：`dotnet build src\\Sz3D.Presentation.WPF\\Sz3D.Presentation.WPF.csproj -c Release --no-restore -p:PercipioSdkPath='C:\\Users\\aisha\\OneDrive\\デスクトップ\\3D视觉开发项目\\图漾相机\\camport4-main'` 成功；停止调用立即返回，状态回调只进入“已停止”，不要求等待后台 SDK 调用。

- [ ] 3. 增加 Percipio 节点回归测试，锁定“执行返回后仍运行、显式停止后结束”的行为。
      在现有 `ConnectOverride`、`FetchFrameOverride`、`CalibrationInfoOverride`、`PointCloudMapperOverride` 和假 publisher 接缝上增加确定性测试：未连接 `Trigger` 的 `ExecuteAsync` 返回后，`ContinuousCaptureTask` 仍未完成、publisher 已开始且尚未结束；测试随后调用节点会话停止接口，等待后台任务完成，并断言只结束一次、设备/帧资源释放、后续不再发布点云。保留已有连接失败重试、暂时取帧失败重试、点云映射和 ABI 布局测试；不把真实相机 IP 或硬件成功写进单元测试。
      文件：`tests/Sz3D.Plugins.Percipio.Tests/PercipioCameraNodeTests.cs`
      验证：`dotnet test tests\\Sz3D.Plugins.Percipio.Tests\\Sz3D.Plugins.Percipio.Tests.csproj -c Release --no-build` 成功，所有现有和新增测试通过；新增断言明确覆盖 `ExecuteAsync` 返回点与显式停止点。

- [ ] 4. 覆盖 WPF 图执行停止和外部 publisher 交接。
      扩展 `MainViewModelRunGuardTests` 或新增同目录测试节点，让一个忽略图执行令牌、只响应会话控制器的假节点证明 `StopCommand`、`NewProject`/`LoadProject` 和 `ReleaseLiveResources` 会发出停止请求。扩展 `LivePointCloudServiceTests` 覆盖外部流开始后 `StopAll` 的状态收尾、迟到帧丢弃、节点随后重复调用结束方法不产生第二次有效停止通知，同时保留正常 begin/首帧/结束转发测试；不要新增公共点云端口或改变 `MainWindow` 的现有 renderer 链路。
      文件：`tests/Sz3D.Presentation.WPF.Tests/ViewModels/MainViewModelRunGuardTests.cs`、`tests/Sz3D.Presentation.WPF.Tests/Services/LivePointCloudServiceTests.cs`
      验证：`dotnet test tests\\Sz3D.Presentation.WPF.Tests\\Sz3D.Presentation.WPF.Tests.csproj -c Release --no-build` 成功，所有现有和新增测试通过。

- [ ] 5. 完成相关项目、全量测试和硬件验收记录。
      先使用用户给定 SDK 路径构建插件和 WPF，再构建/测试解决方案；确认 `tycam.dll`、`tyimgproc.dll`、`opencv_world4100.dll` 和 Percipio 插件仍部署到 WPF 输出的 `plugins` 目录。可交互运行时保留节点 IP `169.254.5.85`，深度开启，`Trigger` 不连接其他算子，点击运行后确认日志顺序包含节点开始/完成、外部流开始、相机连接、收到帧、发布点云，3D 视图持续有点云；点击停止、新建/加载项目或关闭窗口后确认外部流结束、点云不再更新且设备释放。不得通过阻塞 UI 线程让画面“保持运行”。
      文件：无新增运行时配置；仅验证上述已有源文件和构建输出。
      验证：`dotnet build Sz3D.sln -c Release --no-restore -p:PercipioSdkPath='C:\\Users\\aisha\\OneDrive\\デスクトップ\\3D视觉开发项目\\图漾相机\\camport4-main'`；随后 `dotnet test Sz3D.sln -c Release --no-build`。当前代理不能可靠操作真实 WPF 窗口或确认 GM461-E1 的实际帧/点云画面，最终报告必须明确标记硬件验收未完成，不能把 seam 测试结果冒充硬件验证。

## Digest

- `src/Sz3D.Core.Infrastructure/Contracts/IExecutionSessionController.cs`：新建节点会话停止契约，包含带 XML 文档的非阻塞停止方法；由 `NodeEditorViewModel.StopExecution` 调用，WPF 停止测试覆盖。
- `src/Sz3D.Plugins.Percipio/Nodes/PercipioCameraNode.cs`：修改 `StartContinuousCaptureAsync`、`RunContinuousCaptureAsync`、`StopContinuousCaptureAsync`、`Dispose` 及新增会话停止实现。会话 CTS 不再因 `ExecuteAsync` 返回而结束；publisher 开始登记移到后台任务调度前，publisher 结束和 `Disconnect` 仍在 `finally`；`CaptureFrameAsync` 的现有重试、点云映射、`169.254.5.85` 参数和 GM461-E1 触发 ABI 不变。由 `PercipioCameraNodeTests` 覆盖返回后存活、显式停止、发布、资源释放；已验证插件 Release build 成功。
- `src/Sz3D.Presentation.WPF/ViewModels/NodeEditorViewModel.cs`：修改 `StopExecution`、`ExecuteAsync` 前后会话管理以及 `Clear`/节点删除相关停止路径。保留现有拓扑执行、日志、实时 sink 注入；由 `MainViewModelRunGuardTests` 的可控假节点覆盖，当前 WPF 测试基线 87/87 通过。
- `src/Sz3D.Presentation.WPF/Services/LivePointCloudService.cs`：修改 `BeginExternalPointCloudStream`、`EndExternalPointCloudStream`、`StopAll` 的外部流状态转换，保证停止和节点 finally 的重复收尾不会产生错误状态，迟到帧不进入 renderer；由 `LivePointCloudServiceTests` 覆盖，当前外部 publisher 生命周期测试已通过。
- `src/Sz3D.Presentation.WPF/ViewModels/MainViewModel.cs`：若实现者需要调整，仅修改 Stop/New/Load/Release 的调用顺序或重复停止保护；当前这些路径已存在 `Editor.StopExecution` 与 `_livePointCloud.StopAll`，应优先复用而不是扩展 UI 功能。
- `tests/Sz3D.Plugins.Percipio.Tests/PercipioCameraNodeTests.cs`：新增显式停止测试和发布结束次数断言，覆盖“`ExecuteAsync` 返回不结束、停止后结束”；当前基线 Percipio 测试 12/12 通过。
- `tests/Sz3D.Presentation.WPF.Tests/ViewModels/MainViewModelRunGuardTests.cs`：新增忽略图令牌的会话控制假节点，覆盖主 ViewModel Stop 到节点停止请求的传递；当前基线 WPF 测试包含该文件并通过 87/87。
- `tests/Sz3D.Presentation.WPF.Tests/Services/LivePointCloudServiceTests.cs`：新增外部流被 `StopAll` 终止、迟到帧丢弃和重复 End 不重复通知的断言；现有 `ExternalPublisher_ForwardsCloudAndLogsLifecycle` 已覆盖正常 begin/首帧/end。

当前已验证命令与结果：

- `dotnet build src\\Sz3D.Plugins.Percipio\\Sz3D.Plugins.Percipio.csproj -c Release --no-restore -p:PercipioSdkPath='C:\\Users\\aisha\\OneDrive\\デスクトップ\\3D视觉开发项目\\图漾相机\\camport4-main'`：成功，1 个已有 `CS9113` 警告。
- `dotnet build src\\Sz3D.Presentation.WPF\\Sz3D.Presentation.WPF.csproj -c Release --no-restore -p:PercipioSdkPath='C:\\Users\\aisha\\OneDrive\\デスクトップ\\3D视觉开发项目\\图漾相机\\camport4-main'`：成功。
- `dotnet test tests\\Sz3D.Plugins.Percipio.Tests\\Sz3D.Plugins.Percipio.Tests.csproj -c Release --no-build`：12/12 通过。
- `dotnet test tests\\Sz3D.Presentation.WPF.Tests\\Sz3D.Presentation.WPF.Tests.csproj -c Release --no-build`：87/87 通过。
- 当前未执行真实 WPF/GM461-E1 画面验收；相机 IP `169.254.5.85` 和 SDK 路径仅作为后续人工验收配置，不写入测试假数据或网络配置。
