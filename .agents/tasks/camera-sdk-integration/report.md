# RVS 多厂家工业相机 SDK 集成：技术方案分析报告

> 只读调查。基线：分支 `feature-Dev`，HEAD `4ba4f09`。本报告未修改任何代码。
> 外部资料均附来源链接，内容为转述。

---

## 0. 结论先行（直接回答"是直接调用 SDK 还是有别的办法"）

1. 底层都绕不开厂商驱动/SDK。区别只在三件事：用哪一层 API（厂商专有 API，还是 GenICam/GenTL 通用标准）、SDK 跑在哪个进程（WPF 主进程内，还是独立相机服务进程）、上层怎么抽象（每个节点直接调 SDK，还是先过一层统一的相机抽象）。WPF 本身跟相机采集没关系。采集代码不应碰 WPF，WPF 只负责显示。
2. 推荐架构：统一抽象 + 每厂商一个适配器 + 按风险决定是否放到进程外。
   - 在契约层（目前是 `Sz3D.Core.Infrastructure/Contracts`）定义 `ICameraProvider`/`ICameraDevice` 和统一的帧类型 `ImageFrame`/`DepthFrame`。这层接口不关心实现跑在哪个进程。
   - 每家厂商一个 Provider 插件（海康 MVS、Basler pylon、大恒 Galaxy、图漾 camport3、Mech-Eye、Orbbec、RealSense……）。这些厂商都有 C# 封装或干净的 C API，直接用厂商 SDK 最快、最稳，不建议自己从零写 GenTL 消费者。
   - GenICam 作为参数命名标准（SFNC 名称：`ExposureTime`、`Gain`、`TriggerMode`…），所有 Provider 都按它对外暴露参数。另外留一个可选的通用 GenTL Provider，覆盖长尾的标准 GigE Vision/USB3 Vision 相机，不作为首发路径。
   - 节点不再自己开关设备。设备会话交给宿主侧的 `CameraManager` 统一持有，节点只按 `DeviceId` 引用设备。
   - 稳定性问题：原生 SDK 一旦访问违例（AccessViolation），.NET 进程直接退出，catch 不住；而且多家 SDK 的同名原生 DLL 在同一进程里会冲突。所以目标形态是独立的 `Sz3D.Backend.CameraHost` 进程（每家厂商一个进程实例），控制面走 gRPC（复用 AiService 的技术栈），大图像/点云数据走共享内存。第一阶段可以先在进程内跑 1~2 家成熟 SDK，因为接口不关心实现位置，以后迁到进程外不用改节点。
3. 仓库现状：还没有接入任何真实工业相机 SDK。有 OpenCV 的 USB 摄像头采集、模拟 2D/3D、一个 TCP 协议骨架，图漾/JZH 节点都是占位。也没有任何相机抽象接口，相机逻辑直接写在节点里。另外有几处现有基础设施会挡住真实相机接入，需要先补（见 §1.3）。
4. 需要你决策的事项（详见 §6）：首批支持哪几家（建议 2D 选海康，3D 选图漾或 Mech-Mind）；是否接受独立相机进程架构；图像端口是否从"PNG/JPEG 编码的 `byte[]`"改为原始像素的 `ImageFrame`。

---

## 1. 现状调查（证据）

### 1.1 相机相关代码清单

全部位于 `src/Sz3D.Plugins.Cameras/`，没有发现 `DllImport`/`LibraryImport`/`NativeLibrary` 的使用（全仓 grep 结果为空）。

| 文件 | 类 | 实际行为 | 是否真实硬件 |
|---|---|---|---|
| `Local2D/Camera2DConnectNode.cs` | `Camera2DConnectNode` | 用 OpenCvSharp 合成测试图案（渐变/棋盘/圆），编码为 PNG `byte[]` 输出到 `Image` 端口 | 否，模拟 |
| `Local2D/LocalCameraCaptureLoop.cs` | `LocalCameraCaptureLoop.RunAsync` | `new VideoCapture(index)` 打开 USB/本地摄像头，循环 `Read`，然后 `Cv2.ImEncode(".jpg")` 回调 | 是，但只支持 UVC/DirectShow 类摄像头，不是工业相机 |
| `Local3D/Camera3DConnectNode.cs` + `SimulatedPointCloudLoop.cs` | 模拟 500 万点点云流，3 缓冲环 | 否，模拟 |
| `TcpCamera/TcpCameraClient.cs` / `TcpCameraNode.cs` | 自定义示例协议（`"PCLD"` 魔数 + N×12 字节 XYZ），注释写明"占位/待替换" | 协议骨架；每次 `ExecuteAsync` 都会新建连接、采一帧、再断开 |
| `TyCamera/Percipio3DCameraNode.cs` | 图漾 camport3 | `SimMode=false` 时直接 `throw new NotImplementedException("真实相机 SDK 封装待实现。")` | 否 |
| `TyCamera/JzhCameraNodes.cs` | JZH 采集/保存/预处理/ROI/SetFeature | 全部是 `// TODO(JZH相机)` 占位 | 否 |
| `CameraPlugin.cs` | `CameraPlugin : INodePlugin` | 只登记了 Percipio 和 TCP 两个节点（Local2D/3D 靠反射发现） | — |

csproj 只引用了 `OpenCvSharp4` 和 `OpenCvSharp4.runtime.win`，并且设置了 `CopyLocalLockFileAssemblies=true`，让原生 DLL 跟着插件一起输出（`Sz3D.Plugins.Cameras.csproj`）。`docs/技术栈一览.md` 也记录了"相机 SDK：图漾 camport3……尚未接入"。

### 1.2 现有的相机"抽象"

目前只有两个面向 UI 的实时推流接收器，没有设备抽象：

