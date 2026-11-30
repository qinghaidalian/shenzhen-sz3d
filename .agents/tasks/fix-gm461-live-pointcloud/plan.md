# Implementation Plan

## 调查结论

- 运行按钮和图执行链路已经存在：`MainWindow.xaml` 的运行按钮绑定 `MainViewModel.RunCommand`，`RunGraphAsync` 调用 `NodeEditorViewModel.ExecuteAsync`，后者按拓扑序遍历 `Nodes`。当前没有证据表明 Percipio 节点被排除在图执行之外。
- Percipio 节点的 `Trigger` 未连接时会在 `ExecuteAsync` 中启动后台采集任务并立即返回。应用随后可能把状态栏刷新回“已停止”，而后台任务中的连接异常不会回到节点日志，因为连续采集循环目前只捕获取消异常。这能解释“点击运行后没有 `3d_camera`/连接日志”的现象，尤其是 SDK DLL 缺失或 P/Invoke 异常时。
- 当前 SDK 配置路径已经可配置，且本次 Release 构建后 `plugins` 目录中存在 `tycam.dll`、`tyimgproc.dll`、`opencv_world4100.dll`。不能依赖用户之前的 Debug 输出目录，运行版本必须用下面带 `PercipioSdkPath` 的构建命令生成部署文件。
- 当前 `Connect()` 与 SDK 官方 `SimpleView_OpenWithIP`/`SimpleView_Point3D` 示例有三个关键差异：它把 `TY_COMPONENT_ID.DEVICE` 一并传给 `TYEnableComponents`，没有先停用当前组件；没有关闭硬件触发模式；点云尺度固定为 `0.001f`，没有读取 `TY_FLOAT_SCALE_UNIT`。其中组件启用和硬件触发都可能导致 `TYStartCapture` 后没有帧。
- 当前连接状态在部分初始化失败后仍会保留 `_device`/`_connectionEstablished`，后续重试不会重新打开相机。后台异常也可能直接使连续任务 fault 而不写日志。
- SDK 现场探测已确认：`ListDevices.exe` 发现本机网卡 `169.254.59.136/16`，发现 `GM461-E1`，相机 IP 为 `169.254.5.85`；对该 IP 的 ping 成功。该结果只证明网卡、相机发现和网络可达性，尚未证明 RVS 已成功获取帧。
- 点云映射函数按 SDK 文档会把零深度像素转换为 `NaN`。当前 `PointCloudGeometryBuilder` 不过滤非有限点，若首个像素无深度，归一化范围可能变为 `NaN`，即使 SDK 已发布点云也可能看不到几何体。

## 实施步骤

- [ ] 1. 让 Percipio SDK 初始化和采集配置遵循 camport4 示例，并补齐可诊断的原生声明。
      修正 `TY_TRIGGER_MODE`/触发特性 ID 与 camport4 头文件的 ABI，增加 `TY_TRIGGER_PARAM_EX` 的结构声明和设置所需的 P/Invoke 数据；在 `PercipioDevice` 增加按 SDK 语义读取深度 `ScaleUnit`、关闭硬件触发、停用已有组件的能力。`PercipioCameraNode.Connect()` 只启用实际存在且用户勾选的深度/彩色/红外组件，不再把 `DEVICE` 当成图像组件传入，并在所有设置成功后才提交连接状态。
      文件：`src/Sz3D.Plugins.Percipio/Native/TYEnums.cs`、`src/Sz3D.Plugins.Percipio/Native/TYStructs.cs`、`src/Sz3D.Plugins.Percipio/Native/TYApi.cs`、`src/Sz3D.Plugins.Percipio/PercipioDevice.cs`、`src/Sz3D.Plugins.Percipio/Nodes/PercipioCameraNode.cs`
      验证：`dotnet build src\Sz3D.Plugins.Percipio\Sz3D.Plugins.Percipio.csproj -c Release --no-restore -p:PercipioSdkPath='C:\Users\aisha\OneDrive\デスクトップ\3D视觉开发项目\图漾相机\camport4-main'` 成功，且输出目录包含 `tycam.dll`；插件单元测试仍能编译。

