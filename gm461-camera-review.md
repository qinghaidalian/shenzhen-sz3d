# GM461-E1 实时点云改动审查

## 结论

`APPROVED`。相对于 `db94dbf..HEAD`，没有发现会阻断任务目标的可达正确性、安全性或数据问题。改动范围保持在运行执行、Percipio 采集、现有实时点云发布链路、诊断日志、SDK 部署和回归测试；没有增加点云算子，也没有改变 Percipio 节点现有端口。

## 已核实的运行路径

- **运行按钮确实进入图执行。** `MainViewModel.RunGraphAsync`（`src/Sz3D.Presentation.WPF/ViewModels/MainViewModel.cs:260-280`）调用 `Editor.ExecuteAsync`。`NodeEditorViewModel.ExecuteAsync`（`src/Sz3D.Presentation.WPF/ViewModels/NodeEditorViewModel.cs:623-660`）按 `GraphModel.TopologicalOrder()` 遍历所有节点，并在调用前后记录 `node.DisplayName`，没有排除 Percipio 节点。其取消令牌传给每个 `node.Instance.ExecuteAsync`；停止命令通过 `NodeEditorViewModel.StopExecution`（约 `:148`）取消同一令牌。
- **未连接 Trigger 时会进入连续采集。** `PercipioCameraNode.ExecuteAsync`（`src/Sz3D.Plugins.Percipio/Nodes/PercipioCameraNode.cs:338-355`）把未连接 Trigger 交给 `StartContinuousCaptureAsync`，连续任务在 `:402-460` 开始外部点云会话并循环取帧。停止或重新运行会取消、等待并清理该任务；连续任务结束后释放连接和外部流状态。
- **IP 和 SDK 配置路径可达。** `Connect`（同文件约 `:113-255`）保留 `DeviceIP`，按设备 IP 的前两个 IPv4 字节优先选择匹配的本机网络接口，因此用户给定的 `169.254.5.85` 会优先选择 `169.254.59.136` 所在接口。连接失败会清理已打开的设备和接口，下一轮可重新连接。组件配置只启用用户选择且设备实际存在的深度、彩色、红外组件，不再把 `DEVICE` 当作图像组件启用。
- **硬件触发声明已与实际 SDK 对齐。** 提供的 camport4 `include/TYDefs.h` 在 `:807` 开始使用 `#pragma pack(1)`，`:721` 将 `TY_TRIGGER_MODE` 定义为 `int16_t`，`:1007-1027` 定义扩展触发结构。当前 `TY_TRIGGER_PARAM_EX`（`src/Sz3D.Plugins.Percipio/Native/TYStructs.cs:280-289`）使用 `Pack = 1`，mode 偏移 0、128 字节 union 偏移 2、大小 130；`PercipioDevice.SetFreeRunMode`（约 `:77-106`）按 `Marshal.SizeOf` 传入 SDK。该 ABI 修复由 `TriggerParameterLayout_MatchesCamport4Sdk` 回归测试锁定。
- **连接、采集和发布失败可定位。** `PercipioCameraNode` 在连接开始、接口/设备连接成功、连接失败、取帧失败、取帧异常、帧处理异常、点云生成失败、点云发布和帧计数处记录日志（约 `:471-575`）。`LivePointCloudService` 在 `:108-171` 记录外部流开始、首帧到达和结束。因节点日志通过执行回调写入 `rvs_kernel`，外部 3D 视图流日志写入 `3d_camera`，运行后不再只有插件加载日志。
- **点云仍通过现有 3D 视图。** `LivePointCloudService.PublishExternalPointCloud` 将相机点云交给 renderer；`MainWindow` 在 `:108-140` 注入 `UpdateLiveCloud`，该方法复用现有 `PointCloudGeometryBuilder`、`PointGeometry3D` 和 `CloudModel`。点云生成使用相机读取的深度尺度和标定信息，并在 `PointCloudGeometryBuilder.Update` 中过滤 XYZ 非有限值，避免首点 NaN 使整个几何体不可见。

## 测试与验证证据

实现者在提交消息中记录了以下结果，本次审查按要求没有重新运行构建或测试：

- Percipio 插件 Release 构建成功，使用用户提供的 `PercipioSdkPath`；SDK DLL 部署检查成功。
- `dotnet test Sz3D.sln -c Release --no-build` 记录为 462/462 通过。
- 最新 Percipio 测试记录为 12/12 通过；WPF 测试记录包含 87 项通过。
- `PercipioCameraNodeTests` 覆盖未连接 Trigger 的连续采集、重试、异常日志、停止后清理、点云映射 publisher、图像缓冲释放和触发 ABI 布局。
- `LivePointCloudServiceTests.ExternalPublisher_ForwardsCloudAndLogsLifecycle` 覆盖外部 publisher 到 renderer 的开始、首帧、结束和交接；`PointCloudGeometryBuilderTests` 覆盖首点非有限和全点非有限；`NodeEditorViewModelOutputTests` 覆盖实际节点名称进入执行日志。
- 现有工作树的跟踪源码没有用户未提交修改；`git status` 仅显示任务/审查文档等未跟踪文件。本次没有删除文件、修改网络配置或改写 `169.254.5.85`。

真实 RVS 窗口中的 GM461-E1 连接、取帧、标定映射和 HelixToolkit 画面验收没有在当前无交互审查环境完成。已完成的 SDK `ListDevices.exe` 发现和 ping 只能证明设备发现及网络可达，不能替代硬件验收；提交中也明确记录了这一限制。日志和无硬件 seam 测试已覆盖可验证的失败定位路径，因此该限制不构成当前代码审查阻塞项。