- `Contracts/ILiveFrameSink.cs`：`void StartCapture(int cameraIndex)`，参数就是 OpenCV 设备索引。
- `Contracts/ILivePointCloudSink.cs`：`StartPointCloudStream(int pointCount, double amplitude, int seed)`，参数是模拟器专用的。
- 这两个接口由 UI 层的 `Presentation.WPF/Services/LiveCaptureService.cs`、`LivePointCloudService.cs` 实现，而它们直接 `using Sz3D.Plugins.Cameras.Local3D` 并调用 `SimulatedPointCloudLoop.RunAsync`/`LocalCameraCaptureLoop.RunAsync` 作为默认工厂。也就是说宿主程序在编译期就依赖了相机插件（`Sz3D.Presentation.WPF.csproj` 里 `ProjectReference` 了 `Sz3D.Plugins.Cameras`）。

这两个服务里的线程模型值得保留：后台循环在源头限速，加上 UI 侧 50 ms 丢帧闸、单路会话、非阻塞停止、`Dispatcher.InvokeAsync` 封送。真实相机的预览通道可以直接复用这套模式。

### 1.3 会挡住真实相机接入的现有基础设施问题

| # | 问题 | 证据 | 对相机集成的影响 |
|---|---|---|---|
| G1 | 插件隔离实际没有启用 | `NodeLibrary.ScanPlugins()` 对 `Sz3D.Plugins.*.dll` 调用 `Assembly.LoadFrom`，加载到默认上下文；`PluginLoader`/`PluginLoadContext`（可回收 ALC）写好了但没被任何地方引用；`MainWindow.OnRescanPlugins` 提示的是"重启生效" | 规则里说的"每个插件独立 ALC、可热重载"目前不成立。不过对原生 SDK 来说，就算启用了 ALC 也隔离不了原生 DLL（见 §2.3） |
| G2 | `PluginLoadContext` 没有覆写 `LoadUnmanagedDll` | `Plugins/PluginLoader.cs` 只覆写了 `Load` | 将来启用 ALC 后，插件私有目录里的厂商原生 DLL 要靠默认探测路径（应用目录/PATH）才能找到，容易出现 `DllNotFoundException`，或者加载到 PATH 里另一个版本 |
| G3 | UI 实际执行时在 UI 线程上续延，取消令牌没有接通 | `NodeEditorViewModel.ExecuteAsync` 第 588 行 `await node.Instance.ExecuteAsync(ctx, CancellationToken.None)`；技术栈文档 §5.3 写的是"同步算子会阻塞 UI" | 厂商 SDK 的 `GetImage(timeout)` 大多是同步阻塞调用，直接在节点里调会卡住界面，"停止"也没法取消采集 |
| G4 | 节点没有生命周期钩子 | `NodeBase.cs` 只有 `ExecuteAsync`/`Validate`，没有 `Initialize`/`Dispose` | 工业相机打开一次要几百毫秒到几秒（GigE 握手、下载 XML、配置），每次运行都开关不可行，需要宿主侧持有设备会话 |
| G5 | 图像端口类型是编码后的 `byte[]`（PNG/JPEG） | `Camera2DConnectNode` 的 `OutputPorts` 是 `typeof(byte[])`，`ImEncode(".png")` | 12 MP 的 Mono8/Bayer 原始帧每帧都编码 PNG，CPU 开销大（几十毫秒级）、会丢 16 位深度、也丢掉 Bayer/像素格式信息，不能作为工业相机的主通道 |
| G6 | `PointCloud` 没有组织结构和元数据 | `Models/DataModels.cs`：只有 SOA 的 `X/Y/Z/R/G/B/NX..`，没有 `Width/Height`、时间戳、坐标系/单位、内参 | 3D 相机输出的是有序点云/深度图，下游的 2D-3D 对应、手眼标定、ROI 都需要这些信息 |
| G7 | AiService 没有进程托管 | `Backend.AiService/Program.cs` 是独立的 Kestrel 服务；WPF 侧没有 `Process.Start` 拉起它（技术栈文档 §5.4 也写了"主程序不会自动拉起"） | "进程外"方案已有先例，但还缺子进程的拉起、健康检查、崩溃重启这一层，相机服务需要补上 |
| G8 | `Result<T>` 只有字符串错误 | `Common/Result.cs`：`Result<T>(bool IsSuccess, T? Value, string Error)` | 相机错误需要可分类（超时/设备丢失/被占用/参数越界），建议加错误码 |

---

## 2. 集成方式对比

### 2.1 四条路径概述

