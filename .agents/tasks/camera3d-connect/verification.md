# 验证报告：3D 相机连接算子（HelixToolkit.Wpf.SharpDX 实时点云）

> 任务：按 design.md + plan.md 从零实现「3D 相机连接」算子。本文件记录实现期的构建/测试/启动验证结果，供评审查阅。
> 迭代：第一次迭代（`review.json` 不存在）。

## 1. HelixToolkit.Wpf.SharpDX 最终版本号

- **最终锁定版本：`HelixToolkit.Wpf.SharpDX` 3.1.2（精确版本，非预览）** —— 首选版本直接跑通，**未触发回退**。
- `dotnet add src/Sz3D.Presentation.WPF package HelixToolkit.Wpf.SharpDX --version 3.1.2` 成功。
- `dotnet list ... package --include-transitive` 确认解析为（与设计第一节预期完全一致）：
  - HelixToolkit 3.1.2、HelixToolkit.Geometry 3.1.2、HelixToolkit.Maths 3.1.2、HelixToolkit.SharpDX 3.1.2
  - SharpDX 4.2.0、SharpDX.D3DCompiler/Direct2D1/Direct3D11/Direct3D9/DXGI 4.2.0
- 命名空间定位（经编译器坐实，与设计预期一致）：
  - `Vector3Collection` / `Color4Collection` → `HelixToolkit`
  - `Color4` → `HelixToolkit.Maths`
  - `PointGeometry3D` / `PerspectiveCamera` / `DefaultEffectsManager` → `HelixToolkit.SharpDX`
  - `PointGeometryModel3D` / `Viewport3DX` → `HelixToolkit.Wpf.SharpDX`
  - XAML URI：`xmlns:hx="http://helix-toolkit.org/wpf/SharpDX"`（XAML 编译通过）

## 2. 最小验证三门槛结果

- **(a) net10.0-windows restore + build 通过**：✅ 经运行验证。`dotnet build src/Sz3D.Presentation.WPF` 0 error 0 warning；`dotnet build Sz3D.sln` 0 error 0 warning。
- **(b) 启动 exe 时 SharpDX 原生加载正常、Viewport3DX 初始化不抛 DX11 异常**：✅ 经运行验证。启动 `Sz3D.Presentation.WPF.exe` 后台等待 5s，进程存活且 `Responding=True`；本次运行（进程启动 2026-10-25 08:44:21）后未产生任何新的 `crash_*.log`（最新崩溃日志时间戳为 2026-10-22，早于本次启动 3 天，属历史遗留、与本次无关）。本构建机具备真 GPU（DX11），Viewport3DX 正常初始化。
- **(c) 每帧几何体更新协议生效（第二帧刷新）**：⚠️ **仅代码审查 + 外部证据**，未在本次 headless 验证中以肉眼确认画面刷新（需人观察窗口）。实现采用设计 §4.2 的**稳健路径**：UI 侧复用缓冲原地覆写值类型元素后，先调 `PointGeometry3D.UpdateVertices()`，**再重新指派 `Positions`/`Colors` 引用**（引用翻转必然触发变更通知，即设计预写的可靠回退）。此双重保证规避了 HelixToolkit issue #1247 记录的「`UpdateVertices()` 对 `PointGeometry3D` 不总是触发刷新」的已知问题。**需用户在交互环境点运行肉眼确认点在动/旋转。**

## 3. 原生 DLL 是否就位

✅ 经运行验证。输出目录 `bin/Debug/net10.0-windows/` 含全部托管程序集：
- `HelixToolkit.dll`、`HelixToolkit.Geometry.dll`、`HelixToolkit.Maths.dll`、`HelixToolkit.SharpDX.dll`、`HelixToolkit.Wpf.SharpDX.dll`
- `SharpDX.dll`、`SharpDX.D3DCompiler.dll`、`SharpDX.Direct2D1.dll`、`SharpDX.Direct3D11.dll`、`SharpDX.Direct3D9.dll`、`SharpDX.DXGI.dll`
- SharpDX 4.2.0 经 P/Invoke 绑定 OS 自带 DX11（`d3d11.dll`/`dxgi.dll` 随 Windows 提供），**无需随包携带额外 native DLL**（与设计第一节预期一致；`runtimes/*/native` 下仅有 OpenCvSharp 的原生库，属 2D 链路，与本任务无关）。