- [ ] 2. 修复相机节点生命周期，并让“运行按钮是否执行到节点、SDK 连接到哪一步、是否收到帧”在日志中可见。
      在 `Connect()` 失败路径统一释放已打开的设备/接口并清空校准和连接状态；连续任务对连接、取帧、图像转换、点云映射和发布异常建立日志边界，取消以外的异常不得静默 fault，清理后按现有连续重试路径重新连接。记录所选 SDK 接口的 ID/IP、相机 IP、启用组件、捕获启动、每帧图像数量/时间戳、点云点数和错误文本。将外部点云会话的开始/结束/首帧发布写入 `3d_camera` 日志，并让连续会话在调度后台任务前完成 publisher 状态登记，避免 `RunGraphAsync` 立即刷新出“已停止”。在 `PercipioFrame` 按 SDK 示例忽略状态非 `TY_STATUS.OK` 的图像，避免把无效缓冲区送入映射。
      文件：`src/Sz3D.Plugins.Percipio/Nodes/PercipioCameraNode.cs`、`src/Sz3D.Plugins.Percipio/PercipioFrame.cs`、`src/Sz3D.Presentation.WPF/ViewModels/NodeEditorViewModel.cs`、`src/Sz3D.Presentation.WPF/Services/LivePointCloudService.cs`
      验证：`dotnet test tests\Sz3D.Plugins.Percipio.Tests\Sz3D.Plugins.Percipio.Tests.csproj -c Release --no-build` 通过；测试日志回调能看到节点执行、连接/取帧失败和外部点云会话结束，不再出现后台任务无日志 fault。`dotnet test tests\Sz3D.Presentation.WPF.Tests\Sz3D.Presentation.WPF.Tests.csproj -c Release --no-build` 通过。

- [ ] 3. 处理 SDK 点云中的无效深度点，并保持现有 3D 视图发布链路不变。
      在 `PointCloudGeometryBuilder.Update()` 中计算范围和写入顶点时跳过 `X/Y/Z` 任一非有限值，同时按同一有效索引映射逐点颜色；全部点无效时清空几何体并记录一次明确告警。保留现有 `MainWindow.UpdateLiveCloud()`、`PointGeometry3D` 和 `LivePointCloudService` 的架构，不增加额外点云算子，也不改变节点端口。
      文件：`src\Sz3D.Presentation.WPF\Services\PointCloudGeometryBuilder.cs`、`tests\Sz3D.Presentation.WPF.Tests\Services\PointCloudGeometryBuilderTests.cs`
      验证：新增“首点为 NaN 但后续有效点仍产生几何体”和“全部点无效时清空并告警”测试；运行 `dotnet test tests\Sz3D.Presentation.WPF.Tests\Sz3D.Presentation.WPF.Tests.csproj -c Release --no-build`，所有测试通过。

- [ ] 4. 补齐不依赖相机硬件的回归测试，覆盖图执行、取消、重连失败、发布和渲染交接。
      在 `PercipioCameraNodeTests` 使用现有 `ConnectOverride`/`FetchFrameOverride`/`PointCloudMapperOverride` 接缝，增加后台取帧抛异常仍会记录错误并结束发布、连接失败后可再次尝试、连续会话被停止后可重新运行、校准深度帧发布点云的断言。扩展 `LivePointCloudServiceTests` 验证外部 publisher 的开始、首帧 renderer 回调和结束状态；扩展 `NodeEditorViewModelOutputTests` 验证执行回调包含实际节点名称，证明运行按钮进入节点执行循环。测试不得把真实 IP 写入模拟测试，也不得把硬件成功伪装成单元测试成功。
      文件：`tests\Sz3D.Plugins.Percipio.Tests\PercipioCameraNodeTests.cs`、`tests\Sz3D.Presentation.WPF.Tests\Services\LivePointCloudServiceTests.cs`、`tests\Sz3D.Presentation.WPF.Tests\ViewModels\NodeEditorViewModelOutputTests.cs`
      验证：`dotnet test tests\Sz3D.Plugins.Percipio.Tests\Sz3D.Plugins.Percipio.Tests.csproj -c Release --no-build` 和 `dotnet test tests\Sz3D.Presentation.WPF.Tests\Sz3D.Presentation.WPF.Tests.csproj -c Release --no-build` 均成功；无硬件时只报告“硬件验证未完成”，不把 fake seam 结果称为相机联调成功。