- (a) 进程内直接调用厂商 SDK：引用厂商的 .NET 封装 DLL（如 `MvCameraControl.Net.dll`、`Basler.Pylon.dll`、`GxIAPINET.dll`、`Intel.RealSense.dll`），或者自己用 `LibraryImport` P/Invoke 厂商的 C API（如图漾 camport3 是 C/C++ API：[percipioxyz/camport3](https://github.com/percipioxyz/camport3)）。
- (b) GenICam/GenTL 通用标准：GenICam 由 EMVA 维护，目标是不管 GigE Vision、USB3 Vision、CoaXPress 等哪种接口，都用同一套编程接口（[EMVA GenICam](https://www.emva.org/standards-technology/genicam/)）。厂商提供 GenTL Producer（`.cti`，导出标准 C 函数的 DLL），消费者通过 `GENICAM_GENTL64_PATH` 找到它（参见 [roboception 驱动 README](https://github.com/roboception/rc_genicam_driver_ros2/blob/master/README.md)）。开源消费者 Harvester 是 Python 库，返回 numpy 数组（[genicam/harvesters](https://github.com/genicam/harvesters)），.NET 下没有现成的官方开源等价物。
- (c) 进程外隔离：独立的 CameraHost 进程加载厂商 SDK，控制面用 gRPC，数据面用共享内存（或 gRPC 流）。
- (d) 3D 相机厂商自带的 SDK 或网络 API：本质上属于 (a) 或 (c) 的一个特例，但特点不同（见 §2.4）。

### 2.2 对比总表

| 维度 | (a) 进程内厂商 SDK | (b) GenTL 通用消费者 | (c) 进程外 CameraHost | (d) 3D 厂商 SDK |
|---|---|---|---|---|
| 稳定性（原生崩溃是否拖垮 WPF） | 会。.NET Core 起 `AccessViolationException` 这类"损坏状态异常"默认捕获不到，进程直接退出；SDK 内部线程崩溃也一样 | 会（同样在进程内，且 `.cti` 质量参差） | 不会。只有 CameraHost 进程挂掉，WPF 收到 gRPC 断开后提示，可自动重启该进程 | 取决于部署位置；3D SDK 依赖重（CUDA/OpenCV/PCL 等），风险偏高 |
| 性能 | 最好：SDK 回调里直接拿到缓冲区指针，复制一次到托管缓冲区（12 MP Mono8 约 12 MB，复制约 2~5 ms 量级，估算） | 同 (a) | 多一次跨进程传输。共享内存方案：SDK 缓冲区 → 共享内存（一次复制），WPF 端可直接映射读取或再复制一次；gRPC 传大块数据要序列化，按经验每帧几十 MB 会有明显延迟，只适合控制面和小数据 | 点云 5~600 万点 ×（12 B XYZ + 3 B RGB）≈ 75~90 MB/帧，跨进程必须走共享内存 |
| x64/.NET 10 兼容 | 要逐家核实。纯托管 P/Invoke 封装（目标 .NET Framework/AnyCPU）通常能在 .NET 10 上运行；C++/CLI 混合程序集如果是为 .NET Framework 编译的，不能在 .NET Core/.NET 10 加载 | `.cti` 是 C ABI，没有托管兼容问题 | 宿主进程可以单独选目标框架（甚至 .NET Framework 4.8 或 C++），彻底绕开兼容问题 | Orbbec 有面向 .NET 8+ 的新封装（[OrbbecSDK_DotNet](https://github.com/orbbec/OrbbecSDK_DotNet)）；RealSense C# 封装是 P/Invoke，支持 .NET Core CLI 构建（[librealsense csharp](https://github.com/IntelRealSense/librealsense/blob/master/wrappers/csharp)）；Mech-Eye API 官方支持 C++/C#/Python（[Mech-Mind GitHub](https://github.com/MechMindRobotics)） |
| 原生 DLL 与 ALC | 有问题：原生 DLL 按进程加载，ALC 卸载不了它；多家 SDK 带同名但不同版本的依赖（GenApi/GCBase、log4cpp、libusb、OpenCV、FFmpeg 等）时，先加载的版本生效，后加载的 SDK 可能出现入口点缺失或崩溃 | 一样有冲突：各家 `.cti` 往往各自带一份 GenApi 运行时 | 没有冲突：一家厂商一个进程，各自的 DLL 搜索路径独立 | 同 (a)/(c) |
| 热重载 | 托管部分理论上可以卸载，原生部分不行；厂商 SDK 通常还有全局初始化/反初始化（如 `MV_CC_Initialize`、`PylonInitialize`），在同一进程里反复初始化不一定可靠 | 同左 | 可以：杀掉并重启相机进程就等于完整热重载 | 同 (c) |
| 授权/驱动 | 必须在目标机安装厂商运行时/驱动（GigE 过滤驱动、USB3 驱动）；部分 3D/高级功能需要授权 | 仍然要装厂商的 `.cti`/驱动；多家 GigE 过滤驱动同时装可能互相影响（现场常见问题，需逐家验证） | 同 (a)，但安装器可以按厂商拆组件 | Mech-Eye、Photoneo 需要装各自的 SDK/Control 服务 |
| 多相机并发与回调线程 | SDK 回调在 SDK 自己的线程上，回调里必须尽快复制后返回（否则阻塞 SDK 的缓冲队列、丢帧），不能在回调里碰 UI | 同左，GenTL 是事件/等待缓冲区模型 | 回调线程问题留在相机进程内部；对 WPF 只暴露"帧就绪"事件 | 3D 相机多为"触发后一次返回整帧"，一般是同步调用（几百 ms~数秒），必须放到后台线程 |
| 开发量 | 每家 4~8 人日（有 C# 封装时最快） | 自己写 GenTL 消费者 + GenApi XML 解析，工作量大（20~40 人日以上，GenApi 节点语义复杂），或者采购商业 SDK | 一次性基础设施 10~15 人日，之后每家只写适配器 | 每家 5~8 人日 |
| 覆盖面 | 只覆盖本家相机 | 覆盖所有合规的 GigE Vision/USB3 Vision 设备，但厂商私有功能（如 3D 处理、标定、HDR 合成）一般不通过标准接口暴露 | 与实现无关 | 只覆盖本家相机 |

### 2.3 AssemblyLoadContext 与原生 SDK 的具体问题

1. ALC 只能卸载托管程序集。官方文档说的是卸载 ALC 时卸载其中加载的程序集（[Microsoft Learn: unloadability](https://learn.microsoft.com/en-gb/dotnet/standard/assembly/unloadability)），原生 DLL 一旦通过 `LoadLibrary` 进入进程就会常驻。再加上厂商 SDK 的全局状态和后台线程，带原生 SDK 的插件热重载实际上不可行。
2. 原生依赖解析：插件 ALC 需要覆写 `LoadUnmanagedDll`，用 `AssemblyDependencyResolver.ResolveUnmanagedDllToPath` 或 `NativeLibrary.Load` 指向插件目录（当前 `PluginLoadContext` 没有覆写，见 G2）。但厂商 SDK 内部再 `LoadLibrary` 它自己的二级依赖时，走的是 Win32 搜索顺序，不经过 ALC。这时只能靠 `SetDllDirectory`/`AddDllDirectory` 或者把厂商运行时目录加进 PATH，而这两者都是进程级全局设置，多家厂商会互相影响。另外，从父 ALC 回退原生库解析也没有公开 API（[dotnet/runtime#13472](https://github.com/dotnet/runtime/issues/13472)）。
3. 同名 DLL 冲突：同一进程里，同名模块只会加载一份。如果海康 MVS 和另一家 SDK 都依赖 `GenApi_MD_VC141_v3_x.dll` 之类同名文件但版本不同，结果取决于加载顺序。这是进程内多厂商方案最大的隐患，也是推荐"一家厂商一个进程"的主要理由。

### 2.4 3D 相机厂商 SDK 的特点

| 厂商 | 接口形态 | 要点 |
|---|---|---|
| 图漾 Percipio（camport3，即现有 `TyCamera`） | C/C++ API（[camport3](https://github.com/percipioxyz/camport3)）；另有面向 Halcon 的 GenTL Producer（[camport3_halcon_gentl](https://github.com/percipioxyz/camport3_halcon_gentl)） | 输出深度图、彩色、IR，点云由 SDK 根据内参转换；用 `LibraryImport` 自己封装 C API 难度适中，属于"干净 C ABI"，适合进程内 |
| Mech-Mind（Mech-Eye API） | C++/C#/Python，同时提供 GenICam 接口（[Mech-Mind GitHub](https://github.com/MechMindRobotics)、[C# samples](https://github.com/MechMindRobotics/mecheye_csharp_samples)） | 网络相机；单次采集 2D+深度+点云；社区里有"C# 封装与原生 DLL 版本不一致"导致的问题（[社区帖](https://community.mech-mind.com/t/topic/4715)），说明 SDK 版本必须锁定 |
| Photoneo（PhoXi Control） | 官方建议用 GigE Vision 对接，GenTL 支持在 2023-11-20 之后停止更新（[3rd Party Drivers](https://www.photoneo.com/zh-hant/downloads/3rd-party-drivers/)、[GigE Vision for 3D](https://www.photoneo.com/gige-vision-for-3d-cameras/)） | 需要后台运行 PhoXi Control 服务；适合走通用 GigE Vision 路径或厂商 API |
| Intel RealSense | `realsense2.dll` + `Intel.RealSense.dll`，P/Invoke 绑定（[librealsense csharp](https://github.com/IntelRealSense/librealsense/blob/master/wrappers/csharp)） | USB；同时提供点云和深度对齐等合成流；偏消费/科研级 |
| Orbbec | OrbbecSDK v2；新 .NET 封装面向 .NET 8+，旧的 .NET Framework 封装只修 bug（[OrbbecSDK_DotNet](https://github.com/orbbec/OrbbecSDK_DotNet)、[Releases](https://github.com/orbbec/OrbbecSDK_DotNet/releases)） | 对 .NET 10 最友好的一家 |

共性：3D 相机多为"一次触发 → 几百毫秒~数秒后一次性返回 2D+深度+点云"，帧率低但单帧数据大（几十到上百 MB），而且基本都会提供厂商自己的内参/外参。所以 3D 适配器的主接口应当是 `CaptureAsync(timeout, ct)`，不是高速连续流。

### 2.5 2D 工业相机厂商 SDK 的特点

- Basler pylon：提供 C、C++、.NET（仅 Windows）、Python API（[pylon API](https://docs.baslerweb.com/pylonapi/)），.NET API 基于 C++ API 构建（[pylon.NET](https://ja.docs.baslerweb.com/pylonapi/net/)）。
- 海康 MVS：常见做法是引用 `MvCameraControl.Net.dll`（社区示例：[HKCameraDev](https://github.com/BelievingHeart/HKCameraDev)），下载入口为 [海康机器人下载中心](https://www.hikrobotics.com/en/machinevision/service/download)。它在 .NET 10 下的兼容性需要用实际 SDK 版本验证。MVS 安装包据了解也附带 GigE/U3V 的 GenTL Producer，可以作为 (b) 路径的候选 Producer（需要装机核实）。
- 大恒 Galaxy：提供 `GxIAPINET` .NET 封装（需装机核实目标框架）。
- 共性：都支持"连续采集 + 回调/取图"和"软/硬触发"两种模式，参数基本遵循 SFNC 命名。适配器的主要工作是做映射。

---

## 3. 推荐架构

### 3.1 分层图

```
┌─────────────────────── WPF 主进程 (Sz3D.Presentation.WPF) ───────────────────────┐
│ Views: 2D 视图 / 3D 视图（Viewport3DX）/ 设备管理面板 / 参数面板                │
│ ViewModels: CameraManagerViewModel（ObservableCollection<CameraDeviceInfo>）     │
│ Services: LiveCaptureService（复用现有限频+封送模式，改为订阅 ICameraDevice）    │
├──────────────────────────────────────────────────────────────────────────────────┤
│ 节点: CameraGrabNode / Camera3DCaptureNode / CameraSetParameterNode / Trigger   │
│        ── 只持有 DeviceId，经 INodeExecutionContext.Cameras 拿设备 ──            │
├──────────────────────────────────────────────────────────────────────────────────┤
│ Core 契约: ICameraProvider / ICameraDevice / ImageFrame / DepthFrame / CameraError│
│ Core 服务: CameraManager（会话池、按序列号复用、生命周期、断线重连）             │
├─────────────────────────────┬────────────────────────────────────────────────────┤
│ 进程内 Provider（低风险）    │ RemoteCameraProvider（gRPC 客户端 + 共享内存读取）  │
│  - Percipio(LibraryImport)  │        ▲ gRPC 控制面 / MemoryMappedFile 数据面     │
│  - Simulated(现有模拟)      │        │                                            │
└─────────────────────────────┴────────┼────────────────────────────────────────────┘
                                       │
          ┌────────────────────────────┴───────────────────────────┐
          │ Sz3D.Backend.CameraHost.exe --provider=hik   (进程 1)   │
          │ Sz3D.Backend.CameraHost.exe --provider=mechmind (进程 2)│ … 每厂商一个进程
          │   内部同样实现 ICameraProvider，加载厂商 SDK           │
          └────────────────────────────────────────────────────────┘
```

关键点：进程内和进程外的 Provider 实现同一个 `ICameraProvider`。一家厂商放在哪个进程是部署配置（例如 `./config/cameras.json`），不是代码结构，可以随时调整。

### 3.2 进程外隔离的判定标准（满足任意一条就放进 CameraHost）

1. SDK 有原生依赖与其他已接入厂商同名（GenApi/GCBase/OpenCV/FFmpeg/libusb 等）或版本冲突。
2. .NET 封装是 .NET Framework 版本的 C++/CLI 混合程序集，在 .NET 10 上无法加载。
3. 现场或测试中出现过访问违例、句柄泄漏、反初始化后再初始化失败。
4. SDK 要求特殊进程环境：x86、STA、特定 CUDA/VC 运行时、管理员权限、独占 PATH。
5. 3D 相机且单帧大于 50 MB，又需要与 AI 推理并行（隔离后可以单独控制内存峰值和优先级）。

全部不满足的（例如只有一家图漾 camport3 的纯 C API，或者 Orbbec .NET 8+ 封装），可以进程内运行。

### 3.3 契约接口草图（建议放在 `Sz3D.Core.Infrastructure/Contracts/Cameras/`）

```csharp
namespace Sz3D.Core.Infrastructure.Contracts.Cameras;

/// <summary>相机类别。</summary>
public enum CameraKind { Area2D, Depth3D }

/// <summary>相机操作错误分类，用于 UI 提示与重连策略。</summary>
public enum CameraErrorCode { None, NotFound, AccessDenied, Timeout, DeviceLost, InvalidParameter, SdkError, NotSupported }

/// <summary>带错误码的相机操作结果（补充现有仅含字符串的 Result&lt;T&gt;）。</summary>
public sealed record CameraResult<T>(bool IsSuccess, T? Value, CameraErrorCode Code, string Error)
{
    public static CameraResult<T> Ok(T value) => new(true, value, CameraErrorCode.None, "");
    public static CameraResult<T> Fail(CameraErrorCode code, string error) => new(false, default, code, error);
}

/// <summary>枚举得到的设备描述（不打开设备）。</summary>
public sealed record CameraDeviceInfo(
    string DeviceId,        // "{ProviderId}:{SerialNumber}"，写入 .sz3d 的稳定引用
    string ProviderId,      // 如 "hik.mvs"、"basler.pylon"、"percipio.camport3"
    string Vendor,
    string Model,
    string SerialNumber,
    string Transport,       // "GigE" / "USB3" / "Network"
    string? IpAddress,
    CameraKind Kind,
    bool IsAccessible);     // false = 被其它进程占用或网段不对

/// <summary>相机提供者——一个厂商 SDK 一个实现。</summary>
public interface ICameraProvider : IAsyncDisposable
{
    /// <summary>提供者标识，与 DeviceId 前缀一致。</summary>
    string ProviderId { get; }

    /// <summary>初始化厂商 SDK（全局一次）。</summary>
    /// <param name="cancellationToken">取消信号。</param>
    /// <returns>SDK 不可用（未安装运行时）时返回失败，不抛异常。</returns>
    Task<CameraResult<bool>> InitializeAsync(CancellationToken cancellationToken);

    /// <summary>枚举当前可见的设备。</summary>
    Task<CameraResult<IReadOnlyList<CameraDeviceInfo>>> DiscoverAsync(TimeSpan timeout, CancellationToken cancellationToken);

    /// <summary>打开设备并返回会话；同一设备重复打开由 CameraManager 负责去重。</summary>
    Task<CameraResult<ICameraDevice>> OpenAsync(string deviceId, CancellationToken cancellationToken);
}

/// <summary>已打开的设备会话。</summary>
public interface ICameraDevice : IAsyncDisposable
{
    CameraDeviceInfo Info { get; }
    bool IsConnected { get; }

    /// <summary>设备掉线/恢复等状态变化（在后台线程触发，订阅方自行封送 UI）。</summary>
    event EventHandler<CameraStateChangedEventArgs>? StateChanged;

    /// <summary>读取参数（SFNC 名称，如 "ExposureTime"、"Gain"、"TriggerMode"）。</summary>
    Task<CameraResult<CameraParameter>> GetParameterAsync(string name, CancellationToken cancellationToken);

    /// <summary>写入参数；越界/只读返回 InvalidParameter。</summary>
    Task<CameraResult<bool>> SetParameterAsync(string name, CameraParameterValue value, CancellationToken cancellationToken);

    /// <summary>列出设备支持的参数元数据（类型、范围、步进、枚举项、访问模式），供属性面板动态生成。</summary>
    Task<CameraResult<IReadOnlyList<CameraParameter>>> ListParametersAsync(CancellationToken cancellationToken);

    /// <summary>
    /// 单次采集：若处于软触发模式则下发软触发，然后等待下一帧。
    /// 2D 返回 ImageFrame；3D 返回 Frame3D（含深度/点云/彩色）。
    /// </summary>
    Task<CameraResult<CameraFrame>> CaptureAsync(TimeSpan timeout, CancellationToken cancellationToken);

    /// <summary>连续采集流（预览/高速）；有界通道，满时丢弃最旧帧。</summary>
    IAsyncEnumerable<CameraFrame> StreamAsync(CancellationToken cancellationToken);
}

/// <summary>参数值（判别联合的简化写法）。</summary>
public abstract record CameraParameterValue
{
    public sealed record Int(long Value) : CameraParameterValue;
    public sealed record Float(double Value) : CameraParameterValue;
    public sealed record Bool(bool Value) : CameraParameterValue;
    public sealed record Enum(string Value) : CameraParameterValue;
    public sealed record Command : CameraParameterValue;   // 如 TriggerSoftware
}

/// <summary>参数元数据 + 当前值。</summary>
public sealed record CameraParameter(
    string Name, string DisplayName, CameraParameterValue Value,
    double? Min, double? Max, double? Increment,
    IReadOnlyList<string>? EnumEntries, bool IsWritable, string? Unit);

public sealed record CameraStateChangedEventArgs(string DeviceId, bool IsConnected, string Reason);
```

### 3.4 帧数据如何封装成 PortValue

```csharp
namespace Sz3D.Core.Infrastructure.Models;

/// <summary>像素格式（按 PFNC 命名，覆盖常见工业格式）。</summary>
public enum PixelFormat { Mono8, Mono10, Mono12, Mono16, BayerRG8, BayerGB8, BayerGR8, BayerBG8, RGB8, BGR8, Coord3D_C16, Coord3D_ABC32f }

/// <summary>所有相机帧的公共元数据。</summary>
public abstract class CameraFrame
{
    public required string DeviceId { get; init; }
    public required long FrameId { get; init; }
    public required long TimestampTicks { get; init; }   // 设备时间戳
    public DateTime HostTimeUtc { get; init; } = DateTime.UtcNow;
}

/// <summary>
/// 原始 2D 图像帧（未编码）。Pixels 在构造后不得修改——不可变约定，
/// 下游算子需要修改时自行复制。下游显示时由 UI 层按 PixelFormat 转 BitmapSource。
/// </summary>
public sealed class ImageFrame : CameraFrame
{
    public required int Width { get; init; }
    public required int Height { get; init; }
    public required int Stride { get; init; }
    public required PixelFormat Format { get; init; }
    public required ReadOnlyMemory<byte> Pixels { get; init; }
}

/// <summary>3D 采集结果：深度 + 有序点云 + 可选纹理，附内参。</summary>
public sealed class Frame3D : CameraFrame
{
    public ImageFrame? Texture { get; init; }          // 彩色/灰度纹理
    public ImageFrame? Depth { get; init; }            // Mono16/Coord3D_C16，单位见 DepthScale
    public float DepthScale { get; init; } = 1f;       // 深度值 → mm
    public required PointCloud Cloud { get; init; }    // 复用现有 SOA 类型
    public int OrganizedWidth { get; init; }           // 有序点云宽高；0 表示无序
    public int OrganizedHeight { get; init; }
    public double[]? Intrinsics { get; init; }         // fx, fy, cx, cy
}
```

设计要点：

- 只复制一次：SDK 回调里把厂商缓冲区复制到托管数组（或 `ArrayPool`/`MemoryPool` 租用的缓冲区）后立刻归还给 SDK。之后整个流程只传引用，符合"不可变 `PortValue`、引用传递"的既有原则。12 MP 帧一次复制只需毫秒级，不建议为了零拷贝把 SDK 缓冲区的生命周期暴露给下游节点（SDK 缓冲池很小，下游一慢就会让 SDK 丢帧）。
- 兼容现有 `byte[]` 端口：新增一个 `ImageFrame → byte[](PNG)` 转换节点，或者在 `PortTypeRegistry` 注册隐式转换，保证现有的灰度等 2D 算子还能用。长期应把 2D 算子的输入切到 `ImageFrame`（需要你决策，见 §6）。
- 跨进程：`RemoteCameraProvider` 收到"帧就绪"（gRPC 服务端流里的 `FrameReady{slot, width, height, format, size}`）后，从 `MemoryMappedFile` 环形槽复制到本进程的 `byte[]`，构造 `ImageFrame`，再发一个 `ReleaseSlot`。复制一次换来生命周期简单，CameraHost 崩溃时也不会留下悬挂指针。

### 3.5 线程与数据流

```
SDK 回调线程 ──复制──▶ Channel<CameraFrame>(bounded, DropOldest)  ← 设备会话内部
                               │
           ┌───────────────────┴─────────────────────┐
           ▼                                         ▼
 节点执行（后台 Task）                       预览订阅者 LiveCaptureService
 CameraGrabNode.ExecuteAsync:               StreamAsync → 限频(50ms) →
   await device.CaptureAsync(timeout, ct)    Dispatcher.InvokeAsync → 2D/3D 视图
   ctx.SetOutput("Image", frame)
```

规则：

1. SDK 回调里只做复制和入队，不碰 UI，不跑算法，不抛异常（回调外层统一 try/catch 并记录日志）。
2. 所有阻塞的 SDK 调用（打开设备、3D 采集、同步取图）都放在 `Task.Run` 或专用线程上，通过 `cancellationToken` 中断等待。
3. 必须先修 G3：执行引擎要把 `CancellationToken` 传进去，节点运行不能在 UI 线程同步续延（可以改用已有的 `Core.Infrastructure/Execution/ExecutionEngine`，或者在 `NodeEditorViewModel.ExecuteAsync` 里用 `Task.Run` 包住每个节点），否则 3D 相机 1~3 秒的采集会冻结界面。
4. 多相机：每个设备会话有自己的通道。多台相机同步采集用 `Parallel` 节点（`NodeExecutionMode.Parallel` 已存在）同时 `CaptureAsync`；硬件同步触发靠 `TriggerSource=Line0` 等参数，不靠软件。

### 3.6 设备发现、会话和参数的统一方式

- `CameraManager`（Core 服务，宿主持有单例）：启动时加载 `./config/cameras.json` 里启用的 Provider，统一执行 `DiscoverAsync`；按 `DeviceId` 维护会话池（打开一次，多个节点和预览共享，引用计数）；监听 `StateChanged` 做断线重连（指数退避）；新建/加载项目和退出应用时统一 `DisposeAsync`。通过 `INodeExecutionContext` 新增的 `ICameraRegistry? Cameras` 属性提供给节点，这和现有的 `LiveFrameSink`/`LivePointCloudSink` 可空属性模式一致。
- 节点参数：节点上只存 `[NodeParameter] string DeviceId` 和少量关键参数（`ExposureTime`、`Gain`、`TriggerMode`），这些写进 `.sz3d`。执行时如果和设备当前值不一致就 `SetParameterAsync`。高级参数由设备管理面板根据 `ListParametersAsync` 返回的元数据动态生成编辑器；另外保留一个通用 `CameraSetParameterNode(Name, Value)`，替代现有的 `TySetFeatureNode` 占位。
- 参数命名：统一用 GenICam SFNC 名称和单位（`ExposureTime` 单位 µs，`Gain` 单位 dB），Provider 负责映射到厂商名称（例如部分 SDK 用整数 Gain 档位）。
- 设备丢失：`.sz3d` 引用的 `DeviceId` 找不到时，节点返回 `CameraErrorCode.NotFound` 并记录错误，这和现在"未知 TypeId 跳过并告警"的风格一致；可选的 `SimulateWhenMissing` 参数沿用现有 `SimMode` 的降级思路。

### 3.7 错误处理

- 所有接口返回 `CameraResult<T>`，只有编程错误（参数为 null 等）才抛异常，这符合 coding-standards 的"业务操作返回 Result"。
- Provider 内部捕获厂商异常和错误码（如 MVS 的 `MV_E_*`、pylon 的 `GenericException`），转换成 `CameraErrorCode`，同时把原始错误码写进 `Error` 文本和日志。
- 进程内 SDK 的访问违例无法捕获，这就是 §3.2 判定标准存在的意义。进程外时，`RemoteCameraProvider` 把 gRPC `Unavailable` 映射为 `DeviceLost`，由 `CameraHostSupervisor` 重启子进程后重新打开会话。

### 3.8 GenICam 通用路径的定位

- 首发不建议自研 .NET GenTL 消费者。GenTL C API（`GCInitLib`/`TLOpen`/`DevOpen`/`DSStartAcquisition`…）用 `LibraryImport` 封装不难，难的是 GenApi XML 节点图（SwissKnife、Converter、选择器、缓存、依赖失效），要做完整得付出大量工作。
- 如果确实要"一套代码驱动多家"，可选：(1) 采购商业 GenTL 消费者 SDK（如 Stemmer CVB、Balluff/MATRIX VISION mvIMPACT Acquire、Euresys eGrabber，都有 .NET 接口，授权和价格需要询价核实）；(2) 只实现"GenTL 取流 + 少量 SFNC 标准寄存器"的精简消费者，覆盖曝光、增益、触发、像素格式就够了；(3) 把 Python Harvester 放进 CameraHost（Python 进程），作为长尾兼容通道。建议放到第二阶段以后再评估。

---

## 4. 落地步骤与工作量粗估

| 阶段 | 内容 | 粗估（人日） | 依赖 |
|---|---|---:|---|
| P0 基础修复 | G3 执行改为后台 + 接通取消；G4 宿主侧会话生命周期；G2 `LoadUnmanagedDll`（如果继续推进 ALC） | 3~5 | — |
| P1 契约与模拟 | §3.3/§3.4 接口与帧类型、`CameraManager`、`ICameraRegistry` 注入、把现有模拟 2D/3D 改写成 `SimulatedCameraProvider`；`ImageFrame→byte[]` 转换节点；xUnit + FsCheck（会话池引用计数、通道丢帧语义） | 6~8 | P0 |
| P2 首个 2D 厂商（建议海康 MVS，进程内） | Provider：枚举、打开、参数、软/硬触发、回调取流；`CameraGrabNode`；预览接入 `LiveCaptureService` | 5~7 + 真机联调 3 | P1 |
| P3 首个 3D 厂商（图漾 camport3 `LibraryImport`，或 Mech-Eye C#） | `Frame3D`、有序点云、内参；替换 `Percipio3DCameraNode` 占位 | 6~8 + 真机联调 3~5 | P1 |
| P4 设备管理 UI | 设备列表、动态参数面板、连接状态（MVVM，`ObservableCollection`） | 5~7 | P1 |
| P5 进程外 CameraHost | 新项目 `Sz3D.Backend.CameraHost`（gRPC proto `camera.proto`、共享内存环形槽、`RemoteCameraProvider`、`CameraHostSupervisor` 拉起/心跳/重启），安装器按厂商拆分组件 | 10~15 | P1；第二家 SDK 进来前完成 |
| P6 其余每家厂商 | Basler/大恒/Orbbec/RealSense/Mech-Mind/Photoneo 等 | 每家 4~8 + 联调 2~3 | P1（进程外的还依赖 P5） |
| （可选）P7 GenTL 通用 Provider | 精简消费者或商业 SDK 集成 | 15~40 | P5 |

首批（P0~P4，一家 2D 加一家 3D，进程内）约 28~40 人日，含真机联调。加上进程外基础设施 P5 约 40~55 人日。现有工数文档里"相机算子 + camport3 封装 + 模拟相机 15 人日（联调另算）"只覆盖一家，并且没有包含抽象层和基础修复（`docs/RVS功能梳理与工数估算.md` §工数表）。

---

## 5. 风险点

1. 原生崩溃拖垮主进程：进程内阶段要严格限制 SDK 的数量和种类；`CrashLogger` 要能记录崩溃前最后的 SDK 调用（建议在 Provider 里加调用轨迹日志）。
2. 驱动与运行时冲突：多家 GigE 过滤驱动和 USB3 驱动同时安装，可能出现设备被某家驱动独占、其他 SDK 看不到。部署前要按目标厂商组合在干净机器上逐一验证。
3. SDK 版本漂移：托管封装和原生 DLL 版本必须一致（Mech-Mind 社区已有案例）。建议在安装器里锁定版本，启动时检查版本号并写日志。
4. .NET 10 兼容性：每家 .NET 封装要先用最小控制台程序在 net10.0-windows x64 上做冒烟测试（枚举加取一帧），确认不是 .NET Framework 的 C++/CLI 程序集。不兼容的直接按 §3.2 放进进程外（CameraHost 可以用 net48 编译）。
5. 大数据内存压力：500 万点以上的点云每帧约 75~90 MB，3D 采集叠加 AI 推理（gRPC 上限 64 MB，见 `Program.cs`）容易超限。点云送 AI 必须降采样或走共享内存。
6. 热重载预期：带原生 SDK 的插件在进程内无法真正热重载，只有进程外才能做到"重启相机服务等于重载"。这需要向用户说明，并调整规则文档中"插件可热重载"的表述范围。
7. 现有图像端口语义：改成 `ImageFrame` 会影响现有 2D 算子和 `.sz3d` 文件中端口类型的兼容性。

---

## 6. 需要你决策的事项

1. 首批厂商：建议 2D 先接海康 MVS（国内装机量大、资料多），3D 先接图漾 camport3（仓库已有 `TyCamera` 分类和占位节点）或 Mech-Mind。请确认实际项目中会用到的厂商和型号。
2. 是否接受进程外 CameraHost 架构：推荐接受，并在接入第二家厂商之前完成。如果暂不接受，就只能在进程内接 1~2 家依赖干净的 SDK，并接受"SDK 崩溃 = RVS 崩溃"的风险。
3. 图像端口类型：是否把 2D 算子主通道从 PNG/JPEG `byte[]` 改为原始像素的 `ImageFrame`（推荐）。如果改，现有灰度等算子要随之适配，同时提供 `byte[]` 兼容转换节点。
4. GenICam 通用路径：首发是否需要"任意 GenICam 相机即插即用"。需要的话，要评估商业 GenTL SDK 的授权成本；不需要的话，放到 P7。
5. 契约位置：规则文档说契约在独立的 `RVS.PluginContract` NuGet 包，但实际在 `Sz3D.Core.Infrastructure` 里（技术栈文档 §5.2 已指出）。相机契约是先放在现有位置，还是借这次机会拆出独立契约程序集？
6. 插件加载：是否借这次机会把 `NodeLibrary` 切到 `PluginLoader`（ALC 隔离）。注意它对原生 SDK 没有隔离作用，主要价值在托管依赖版本隔离。

---

## 7. 参考来源

- EMVA GenICam 概述：https://www.emva.org/standards-technology/genicam/
- GenTL 规范 1.6：https://www.emva.org/wp-content/uploads/GenICam_GenTL_1_6.pdf
- Harvester（Python GenTL 消费者）：https://github.com/genicam/harvesters
- GenTL Producer 路径环境变量示例：https://github.com/roboception/rc_genicam_driver_ros2/blob/master/README.md
- Basler pylon API 总览：https://docs.baslerweb.com/pylonapi/ ；pylon.NET：https://ja.docs.baslerweb.com/pylonapi/net/
- 海康机器人下载中心：https://www.hikrobotics.com/en/machinevision/service/download ；社区封装示例：https://github.com/BelievingHeart/HKCameraDev
- 图漾 camport3：https://github.com/percipioxyz/camport3 ；GenTL for Halcon：https://github.com/percipioxyz/camport3_halcon_gentl
- Mech-Mind：https://github.com/MechMindRobotics ；C# 示例：https://github.com/MechMindRobotics/mecheye_csharp_samples ；版本不一致案例：https://community.mech-mind.com/t/topic/4715
- Photoneo GigE Vision：https://www.photoneo.com/gige-vision-for-3d-cameras/ ；第三方驱动/GenTL 停更说明：https://www.photoneo.com/zh-hant/downloads/3rd-party-drivers/
- Intel RealSense C# 封装：https://github.com/IntelRealSense/librealsense/blob/master/wrappers/csharp
- Orbbec .NET 封装：https://github.com/orbbec/OrbbecSDK_DotNet
- .NET 程序集可卸载性：https://learn.microsoft.com/en-gb/dotnet/standard/assembly/unloadability ；原生库解析回退问题：https://github.com/dotnet/runtime/issues/13472

Content was rephrased for compliance with licensing restrictions.

未验证项说明：海康 MVS / 大恒 Galaxy / Basler pylon 的 .NET 封装在 net10.0-windows 下能否直接加载、是否为 C++/CLI，本次没有装机验证；MVS 是否附带 GenTL Producer、各家原生依赖的具体同名 DLL 清单，也需要装机核实。性能数字（复制耗时、帧大小）是按分辨率估算的，不是实测值。
