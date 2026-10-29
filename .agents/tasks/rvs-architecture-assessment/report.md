# Sz3D / RVS 架构评估与对标图漾 RVS 的项目周期估算

> 评估方式：只读。逐个阅读 `d:\kiro\Sz3D` 下的源码、工程文件、`.agents/tasks/*` 的验证记录和 `docs/RVS功能梳理与工数估算.md`，本地跑了构建和测试，并查阅了图漾 RVS 的公开文档。
> 标注约定：**【已核实】** = 读过代码或跑过命令确认；**【推测】** = 根据公开资料或经验推断，代码里没法直接验证。
> 评估基线（HEAD `454c6eb`，工作区另有未提交改动，详见 §1.4）：src 约 8.2k 行 C#/XAML，tests 约 1.3k 行，共 19 个提交。

---

## 0. 结论先行

| 问题 | 结论 |
|---|---|
| 1. 现有架构是否满足做成图漾 RVS 级工程？ | **部分满足。** 分层方向和选型（Nodify / HelixToolkit.SharpDX / AvalonDock / 独立 gRPC AI 进程 / JSON 工程文件）是对的。但"内核"（执行引擎、类型系统、插件加载、控制流）现在还是原型，而且 UI 实际跑的是另一套简化执行逻辑，并不是 Core 里的引擎。 |
| 2. 够用吗？ | **不够用。** 123 个注册算子里真正有实现的大约 8~9 个，其余都是占位或直通。3D 算法库、标定、机器人协议、真机相机 SDK、控制流（分支/循环/子图）、运行态 HMI、权限、多语言都还没有。 |
| 3. 作为长期扩展的地基好不好？ | **方向好，地基还没浇完。** 优点：Core 不依赖 WPF，节点契约简洁，AI 进程隔离，SOA 点云布局。结构性风险集中在 6 个地方：执行模型和控制流语义、强类型大数据载体、插件契约和 ALC 真正落地、算法层的语言选型（C# 还是 C++ 原生核心）、`net10.0-windows` 全局锁死平台、可写目录和日志体系。这些越早改越便宜（见 §3.3）。 |
| 4. 周期 | 文档原估 338 人日 ≈ 17 人月（3 人 9~12 个月）。我认为它只够到"功能目录对齐的演示级原型"。要达到**产品级对标**（真机、精度、稳定性、方案模板），按 6~8 人团队算：**乐观 12 个月 / 常规 16~18 个月 / 保守 24 个月以上**，合计约 **75 / 110 / 170 人月**。已完成部分折算约 **2~2.5 人月**（主要是 UI 骨架、布局、序列化、安装包、PLY 和实时流演示）。 |

**一句话结论：部分满足。** 技术选型和分层可以继续用，但执行内核、数据类型和插件机制要在大规模写算子之前先重做加固；否则 100 多个算子写完再改契约，返工成本会成倍放大。

---

## 1. 现状核实（已实现到什么程度）

### 1.1 解决方案结构【已核实】

`dotnet sln d:\kiro\Sz3D\Sz3D.sln list`（注意：仓库里没有 `RVS.sln`，工作区规则里的 `RVS.*` 命名和实际的 `Sz3D.*` 对不上）：

| 项目 | 行数 | 实际内容 |
|---|---:|---|
| `src/Sz3D.Core.Infrastructure` | 772 | 契约（`INodePlugin`、`NodeBase`、`INodeExecutionContext`）、`GraphModel`、`ExecutionEngine`、`PluginLoader`、DTO、`PortValue`、`UndoRedoManager` |
| `src/Sz3D.Core.Operators` | 74 | 触发器 / 加载文件 / 条件分支 3 个节点 |
| `src/Sz3D.Plugins.Algorithms` | 2389 | 106 个算子，绝大多数是占位；真实实现的有 PLY 读取（407 行）、灰度转换、加载图片/点云、AI gRPC 客户端 |
| `src/Sz3D.Plugins.Cameras` | 838 | 本地 2D 摄像头（OpenCvSharp，真实）、模拟 3D 点云流、TCP 相机协议骨架、图漾/JZH 相机占位 |
| `src/Sz3D.Plugins.Robots` | 149 | 5 个机器人节点，**全部占位**（`ModbusTcpRobotNode` 里只有 `// TODO: NModbus 实现`，项目没有引用 NModbus 包） |
| `src/Sz3D.Backend.AiService` | 499 | gRPC 服务端，ONNX Session 管理，YOLO / MaskRCNN / KeyPoint 输出解析；**预处理是占位**（见 §2.11） |
| `src/Sz3D.Presentation.WPF` | 3486 | AvalonDock 主窗口、Nodify 画布、属性面板、2D/3D 视图、实时流服务 |
| tests ×5 | ~1300 | `Sz3D.Core.Operators.Tests` 是空项目 |

`Directory.Build.props` 把**所有项目**（包括 Core）都统一成 `net10.0-windows`。

### 1.2 构建与测试【已核实】

- `dotnet build Sz3D.sln`：编译通过，但 WPF 项目的复制步骤失败（MSB3027）。原因是 `Sz3D.Presentation.WPF.exe`（PID 31172）和 Visual Studio 正在运行，锁住了 bin 下的 DLL。这是环境问题，不是代码错误。为保持只读，我没有结束这些进程。
- 测试结果：
  - `Sz3D.Core.Infrastructure.Tests`：28/28 通过
  - `Sz3D.Plugins.Cameras.Tests`：22/22 通过
  - `Sz3D.Plugins.Algorithms.Tests`：9/10。失败的是 `PlyPointCloudReaderIntegrationTests.ParsesRealAssetFile_WhenPresent`，报 "Z 值域异常: [-0.778, 0.778]"。集成测试对真实资源文件的值域断言和当前资源不一致。
  - `Sz3D.Presentation.WPF.Tests`：因为同样的文件锁没能构建，未执行。