- [ ] 5. 完成构建部署检查和真实相机人工验收，不修改网络配置。
      用 SDK 根目录参数构建插件和 WPF，确认 `Sz3D.Plugins.Percipio.dll` 与三个原生 SDK DLL 位于 `src\Sz3D.Presentation.WPF\bin\Release\net10.0-windows\plugins\`。直接运行生成的 `Sz3D.Presentation.WPF.exe`，保留节点 IP `169.254.5.85`、深度和彩色勾选，Trigger 保持未连接，点击运行；验收日志依次出现节点执行、选中 `169.254.59.136` 接口、连接相机、开始捕获、收到帧、发布点云，状态变为“实时采集中”，3D 视图的“无点云输出”消失。点击停止后应出现外部流结束日志，状态为“已停止”，相机不再取帧。
      文件：不新增运行时文件；仅验证上述已有项目输出。必要的部署配置仍通过现有 `PercipioSdkPath` MSBuild 属性传入，不把用户路径硬编码进源码。
      验证：`dotnet build Sz3D.sln -c Release --no-restore -p:PercipioSdkPath='C:\Users\aisha\OneDrive\デスクトップ\3D视觉开发项目\图漾相机\camport4-main'`；随后 `dotnet test Sz3D.sln -c Release --no-build`。无交互环境不能完成 RVS 窗口操作和真实帧/点云验证，必须在最终报告中明确标注；当前已完成的 ping/`ListDevices.exe` 探测只能作为网络与设备发现证据。

## Digest

- `src/Sz3D.Plugins.Percipio/Native/TYEnums.cs`：修改 `TY_TRIGGER_MODE`（当前第 120 行）和 `TY_FEATURE_ID`（当前第 150 行附近）中的底层类型与触发特性 ID，使其与 SDK `TYDefs.h` 对齐；由 `PercipioCameraNodeTests` 的连接/启动路径间接覆盖，最终由插件 Release build 验证。
- `src/Sz3D.Plugins.Percipio/Native/TYStructs.cs`：在当前 `TY_TRIGGER_PARAM`（第 270 行）附近增加 `TY_TRIGGER_PARAM_EX` 的 132-byte 顺序布局；由插件 Release build 验证 ABI 声明可编译，真实触发设置只在硬件验收覆盖。
- `src/Sz3D.Plugins.Percipio/Native/TYApi.cs`：当前特性访问声明约第 256-349 行、结构访问约第 425-446 行；补齐/修正 `TYHasFeature`、`TYGetFloat`/`TYSetStruct` 所需声明，供 `PercipioDevice` 做 ScaleUnit 和 free-run 配置；由插件 Release build 验证。
- `src/Sz3D.Plugins.Percipio/PercipioDevice.cs`：`SetExposure`/`SetGain` 约第 78-112 行、`StartCapture` 约第 149 行、`FetchFrame` 约第 216 行附近；增加组件停用、ScaleUnit 与触发模式封装，并保证失败时缓冲区和句柄可释放；由相机节点 fake 测试和插件 build 覆盖，真实 SDK 返回码仍需硬件验收。
- `src/Sz3D.Plugins.Percipio/Nodes/PercipioCameraNode.cs`：`Connect()` 第 113 行、`ExecuteAsync()` 约第 278 行、`RunContinuousCaptureAsync()` 第 352 行、`CaptureFrameAsync()` 第 388 行、`GeneratePointCloud()` 约第 490 行；修正组件配置、ScaleUnit 传递、部分连接清理、异常重试、日志和 publisher 会话；`PercipioCameraNodeTests` 覆盖无硬件执行路径，真实连接/采集/映射只由人工验收覆盖。
- `src/Sz3D.Plugins.Percipio/PercipioFrame.cs`：`TryFindImage()` 约第 125 行；同时检查图像状态和缓冲区，再生成 Mat；由深度帧/发布测试覆盖。
- `src/Sz3D.Presentation.WPF/ViewModels/NodeEditorViewModel.cs`：`ExecuteAsync()` 第 623 行及节点调用第 655 行；增加节点执行可见日志，并保留现有拓扑执行、live sink 注入和取消令牌；由 `NodeEditorViewModelOutputTests` 与 WPF 测试项目覆盖。
- `src/Sz3D.Presentation.WPF/Services/LivePointCloudService.cs`：外部流方法第 108-148 行、`PushCloud()` 约第 192 行；增加外部流状态/首帧日志并保证 publisher 帧仍经现有 marshal/renderer；由 `LivePointCloudServiceTests` 覆盖。
- `src/Sz3D.Presentation.WPF/Services/PointCloudGeometryBuilder.cs`：`Update()` 第 54 行及 `ComputeNormalization()` 约第 150 行；过滤 NaN/Infinity 并维护颜色索引；由 `PointCloudGeometryBuilderTests` 的有效/无效点测试覆盖。
- `tests/Sz3D.Plugins.Percipio.Tests/PercipioCameraNodeTests.cs`：现有 8 个 trigger/捕获/发布测试；增加异常、重试、停止后再运行和发布断言。当前基线验证：`dotnet test ...Percipio.Tests.csproj -c Release --no-restore` 通过 8 个测试。
- `tests/Sz3D.Presentation.WPF.Tests/Services/LivePointCloudServiceTests.cs`：现有 simulated stream 生命周期和限频测试；增加 external publisher 到 renderer 的交接测试。当前基线验证：WPF 测试项目成功通过 85 个测试。
- `tests/Sz3D.Presentation.WPF.Tests/ViewModels/NodeEditorViewModelOutputTests.cs`：现有拓扑输出/执行状态测试；增加节点执行日志断言。当前基线验证：包含在 WPF 测试项目的 85 个通过测试中。

当前调查验证：插件 Release build 成功（带 SDK 路径，1 个现有 `CS9113` 警告），WPF Release build 成功，Percipio 测试 8/8 通过，WPF 测试 85/85 通过；相机 ping 和 SDK `ListDevices.exe` 发现成功。尚未运行 RVS 交互式真实采集，因此真实 SDK 连接后的帧、标定映射和 HelixToolkit 画面仍是待验收项。