## 4. 3D 视图迁移是否成功

✅ 经构建验证（XAML + code-behind 编译通过），渲染效果需用户实测。
- `MainWindow.xaml` 的 `panel.view3d`：`<Viewport3D>` 整体替换为 `<hx:Viewport3DX x:Name="CloudViewport">`，内含 `x:Name="CloudModel"` 的 `<hx:PointGeometryModel3D>`（`Size="2,2"`、单色 `Color="Cyan"`）、`hx:PerspectiveCamera`（`Position=0.5 0.5 2.2`、`LookDirection=0 0 -1`、`UpDirection=0 1 0`、`FieldOfView=60`）、深色 `BackgroundColor="#111214"`。已移除旧 `AmbientLight`/`DirectionalLight`/`ModelVisual3D`。
- `MainWindow.xaml.cs`：构造函数在 `InitializeComponent()` 之后 `new DefaultEffectsManager()` 赋给 `CloudViewport.EffectsManager`、挂 `_cloudGeometry` 到 `CloudModel.Geometry`；`_effectsManager` 长期持有、**仅 `Closing` Dispose**；预备 `CloudViewport.Loaded` 幂等重赋 EffectsManager 回退分支。
- 占位「无点云输出」TextBlock：两个**并列独立** `DataTrigger` 分别绑 `Editor.HasCloudOutput` 与 `Editor.HasLiveCloud`（「或」语义），**未用 MultiDataTrigger**。

## 5. 老 CloudOutput 显示是否仍正常

✅ 经代码审查（链路保留）；渲染效果需用户实测。
- `Editor.PropertyChanged` 的 `CloudOutput` 分支由旧 `UpdateCloudVisual()` 改为 `UpdateCloudGeometry(CloudOutput)`，经 `PointCloudGeometryBuilder`（单帧各自归一化 `useFixedScale:false`）写同一 `_cloudGeometry`。
- `ExtractOutputs`/`CloudOutput`/`HasCloudOutput`/`Clear()` 均未改动，老链路数据流不变。
- 删除了 `PointCloudRenderer.cs`（全仓 grep 确认无残留引用）。
- **需用户跑一个产出 PointCloud 的算子（如「加载点云」）确认新 Viewport3DX 正常显示、占位正确隐藏/显示。**

## 6. 实时点云通道端到端

✅ 经单元测试 + 代码审查；真机 500~600 万点实时流需用户实测。
- 契约：`ILivePointCloudSink.StartPointCloudStream(int,double,int)`（三参）；`INodeExecutionContext.LivePointCloudSink`（可空，含 `ExecutionEngine.NodeExecutionContext` 与 `NodeEditorViewModel.UiContext` 两处实现均补齐返回 null/实例）。
- 节点：`Camera3DConnectNode`（`[NodeType(Category="相机 SDK", Name="3D 相机连接")]`，三个 `[NodeParameter]`：PointCount=5_000_000 / AnimationAmplitude=0.15 / RandomSeed=1234；**未 using Sz3D.Core.Operators**，`[NodeParameter]` 解析到 `Contracts` 版；InputPorts/OutputPorts 空；校验放 ExecuteAsync 开头；启动即返回）。运行时 TypeId = `Sz3D.Plugins.Cameras:Camera3DConnectNode`，靠反射发现，未改 NodeLibrary。
- 循环：`SimulatedPointCloudLoop`（零 WPF/SharpDX；3 缓冲环 A/B/C 复用；正弦扰动 + 绕 Y 轴旋转；按高度渐变上色；15 FPS 源头限频；取消正常退出、异常记 error 不逃逸不空吞）。
- 服务：`LivePointCloudService`（实现 `ILivePointCloudSink`，**构造签名方案 A，不含 renderer 形参**，renderer 经 `SetRenderer` 后设；逐字复刻 `LiveCaptureService` 生命周期/封送/停止语义；日志来源标签 `3d_camera`；不引用 SharpDX）。
- View 转换：`PointCloudGeometryBuilder`（复用 `Vector3Collection`/`Color4Collection`、容量预留、固定缩放系数归一化、逐点颜色 R/G/B 非空 + 长度≥Count 守卫，否则单色回退 + 记一次 warning）。
- 装配链：`MainViewModel` 构造 new 服务 + `Editor.AttachLivePointCloudSink`；`MainWindow` 构造末尾 `_viewModel.AttachLiveCloudRenderer(UpdateLiveCloud)` 注入 renderer。