- FsCheck 属性测试、BenchmarkDotNet 基准：仓库里**都没有**（规则里列了，但没落地）。

### 1.3 已完成任务（`.agents/tasks/*`）【已核实】

`avalondock-layout`、`toolbox-split`、`oplist-filter`、`node-group-phase1`、`nodify-group-drag`、`camera2d-connect`、`camera3d-connect`、`ply-load-render`、`rvs-installer` 这些任务都是 **UI / 演示层**的工作。`camera3d-connect/verification.md` §8 明确写着："仅代码审查定性分析，未在真机做 600 万点压测"。也就是说，500 万点 ≥30 FPS 这项硬指标**还没验证过**。

`.kiro/specs/robot-vision-suite/tasks.md` 的 66 个任务全部是 `[ ]`，没有维护勾选状态，不能用它来判断进度。

### 1.4 未提交的工作区改动【已核实】

`git status` 显示 `ProjectDtos.cs`、`NodeEditorViewModel.cs`、`MainViewModel.cs`、`ProjectSerializer.cs`、`ParameterViewModel.cs` 等文件有未提交修改。本报告按当前工作区内容评估。

---

## 2. 逐层评估（问题 1）

### 2.1 节点图与执行引擎 —— **不满足（最关键的短板）**

**已核实：**