## 7. 停止 / 释放实现位置

- `StopCommand`：`_liveCapture.StopAll(); _livePointCloud.StopAll();`。
- `NewProject` / `LoadProject` 开头：追加 `_livePointCloud.StopAll()`。
- `ReleaseLiveResources()`：`_liveCapture.StopAll(); _livePointCloud.StopAll();`。
- `MainWindow.Closing`：`SaveLayout() → _viewModel.ReleaseLiveResources() → _effectsManager?.Dispose()`（顺序钉死）。
- 状态栏：`UpdateLiveStatus()` 汇总 `_liveCapture.IsCapturing || _livePointCloud.IsStreaming → "实时采集中"`，仅 UI 线程调用；2D 的 `onCapturingChanged` 改走 `UpdateLiveStatus()`。

## 8. 500~600 万点帧率 / 内存定性说明

⚠️ **仅代码审查定性分析，未在真机做 600 万点压测**（headless 验证无法观察帧率/任务管理器内存）。
- 生成侧：每帧对 N 点做纯 float 数组线性运算（旋转 + 正弦扰动 + 上色），无 LINQ、无逐点堆分配；3 缓冲环各组一次性分配、循环复用（600 万点约 3 组 × (3×4B 位置 + 3B 颜色) × 600 万 ≈ 270MB 常驻）。源头限频 15 FPS。
- UI 侧：复用 `Vector3Collection`/`Color4Collection`，首帧/点数变化时才新建；每帧线性拷贝 + 引用指派触发刷新。UI 侧 50ms 兜底丢帧防 Dispatcher 积压。
- 固定缩放系数：首帧算一次 min/max 后沿用，省每帧 6 次扫描、避免旋转导致「呼吸式」缩放。
- **需用户在真 GPU 机器拖「3D 相机连接」→ 运行，PointCount=5_000_000 与 6_000_000 分别确认实时刷新、可见起伏/旋转、停止即停、内存不持续暴涨、帧率可接受。**

## 9. 哪些经运行验证 / 哪些仅代码审查

**经运行验证：**
- NuGet 3.1.2 还原、传递依赖解析、命名空间（编译坐实）。
- WPF 工程 + 全解决方案 `dotnet build -c Debug` 0 error 0 warning。
- 托管 SharpDX/HelixToolkit DLL 复制到输出目录。
- exe 启动后台存活 5s、`Responding=True`、无新 crash 日志（真 GPU 下 Viewport3DX 初始化不抛 DX11 异常）。
- 全部单元测试 63 个通过（原 40 个未回归 + 新增 23 个：Camera3DConnectNode 6、SimulatedPointCloudLoop 3、LivePointCloudService 8、PointCloudGeometryBuilder 纯函数 6）。`dotnet test --filter "Category!=Integration"` 全绿。

**仅代码审查 / 需用户实测（交互 + 真 GPU 场景，headless 无法验证）：**
- 第二帧内容变化后画面刷新（肉眼确认点在动/旋转）。
- 老 CloudOutput 在新 Viewport3DX 的实际渲染与占位隐藏/显示。
- 布局摘挂（隐藏 3D 面板再显示 / 触发 ResetToDefaultLayout 回退）后 Viewport3DX 重挂仍渲染；若黑屏启用 `Loaded` 重赋 EffectsManager 回退分支。
- 500~600 万点大点云实时流的帧率 / 内存 / 可见起伏旋转 / 停止即停。
- 2D 与 3D 同时运行时状态栏「实时采集中」、停其一不影响另一。

> 环境说明：本构建机具备真 GPU（DX11），Viewport3DX 启动初始化通过。渲染内容（点是否在动、帧率、内存）为交互/定性项，headless 无法自动确认，已逐条列明需用户在有 GPU 的交互环境实测。

## 10. 清理

- 已删除临时验证产物（build/test 日志）、结束遗留 `Sz3D.Presentation.WPF` 进程。
- 未遗留临时探针代码（阶段 D 正式结构直接实现，最小探针未单独落盘）。