- **存在两套执行逻辑，UI 用的是简化版。** `Core.Infrastructure/Execution/ExecutionEngine.cs`（按 Wave 分层，支持 Parallel 节点、取消、进度事件）在 WPF 里**没有被引用**（grep 结果只有 `CrashLogger` 被用到）。真正执行的是 `Presentation.WPF/ViewModels/NodeEditorViewModel.ExecuteAsync`：一个 `foreach` 按拓扑序跑，用 `CancellationToken.None`，节点失败只记日志就继续往下跑。
- **执行实际发生在 UI 线程。** `MainViewModel.RunCommand` → `await Editor.ExecuteAsync(...)`，节点里的 `await` 续延都回到 UI 的 SynchronizationContext。同步节点（比如 `LoadPointCloudNode` 调 `PlyPointCloudReader.Read` 后返回 `Task.CompletedTask`）会**直接阻塞 UI**。这和规则里的"执行引擎在后台 Task 运行"不一致。
- **没有控制流语义。** `ConditionalNode` 只是把数据写到 True 或 False 端口，但没走的那一支下游节点**仍然会被执行**，然后 `GetInput` 拿到 null 抛出"输入端口没有数据"。没有"未激活/跳过"的标记，没有 ForEach / While / 子图，没有触发端口或执行端口。
- **Group 只是几何框。** `GroupModel` 只有 X/Y/Width/Height/Color，`GroupMembership` 按节点左上角坐标判断归属。没有 Group 端口，也不能作为可执行或可复用的子图。图漾 RVS 的 Group 是"嵌套成组形成完整项目程序流程"的单元（[认识 RVS](https://doc.percipio.xyz/rvs/latest/RVS_Install/rvs_introduce.html)）。
- **没有停止 / 单步 / 连续运行。** `StopCommand` 只停实时流，不取消图执行。`StepExecutionController.RunStepModeAsync` 是空壳（循环体只有注释）。没有"循环触发、持续运行"的生产模式。
- **`ExecutionEngine` 自身也有隐患：** Parallel 节点在 `Task.WhenAll` 里并发写同一个非线程安全的 `Dictionary`（`PortDataStore`）；`NodeExecutionContext.Log*` 走的是 `Console.WriteLine`；`Progress` 是空实现；`LiveFrameSink` 返回 null。
- **规模和复杂度：** `GraphModel` 的查询都是 `Connections.Where(...)` 线性扫描，`TopologicalOrder` 是 O(N·E)。几百个节点没问题，不是瓶颈。
- **实时性和确定性：** 没有节拍和超时控制，没有每节点超时，没有执行时间统计输出（`NodeCompleted` 事件在 UI 路径里不存在）。

**推测：** 图漾 RVS 的节点普遍带 start/finished 这类触发端口，同时支持数据流和事件流，常见的生产用法是"外部 TCP 指令触发 → 采集 → 识别 → 回传位姿"的循环。现有的纯数据流 DAG 模型撑不起这种用法。

### 2.2 插件体系 —— **部分满足（契约有了，隔离和热重载没落地）**

**已核实：**

- `PluginLoader`（可回收 ALC + `AssemblyDependencyResolver`）写好了，但**没有被使用**。实际在用的是 `Services/NodeLibrary.ScanPlugins()`：对输出目录下的 `Sz3D.Plugins.*.dll` 调 `Assembly.LoadFrom`，加载进默认上下文，然后反射 `AppDomain` 里的所有程序集。这样一来**不可能卸载或热重载**，也不扫描 `./plugins/`。
- WPF 工程用 `ProjectReference` 直接引用了 3 个插件工程（`Sz3D.Presentation.WPF.csproj`），`LivePointCloudService` 还直接 `using Sz3D.Plugins.Cameras.Local3D`。宿主和插件是**编译期耦合**的。
- `INodePlugin` 定义了，但**没有任何地方被消费**：`NodeLibrary` 不看 `INodePlugin.NodeTypes`，直接扫 `[NodeType]` 特性。
- `TypeId` 实际生成规则是 `$"{asm.GetName().Name}:{type.Name}"`（例如 `Sz3D.Plugins.Cameras:Camera3DConnectNode`），而规则要求的是 `"{PluginId}:{NodeTypeName}"`。程序集改名或类改名都会让已有 `.sz3d` 文件里的节点失效。
- 没有独立的 `RVS.PluginContract`（或 `Sz3D.PluginContract`）程序集。契约和引擎实现、DTO 混在 `Core.Infrastructure` 里，`INodeExecutionContext` 里还混进了 UI 专用的 `ILiveFrameSink` / `ILivePointCloudSink`。
- 空吞异常：`NodeLibrary` 里有 `catch { /* 插件加载失败不影响主界面 */ }`，`CrashLogger.Write` 里有 `catch { }`，违反编码规范。

### 2.3 数据类型系统 —— **不满足（大数据载体太弱）**

**已核实：**

- **图像用 `byte[]`（编码后的 PNG/JPG/BMP）在端口之间传递。** 每个 2D 算子都要解码一次再编码一次（`ImageCodec.Decode` / `EncodePng`），没有宽、高、步长、像素格式、深度图 16 位、ROI 这些元数据。工业视觉不能接受这种做法：每帧编解码多出几十毫秒，还会丢精度（深度图）。
- **`PointCloud`**（`Models/DataModels.cs`）用 SOA 布局（float[] X/Y/Z，可选 RGB 和法向），这是对的。但它是可变数组（`init` 只保护引用，数组内容仍可写），没有 organized（宽×高）结构，没有和深度图 / 彩色图的像素对应关系，没有单位和坐标系标识，没有内存池或原生内存。`SimulatedPointCloudLoop` 的三缓冲环复用数组，下游如果持有引用就会看到数据被改写，"不可变数据流"在这里不成立。
- **`Pose`** 只有 XYZ + Roll/Pitch/Yaw（度），没有约定欧拉角顺序，没有四元数或矩阵形式，没有坐标系或参考帧。机器人行业各家欧拉角约定不同（ZYX、XYZ、RxRyRz），这会直接导致标定和抓取出错。
- **`PortValue`** 定义了但没人用。端口里实际存的是裸 `object?`。
- **`PortTypeRegistry`** 写了但没接进连线逻辑。`GraphModel.Connect` 只做环检测，**不做类型校验**，`byte[]` 可以直接连到 `PointCloud` 输入。
- 缺少的类型：Mesh / 多边形、ROI / 几何体（盒、圆柱、平面）、变换矩阵、标定结果的标准化表示、`List<T>`（RVS 里大量算子是列表算子）、相机内参、机器人关节或 TCP 状态。

### 2.4 3D 可视化 —— **部分满足**

**已核实：**

- 选用 `HelixToolkit.Wpf.SharpDX` 3.1.2 + `Viewport3DX` + `PointGeometryModel3D`，`EffectsManager` 长期持有，复用 `Vector3Collection`（`PointCloudGeometryBuilder`）。这些做法正确。
- **LOD 或体素降采样没有实现**（全仓 grep `Voxel|LOD|降采样` 只命中占位节点 `DownsampleNode`，里面是 `// TODO(图像处理3D): 实现降采样`）。
- 几何构建是在 **UI 线程上逐点循环**（500 万次 `new Vector3` 写入集合）。50ms 限频只是兜底。帧率和内存**未经实测**（`camera3d-connect/verification.md` §8）。
- 没有位姿坐标轴（Pose gizmo）、Mesh、包围盒、多图层叠加，没有点选或测量，没有机器人和工具模型渲染（RVS 的"模型制作"章节依赖这些能力）。
- 2D 视图只能显示一张 `BitmapImage`，没有 overlay（检测框、轮廓、ROI 交互）。

### 2.5 相机 / 机器人设备抽象层 —— **不满足**

**已核实：**

- 没有设备抽象（比如 `ICameraDevice` / `IRobotDriver`、设备管理器、设备生命周期、断线重连、共享会话）。每个节点各自 `new` 自己的连接（`TcpCameraNode` 每次执行 `new TcpCameraClient`，`AiInferenceNode` 用的是节点级字段）。
- 图漾相机（camport3）：`Percipio3DCameraNode` 在非模拟模式下 `throw new NotImplementedException`；JZH 相机 5 个节点全部占位。
- 实时流通过 `ILiveFrameSink` / `ILivePointCloudSink` 实现，是"单路、写死"的特化接口，契约里还带着 `animationAmplitude` 这种模拟参数，没法扩展到多相机、多视图。
- 机器人：没有任何真实协议（没有 NModbus，没有 ABB / KUKA / FANUC / 埃斯顿等厂商的 TCP 协议），没有 MoveJ / MoveL 的真实下发。

### 2.6 标定体系 —— **不满足**

**已核实：** 标定相关的 13 个节点（`CalibrationNodes.cs` 12 个 + `EyeInHandCalibrationNode`）全部是占位，`EyeInHandCalibrationNode` 输出的是空的 `CalibrationResult`。`Plugins.Algorithms` **没有引用 OpenCvSharp**（只有 Cameras 插件引用了）。没有标定板检测、AX=XB 求解、误差评估、标定文件格式，也没有标定向导 UI。

**推测：** RVS 有独立的手眼标定工具，以及六轴和四轴（SCARA）两套标定流程（[RVS 技术文档首页](https://doc.percipio.xyz/rvs/latest/index.html)）。这部分是"算法 + 真机迭代 + 精度验证"三合一，工期很难压缩。

### 2.7 算法层 —— **不满足（还没决定技术路线）**

**已核实：**

- 没有引入任何点云库（PCL、Open3D 都没有），也没有 C++ 互操作工程。3D 分类 24 个节点、ICP、模板匹配 9 个、拆垛 9 个、表面 4 个、运动规划 4 个，全部占位。
- 2D 分类：12 个节点里只有"灰度转换"是真实实现，而且用的是 WPF 的 `System.Windows.Media.Imaging`（`Plugins.Algorithms.csproj` 里 `<UseWPF>true</UseWPF>`）。这意味着**算法插件依赖了 WPF**，后面没法做无界面运行或跨平台。

**推测：** 用纯 C# 写点云算法时，简单的逐点运算（变换、裁剪、体素滤波）配合 `System.Numerics` / `Vector<T>` 和 `Parallel.For` 能做到 C++ 的 50%~80%。但 KD-Tree 近邻、法向估计、RANSAC 分割、ICP / FPFH 配准、欧式聚类这些，自研成本高，成熟度也远不如 Open3D 和 PCL。图漾 RVS 底层就是 C++（它的二次开发路径是 Linux-C++ / Windows-C++ / Python）。

### 2.8 AI 服务 —— **部分满足（架构对，管线没通）**

**已核实：**

- 独立进程、Kestrel HTTP/2、`protos/inference.proto` 设计完整（LoadModel / ListModels / Infer / InferStream / Unload / Health，覆盖 YOLO、MaskRCNN、KeyPoint 和 Mask 输出），`ModelManager` 支持 CUDA 回退。这个隔离设计是整个仓库里最接近产品形态的部分。
- **但预处理是占位的：** `InferenceServiceImpl.RunInference` 里 `// TODO(预处理)`，构造的是**全零 `DenseTensor`**，完全忽略了 `request.ImageData`。也就是说当前推理结果和输入图像无关。
- `AiInferenceNode` 每次执行都调一次 `LoadModel`；`IsDisposed()` 的判断方式是"新建一个 client 来探测"；客户端不会自动拉起服务进程，也没有健康检查和重连。
- 项目只引用了 CPU 版的 `Microsoft.ML.OnnxRuntime`，注释里提到 GPU 版需要改包。没有标注工具，没有训练对接。

### 2.9 通讯层 —— **不满足**

**已核实：** `CommunicationNodes.cs` 15 个节点（TCP 服务器 / 客户端、Modbus、S7、十六进制收发）+ `TcpClientNode` 全部占位。没有长连接管理，没有"TCP 服务器收到指令就触发流程"的事件源模型。后者正是 RVS 产线最常见的集成方式，而且它依赖 §2.1 的控制流和触发机制。

### 2.10 工程文件与版本兼容 —— **部分满足**

**已核实：** `ProjectFile` 有 `FormatVersion = "1.0"`，节点、连线、分组、参数能往返（有 `ProjectDtoSerializationTests`），未知 `TypeId` 会跳过并告警，这些是好的。不足之处：

- 没有版本迁移器；`NodeDto` 里没有节点版本号（`NodeTypeAttribute.Version` 定义了但没持久化）。
- 参数一律字符串化；`CanvasLayoutDto` 和 `NodeParameters` 字段定义了但没写入。
- `TypeId` 绑定程序集名（见 §2.2）。
- 缺失插件时直接跳过节点和连线。没有按规则要求保留占位节点，**另存后会永久丢失**这些节点。

### 2.11 运行模式（开发态 vs 生产态 / HMI）—— **不满足**

**已核实：** 只有一个开发态窗口。没有运行态界面（简化 HMI、结果大屏、一键启停），没有无界面运行宿主，没有开机自动加载工程。

### 2.12 日志 / 诊断 —— **部分满足**

**已核实：**

- 全局异常捕获已接好（`App.xaml.cs` 里挂了 `DispatcherUnhandledException`、`UnhandledException`、`UnobservedTaskException`），写 `crash_*.log`。
- 运行日志只存在 UI 里的 `ObservableCollection<LogEntry>`：不落盘、没有上限，长时间运行会无限增长；`MainViewModel` 里还有 3 条写死的假日志。
- 没有 `Microsoft.Extensions.Logging` 之类的结构化日志，没有每个节点的耗时面板。
- **可写目录问题：** `CrashLogger` 和布局文件都写到 `AppContext.BaseDirectory`，而安装器 `installer/RVS.iss` 的 `DefaultDirName={autopf}\RVS` 指向 Program Files，`[Dirs]` 段没有授予写权限。普通用户运行时 logs、config、autosave 很可能写不进去（【推测】需要在非管理员账户下实测确认）。

### 2.13 权限 / 多语言 / 主题 —— **不满足**

**已核实：** 没有用户、角色、权限（工程师 / 操作员）。没有 `.resx` 资源（全仓 0 个），所有界面字符串都硬编码在 XAML 和 C# 里。`Themes/Light.xaml` 只有 8 行，是空壳。

### 2.14 部署安装 —— **基本满足**

**已核实：** Inno Setup 自包含安装包（`installer/RVS.iss`，分别发布主程序和 AiService）、`deploy/Install-RvsPrereqs.ps1`，安装包已产出（`installer/Output/RVS-Setup-1.0.0.exe`）。还缺：可写目录方案（见 §2.12）、相机驱动 / VC++ 运行库 / CUDA 依赖的打包、升级时迁移用户数据、授权加密（商业化通常需要）。

### 逐层汇总

| 层 | 现状 | 满足度 |
|---|---|---|
| 画布编辑（Nodify） | 增删、连线、环检测、几何分组、拖拽 | ◐（撤销重做没接 UI，没有类型校验） |
| 执行引擎 | UI 线程顺序 foreach；Core 引擎闲置 | ✗ |
| 控制流 / 子图 / 循环 | 无 | ✗ |
| 插件体系 | 静态反射加载；ALC 闲置 | ◐ |
| 数据类型 | 点云 SOA 可用；图像 `byte[]`；Pose 太弱 | ✗ |
| 3D 可视化 | 点云能显示；无 LOD，无 Pose / Mesh | ◐ |
| 设备抽象（相机 / 机器人） | 只有本地 USB 摄像头真实可用 | ✗ |
| 标定 | 全部占位 | ✗ |
| 算法库 | 约 1 个真实算子 | ✗ |
| AI 服务 | 进程和协议完备；预处理占位 | ◐ |
| 通讯 | 全部占位 | ✗ |
| 工程文件 | 往返可用；无迁移 | ◐ |
| 运行态 HMI / 权限 / 多语言 | 无 | ✗ |
| 日志诊断 | 有崩溃日志；无运行日志落盘 | ◐ |
| 部署 | 安装包可用 | ✓（有小问题） |

---

## 3. 差距与地基评估（问题 2、3）

### 3.1 和图漾 RVS 相比缺失的关键能力（按严重程度排序）

**P0：不补就不可能对标**

1. 执行模型：后台执行、取消停止、错误传播与跳过、**分支、循环、ForEach、子图（Group）**、**事件和触发驱动的连续运行**（TCP 指令触发 → 跑一次图 → 回传结果）。
2. 3D 算法核心：滤波、降采样、分割（RANSAC 平面）、聚类、法向、ICP / 特征配准、3D 模板匹配。需要 C++ 原生库支撑。
3. 图漾相机 SDK（camport3）真机接入：深度、彩色、点云对齐，参数和触发模式。
4. 手眼标定：Eye-in-Hand / Eye-to-Hand、六轴和四轴、精度评估工具链。
5. 机器人通讯：至少 Modbus TCP 加 3~5 家主流品牌的 TCP 协议；TCP 服务器 / 客户端作为事件源。
6. 强类型数据载体：Image（原始像素）、organized PointCloud、Pose（矩阵或四元数 + 坐标系）、List。

**P1：产品化必需**

7. 插件真正隔离加载，加上独立契约程序集和版本化。
8. 拆垛、深框抓取、模板匹配三个方案模板（每一个都是"算法 + 参数 + 现场调试"）。
9. AI：真实预处理、标注工具、训练对接（GPU 版）。
10. 运行态 HMI、用户权限、运行日志落盘和追溯、长时间（72 小时以上）稳定性。
11. 3D 视图：LOD、Pose 坐标轴、Mesh、机器人和工具模型、碰撞可视化。

**P2：生态和体验**

12. Python 算子（Python.NET 或子进程）、多语言、主题。
13. 运动规划（关节插补、直线、避障）、机器人和工具模型制作。
14. 二次开发 SDK、示例、文档、NuGet 发布。
15. 跨平台和 Docker（RVS 支持 Linux 和 Docker；本项目选了 WPF，只能走"无界面引擎跨平台"这条路）。

### 3.2 作为地基：优点

- **分层方向正确。** `Core.Infrastructure` 不引用 WPF；`GraphModel`、`GroupMembership`、`GroupTranslation` 是纯 C#，可以单测；ViewModel 基本遵守 MVVM。
- **节点契约简洁。** `NodeBase` 有 `InputPorts` / `OutputPorts` / `ExecuteAsync` / `Validate`，`[NodeType]` 和 `[NodeParameter]` 用特性声明元数据。写算子的门槛低，适合批量扩展。
- **AI 进程隔离设计好。** proto 覆盖面完整，换 GPU 或对接 Python 训练服务都不影响主进程。
- **点云 SOA 布局**适合 SIMD，也方便和原生内存互通。
- **工程实践好。** 每个功能都有设计、评审、验证记录；`Result<T>` 错误模型；实时流的限频、取消、封送都做得比较严谨。
- **选型都是 WPF 生态里成熟的。** Nodify、HelixToolkit.SharpDX、AvalonDock 都能撑到产品级。

### 3.3 结构性风险，以及建议**现在就做**的调整（越早越便宜）

| # | 风险 | 证据 | 建议（现在做的理由） |
|---|---|---|---|
| A1 | **两套执行逻辑；UI 线程执行；没有控制流语义** | `NodeEditorViewModel.ExecuteAsync` 和闲置的 `ExecutionEngine` | 只保留一个引擎，放在 Core 里，后台执行，UI 通过事件更新。**现在就定下控制流语义**：推荐"数据端口 + 显式执行/触发端口"的混合模型，加上 inactive 标记做分支跳过，再加 Loop / ForEach 容器节点和 Group 子图（有外露端口）。这个语义会决定每个算子的写法和工程文件格式，写到 100 多个算子之后再改就要全部返工。 |
| A2 | **大数据类型太弱** | 图像是 `byte[]`；`Pose` 只有欧拉角 | 定义 `ImageData`（宽、高、步长、像素格式，支持原生或池化缓冲，提供 Mat 互操作视图）、`PointCloud`（增加 Width / Height organized 结构、单位、坐标系，内存池和只读视图）、`Pose` / `Transform3D`（4×4 矩阵或四元数，加 FrameId，显式欧拉角约定转换），以及 `List<T>` 端口。**所有算子的签名都依赖这些类型**，必须先于算子开发完成。 |
| A3 | **插件契约没有独立出来、TypeId 不稳定、ALC 没落地** | `NodeLibrary` 用 `Assembly.LoadFrom`；WPF 直接 ProjectReference 插件 | 拆出 `Sz3D.PluginContract`（只放接口、特性、数据类型，保持小而稳定，带语义化版本）。TypeId 改为 `PluginId:NodeTypeName`，由 `INodePlugin` 显式声明。宿主去掉对插件的 ProjectReference，改为构建后复制到 `./plugins/`，让 `PluginLoader` 真正跑起来。共享类型（契约程序集）必须从默认上下文解析，否则会出现类型标识不一致的问题。热重载可以晚做，但**隔离加载的边界**要现在定。 |
| A4 | **算法层路线未定** | 没有任何点云库 | **建议：C++ 原生核心（Open3D 或 PCL + OpenCV）+ C ABI + P/Invoke，点云和图像缓冲共享原生内存**；简单算子用 C# SIMD。理由：ICP、FPFH、RANSAC、KD-Tree 自研成本太高；图漾 RVS 本身就是 C++ 栈；原生核心以后还能复用到 Linux 无界面运行。这个决定影响 A2 的内存布局，所以要一起定。 |
| A5 | **全局 `net10.0-windows`；算法插件依赖 WPF** | `Directory.Build.props`；`Plugins.Algorithms` 里 `UseWPF=true` | 契约、Core、算法插件改成 `net10.0`，只有 WPF 和相机 SDK 插件用 `-windows`。这样以后可以做无界面运行宿主、跨平台引擎、Docker 二开。现在改几乎是零成本，等算子写多了再改就是大工程。 |
| A6 | **3D 渲染在 UI 线程逐点拷贝；没有 LOD** | `PointCloudGeometryBuilder.Update` | 在后台线程准备渲染缓冲，加上体素或八叉树 LOD，并且**尽快在真 GPU 上用 BenchmarkDotNet 加帧率计数实测 500 万点**。如果 HelixToolkit 撑不住，越早知道越好（备选是自研 D3D11 点精灵渲染，或换 SharpDX 直绘）。 |
| A7 | **设备抽象缺失** | 节点各自管理连接 | 建立 `IDeviceManager`、`ICameraDevice`、`IRobotDriver`，设备作为工程级资源（对应 RVS 的 Resource 类算子），节点只引用设备 Id。实时流泛化成"可视化通道"，替代现在单路特化的 `ILive*Sink`。 |
| A8 | **日志和可写目录** | `Console.WriteLine`；写 `AppContext.BaseDirectory` | 引入 `Microsoft.Extensions.Logging` 和文件滚动日志；UI 日志集合加上限；可写数据统一放到 `%ProgramData%\RVS` 或 `%LocalAppData%\RVS`。 |
| A9 | **工程文件版本兼容** | 没有迁移，没有节点版本 | 在 `NodeDto` 里加 `TypeVersion`，建立 `IProjectMigrator` 迁移链；缺失插件的节点保留原始 JSON 占位，不要丢弃。 |
| A10 | **WPF 单平台** | 选型决定 | 可以接受：工业现场以 Windows 为主。只要做到 A5（引擎和 UI 分离），以后 Linux 或无界面场景只需要另写宿主，不用重写 UI。不建议现在换 Avalonia：Nodify 和 HelixToolkit.SharpDX 都是 WPF 专用的，换掉成本很大。 |
| A11 | **ALC 卸载难题** | 规则里已提示 | 热重载限定在"开发态、没有运行中的图、没有活动设备"的前提下进行；节点实例、委托、事件订阅和静态缓存（比如 `NodeLibrary._operators`）都要能完全释放；用 `WeakReference` 加 `GC.Collect` 循环来验证卸载是否成功。原生 DLL（OpenCV、相机 SDK）**没法通过 ALC 卸载**，这类插件应标为不可热重载。 |

---

## 4. 项目周期与工时估算（问题 4）

### 4.1 估算前提

- 目标分两档：
  - **(a) 演示级功能对齐**：算子目录、主要流程能在仿真数据和单台真机上跑通。
  - **(b) 产品级对标**：真机加主流机器人，精度达标，72 小时稳定运行，三个方案模板能交付现场，有文档和二开 SDK。
- 下面的阶段按 **(b)** 估算；(a) 的数字在 §4.4 单独给出。
- 1 人月 = 20 人日，**已经包含**测试、联调、文档和约 25% 的缓冲。
- 算法路线按 §3.3 A4 的建议（C++ 原生核心 + Open3D / PCL / OpenCV）。如果坚持纯 C# 自研，Phase 3 要 ×1.5~2。
- 推荐团队：架构 / 技术负责人 1、WPF/.NET 2、C++ 3D 算法 2、标定和机器人 1、AI 1、测试和现场 1（另配产品或项目经理 0.5）。**共 7~8 人。**

### 4.2 分阶段计划

| 阶段 | 目标 | 主要交付物 | 时长 | 人力 | 人月 |
|---|---|---|---|---|---:|
| **P0 架构加固**（可以和 P1 前半段重叠） | 落实 §3.3 的 A1~A5、A8、A9 | 统一后台执行引擎（取消、错误传播、分支跳过、Loop / ForEach、Group 子图、触发式连续运行）；`Sz3D.PluginContract` 独立；强类型 Image / PointCloud / Pose / List；ALC 加载落地；TFM 拆分；日志和可写目录；工程文件迁移框架；FsCheck 属性测试 + 500 万点渲染基准 | 6~8 周 | 3（架构 1 + .NET 2） | 5~6 |
| **P1 平台内核 MVP** | 开发态完整可用 | 类型校验连线；撤销重做接入 UI；属性面板类型化编辑器；Pose / Mesh / ROI 可视化与 LOD；2D overlay；单步、断点、节点耗时；autosave 和崩溃恢复；多语言框架；主题；Python 算子 | 3 个月 | 3~4 | 10~12 |
| **P2 设备与标定** | 真机闭环 | camport3 P/Invoke 封装（深度、彩色、点云对齐，触发模式）；设备管理器；Modbus TCP、TCP 服务器 / 客户端事件源、S7；3~5 家机器人协议；内参、手眼（六轴 / 四轴，EIH / ETH）标定及评估工具和向导 | 3~4 个月（和 P3 并行） | 2~3 | 10~12 |
| **P3 3D / 2D 算法库** | 覆盖 RVS 2D、3D、ICP、Surface、Basic、File 各类 | C++ 原生核心和互操作层；约 60~80 个真实算子（滤波、降采样、裁剪、分割、聚类、法向、ICP / 特征配准、3D 模板匹配、测量、几何拟合）；性能基准 | 4~6 个月（和 P2 并行） | 2~3 | 14~18 |
| **P4 应用方案与 AI** | 能交付的方案模板 | 拆垛（箱体检测 + 排序 + 位姿，DL + 3D 融合）、模板匹配、深框抓取（含简单碰撞检测）；AI 真实预处理、GPU 推理、标注工具、训练服务对接；运动规划基础算子；机器人和工具模型库 | 4~5 个月 | 4~5 | 18~22 |
| **P5 产品化** | 可以发布商用 | 运行态 HMI；权限；运行日志和追溯；72 小时稳定性和内存泄漏治理；安装包完善（驱动、CUDA、升级）；授权；用户手册、算子文档、二开 SDK 和示例 | 2~3 个月 | 4~5 | 10~14 |
| **现场试点和迭代** | 2~3 个真实项目验证 | 修复和精度调优 | 2~3 个月（部分和 P5 重叠） | 2~3 | 6~8 |
| **合计** | | | | | **约 75~95（常规中位约 110，含返工和需求变更）** |

关键路径：**P0 → P1（前 1.5 个月）→ P2 和 P3 并行 → P4 → P5**。P0 是瓶颈，必须由技术负责人主导，不能和算子开发并行乱跑。

### 4.3 三档总周期（目标 b，团队 7~8 人）

| 档位 | 日历周期 | 总人月 | 前提 |
|---|---|---:|---|
| **乐观** | 约 12 个月 | 约 75 | 团队有 3D 视觉和机器人经验；直接复用 Open3D / OpenCV；图漾 SDK 和真机随时可用；需求冻结 |
| **常规** | 约 16~18 个月 | 约 110 | 正常招聘爬坡（1~2 个月）；标定和拆垛需要多轮现场迭代；中途有一次需求调整 |
| **保守** | 24 个月以上 | 约 170 | 坚持纯 C# 算法；团队缺 3D 算法经验；硬件联调排期受限；要求 Linux / Docker 二开对齐 |

**如果团队只有 3 人**（和原文档的假设一致）：目标 (b) 按常规需要约 **3 年**，实际可行的做法是只做目标 (a)。

### 4.4 已完成部分如何折算

| 原文档模块 | 原估（人日） | 当前完成度（已核实） | 折算（人日） |
|---|---:|---|---:|
| 节点编辑器画布 | 20 | 增删、连线、环检测、分组、拖拽完成；撤销重做和类型校验没接 → 约 45% | 9 |
| 插件化架构 | 15 | 反射加载和算子库搜索分类完成；ALC 和契约程序集没落地 → 约 25% | 4 |
| 执行引擎 | 15 | UI 简化执行 + 闲置引擎 → 约 15%（P0 要重做） | 2 |
| 结果可视化（2D） | 8 | 单图显示 → 约 40% | 3 |
| 3D 点云可视化 | 18 | 显示和实时流演示完成；没有 LOD 和 Pose → 约 35% | 6 |
| 项目管理 | 10 | 保存、加载、未知节点告警完成 → 约 45% | 4.5 |
| UI 布局 | 15 | AvalonDock 布局持久化和回退做得很完整；没有多语言和浅色主题 → 约 55% | 8 |
| 稳定性 | 7 | 全局异常和崩溃日志完成 → 约 30% | 2 |
| 基础 / 文件算子 | 8 | 3 个基础节点 + 加载图片 / 点云 + PLY → 约 40% | 3 |
| 相机算子 | 15 | 本地 USB、模拟 3D、TCP 骨架完成；camport3 没做 → 约 20% | 3 |
| AI 推理 + AiService | 18 | 进程、proto、解析完成；预处理没做 → 约 45% | 8 |
| 其他算子（2D / 3D / 标定 / 通讯 / 机器人等） | 约 82 | 只有占位骨架（端口、参数、分类名可以复用）→ 约 3% | 2.5 |
| 安装部署（原文档没列） | — | 完成 | +3 |
| **合计** | | | **约 58 人日 ≈ 2.9 人月** |

因为执行引擎、插件加载和数据类型在 P0 要部分重写（返工约 10~15 人日），**有效折算约 2~2.5 人月**。按 110 人月的常规总量算，已完成部分约占 **2%**；按原文档 338 人日的口径算，约占 **15%**。

对周期的影响：P1 可以缩短约 3~4 周（UI 骨架、布局、序列化、安装包能直接沿用）；P2~P5 基本不受影响。

**目标 (a) 演示级功能对齐**：在现有基础上，4 人团队约 **7~9 个月**（约 30~35 人月）。

### 4.5 和 `docs/RVS功能梳理与工数估算.md` 的对比

**认同的部分：**

- 功能清单（14 大类算子、RVSAI、手眼标定、模型制作、三大案例）和图漾官方文档的目录一致（[RVS 技术文档首页](https://doc.percipio.xyz/rvs/latest/index.html)）。
- 第四节列出的 5 个风险（点云渲染、算法生态、标定精度、真机联调、ALC 卸载）判断准确。
- Phase 1 平台骨架约 116 人日，作为"开发态 MVP"的量级基本合理。

**需要修正的部分：**

| 项 | 原文档 | 本评估 | 差异原因 |
|---|---|---|---|
| 总量 | 338 人日 ≈ 17 人月 | (b) 约 110 人月（常规）；(a) 约 30~35 人月 | 原文档是"1 名资深全栈的理想人日"，而且不含需求反复、硬件联调和长期稳定性验证，本质上是**编码量估算**，不是**交付周期估算** |
| 执行引擎 | 15 人日 | 约 40~50 人日（P0 + P1 中的部分） | 原文档只算了拓扑排序和数据流；漏掉了控制流（分支跳过、循环、子图）、触发式连续运行、超时和确定性，这些是 RVS 产线用法的核心 |
| 3D 点云算子 | 20 人日 | 约 150~200 人日（P3 的主体） | "基于 PCL / Open3D 互操作"本身就要先建 C++ 工程、互操作层和内存共享；20 人日只够封装 5~8 个算子，RVS 3D、ICP、Surface 三类合计有几十个算子 |
| 标定 | 18 人日 | 约 60~80 人日 | 六轴和四轴、EIH 和 ETH、误差评估、向导工具、真机精度迭代 |
| 拆垛 + 深框 + 模板匹配 | 20 + 10 + 15 人日 | 约 120~160 人日 | 方案级交付需要 DL + 3D 融合、排序策略、碰撞检测、现场调参；原文档按"算子"而不是按"方案"估算 |
| 机器人 | 10 人日（Modbus + 占位） | 约 40~60 人日 | 每家机器人协议加真机验证约 1~2 周 |
| 缺项 | 没有运行态 HMI、权限、授权、二开 SDK、文档、72 小时稳定性 | P5 约 10~14 人月 | 产品化的必需项 |
| 团队周期 | 3 人 9~12 个月对齐 RVS | 3 人只够做 (a)，约 10~12 个月；(b) 需要 7~8 人、16~18 个月 | 和上面几项一致 |

总结：原文档的 **17 人月对应的是"演示级对齐"的下限**（考虑缓冲后，和本评估 (a) 的 30~35 人月相差不到 2 倍）；如果拿它当"对标图漾 RVS 产品"的预算，会**低估 4~6 倍**。

---

## 5. 结论与建议

### 简明结论

**部分满足。** 选型和分层（Core 不依赖 WPF、节点契约、独立 AI 进程、AvalonDock / Nodify / HelixToolkit）可以作为长期地基继续用。但执行内核、数据类型、插件加载和控制流还是原型，而且 UI 跑的不是 Core 里的引擎。100 多个注册算子里只有约 8~9 个有真实实现，现在离图漾 RVS 级别还有一个完整的内核加固阶段和大量算法、设备工作。

### 优先建议（按顺序，未实施）

1. **先做 P0 架构加固（6~8 周），期间暂停批量写算子。** 优先级最高的是 A1（统一后台执行引擎 + 控制流语义）、A2（强类型 Image / PointCloud / Pose）、A3（独立契约 + 稳定 TypeId + ALC 落地）、A5（TFM 拆分，算法插件去掉 WPF 依赖）。
2. **尽快定下算法路线（A4）**：C++ 原生核心（Open3D / PCL + OpenCV）+ P/Invoke，配合原生内存共享。用一个 PoC（体素降采样 + RANSAC 平面 + ICP，各跑 300 万点）在 2 周内验证互操作开销。
3. **尽快在真 GPU 上实测 500 万点渲染（A6）**，补上 BenchmarkDotNet 基准，这是原文档列出的风险第一项。
4. 修正 3 处已知缺陷：AiService 预处理用的是全零张量；日志和配置写在安装目录（Program Files 下不可写）；`ConditionalNode` 没走的分支下游仍然会执行并报错。
5. 修复失败的 `PlyPointCloudReaderIntegrationTests`，补上 FsCheck 属性测试（规则要求每条属性至少 100 次迭代），并维护 `.kiro/specs/.../tasks.md` 的勾选状态，让进度可以追踪。
6. 统一命名：规则里写的是 `RVS.sln` / `RVS.PluginContract` / `RVS.Tests`，实际是 `Sz3D.*`。二选一并更新规则文档，避免后续自动化和人员误用。

### 来源

- [认识 RVS（图漾 RVS 文档 1.3.28）](https://doc.percipio.xyz/rvs/latest/RVS_Install/rvs_introduce.html)：节点化、嵌套成组、CPU / GPU 版、Docker 二开
- [RVS 技术文档首页](https://doc.percipio.xyz/rvs/latest/index.html)：算子 14 大类、RVSAI、手眼标定（六轴 / 四轴）、模型制作、三大典型案例、Linux / Windows-C++ / Python 二开

（引用内容已改写归纳，符合许可要求。）
