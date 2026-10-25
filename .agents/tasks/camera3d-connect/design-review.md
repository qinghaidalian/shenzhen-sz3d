# 设计评审：3D 相机连接算子（design.md，Round 4 独立复评）

本评审在不依赖「产出该设计的对话上下文」的前提下，对 `d:\kiro\Sz3D\.agents\tasks\camera3d-connect\design.md` 做独立复核，并对照真实源码逐条坐实其现状断言。遵守任务约束：**未运行任何构建/测试**，仅判读文档本身。

评审重点（任务指定六项）逐项核验结论先行：

1. HelixToolkit.Wpf.SharpDX 版本与 net10 兼容故事 —— 已选定 3.1.2 并点名全套伴生包，所有兼容性断言明确标注为「预期/实现期坐实」、带回退条款与前置硬门槛。**达标**。
2. Viewport3D→Viewport3DX 迁移保留老 CloudOutput 一次性显示路径 + HasCloudOutput 占位 + 相机 + 背景 —— 已覆盖，`_cloudGeometry` 承载两条链路、占位改双 DataTrigger、相机/背景复刻。**达标**。
3. `ILivePointCloudSink` 定义在 Core.Infrastructure 且不引用 WPF/SharpDX、平行于 `ILiveFrameSink`、不复用 2D 图像通道 —— 契约形状、放置层、`INodeExecutionContext` 可空属性均正确。**达标**。
4. 每帧 PointCloud→SharpDX 转换在 View 层 UI 线程执行、GC 安全缓冲复用、ViewModel 不碰 SharpDX/Controls —— 已覆盖（`PointCloudGeometryBuilder` + 复用缓冲 + 3 缓冲环隔离 + 固定缩放）。**达标**。
5. Run/Stop/New/Load/Closing 生命周期接线 + 状态栏与 2D 通道汇总（非互相覆盖）—— 已覆盖（`UpdateLiveStatus()` 汇总 `IsCapturing || IsStreaming`，2D 回送同步改走汇总）。**达标**，但接线主体中服务「由谁构造、renderer 何时注入」存在跨节冲突（见 Finding 1）。
6. `ExecuteAsync` 启动即返回（不阻塞整图）+ null-sink/非法参数处理 —— 节点示例与 2D 现状同构，正确。**达标**。

## 已核验的现状断言（Verified Assumptions）

以下设计断言已对照真实源码确认属实：

- `PointCloud`（`src/Sz3D.Core.Infrastructure/Models/DataModels.cs`）为 SOA：`float[] X/Y/Z`（`init`，默认 `[]`）、可选 `byte[]? R/G/B`、`Count => X.Length`。设计对 `PointCloud` 的形状描述正确；`Count` 仅由 `X.Length` 决定，R/G/B 等长属**生成方不变量**（设计已如此声明，见下 NIT）。
- `ILiveFrameSink`（Contracts）形如 `void StartCapture(int cameraIndex)`，无 logger、无 nodeId——设计以此为对称模板，正确。
- `INodeExecutionContext` 现有成员 `GetInput/SetOutput/LogInfo/LogWarning/LogError/Progress/LiveFrameSink?`；`LiveFrameSink` 为可空。设计新增并列 `ILivePointCloudSink? LivePointCloudSink { get; }` 的改法与现状吻合。
- `NodeEditorViewModel.UiContext` 现为 4 参主构造 `(NodeModel node, Dictionary<PortId,object?> store, Action<string,string> log, ILiveFrameSink? liveFrameSink)`，实现 `LiveFrameSink => liveFrameSink`。设计「加第 5 入参 `ILivePointCloudSink?`」最小改造正确。
- `NodeEditorViewModel`：`CloudOutput`（`PointCloud?`，private set）、`HasCloudOutput => CloudOutput is not null`、`Clear()` 置 `CloudOutput=null` 并手动 `OnPropertyChanged(HasCloudOutput)`、`ExtractOutputs` 从叶子输出端口收集 `PointCloud` 赋 `CloudOutput`。设计对老链路的描述与「实时流不进 `CloudOutput`、另设 `HasLiveCloud`」的决策均自洽。VM 用 `Set(ref _field, value)` 通知模式，设计 `HasLiveCloud` 写法一致。
- 执行引擎 `NodeEditorViewModel.ExecuteAsync` 的拓扑循环 **从不调用 `Validate()`**，且传 `CancellationToken.None`、串行 `await`。设计「校验放 `ExecuteAsync` 开头、`Validate()` 仅存档」「`ExecuteAsync` 不得 while 阻塞」的立论成立。
- `NodeBase` 无 `Id` 属性；`Validate()` 默认返回 `ValidationResult.Success`；`ValidationResult` 为 record 带 `Success`/`Fail(msg)`。设计节点示例可编译、「不传 nodeId」理由成立。
- 运行时 TypeId = `$"{asm.GetName().Name}:{type.Name}"`（`NodeLibrary.cs:65`）；程序集名 `Sz3D.Plugins.Cameras`。故 `Camera3DConnectNode` 的 TypeId 确为 `"Sz3D.Plugins.Cameras:Camera3DConnectNode"`，与设计一致。节点仅靠 `[NodeType]` 被 `ScanPlugins` 反射发现并按 `Category` 分组——「标注即出现在『相机 SDK』」成立。
- `Camera2DConnectNode` 现状与设计描述完全一致（空端口、`Validate` 仅契约、`ExecuteAsync` 开头校验 + null-sink `LogWarning` + `StartCapture` 后 `return Task.CompletedTask`）；3D 节点为其同构镜像，正确。
- `LiveCaptureService` 的生命周期/封送/停止语义（`_gate` 锁、`IsCapturing => _loop is {IsCompleted:false}`、`StartCapture` 取消旧流后 `ContinueWith` 异步衔接、`StopAll` 不 Wait、`OnLoopEnded` 以 `ReferenceEquals` 判定收尾、`PushFrame` 限频 + Dispatcher 封送、可注入 `marshal`/`captureFactory`/`nowMs`）与设计对 `LivePointCloudService` 的「逐字复刻」描述一致，`TargetFps=15`/`MinUiUpdateIntervalMs=50` 常量亦与 2D 现值吻合。
- `MainViewModel`：`_liveCapture` 构造并 `Editor.AttachLiveFrameSink`；`StopCommand` 现为 `{ _liveCapture.StopAll(); StatusText="已停止"; }`；`NewProject`/`LoadProject` 开头调 `_liveCapture.StopAll()`；`ReleaseLiveResources() => _liveCapture.StopAll()`；`RunGraphAsync` 末尾 `StatusText = _liveCapture.IsCapturing ? "实时采集中" : "已停止"`；2D 的 `onCapturingChanged` 当前直接写 `StatusText`。设计第七节所有改法前提全部成立。
- `MainWindow.xaml.cs`：`UpdateCloudVisual()` 监听 `CloudOutput` 变化、调 `PointCloudRenderer.BuildModel` 赋 `CloudVisual.Content`；布局持久化 `_view3dHost`/`LoadLayout`/`ReattachContent`/`DetachFromCurrentParent`/`ResetToDefaultLayout` 确实摘挂 `panel.view3d`（`IdView3D`）那块 `lc.Content`；`Closing += (_,_) => { SaveLayout(); _viewModel.ReleaseLiveResources(); }` 已挂。设计第二节 2.5/2.6 与第七节「Closing 无需补挂、仅追加 EffectsManager.Dispose」落点正确。
- `MainWindow.xaml` 的 `panel.view3d`：`<Viewport3D x:Name="CloudViewport">` + `<PerspectiveCamera Position="0.5 0.5 2.2" LookDirection="0 0 -1" UpDirection="0 1 0" FieldOfView="60"/>` + `<ModelVisual3D x:Name="CloudVisual"/>` + Ambient/Directional 光 + 「无点云输出」TextBlock（**单个** `DataTrigger` 绑 `Editor.HasCloudOutput`）。设计迁移目标、相机参数复刻、占位改双 DataTrigger 的起点全部与现状吻合。2D 视图用 `<Image Source="{Binding Editor.ImageOutput}"/>` + `HasImageOutput`，设计「不碰 2D 链路」边界清楚。
- `PointCloudRenderer` 全仓**仅** `UpdateCloudVisual` 一处引用（`.cs` 与 `tests` 均已 grep 核实），归一化到 `[0.05,0.95]` 立方体、每点 4 顶点 6 索引。设计「删除整个文件、无其它引用」「500 万点在旧软渲下必 OOM」「沿用归一化思路」均属实。
- 解决方案文件为 `Sz3D.sln`（非 `RVS.sln`）；设计第九节已把产物路径落到真实工程 `src/Sz3D.Presentation.WPF/bin/Debug/net10.0-windows/Sz3D.Presentation.WPF.exe`，`.sln` 名注明「以仓库实际为准」。

## 未验证/错误的断言（Unverified / Wrong Assumptions）

- **HelixToolkit.Wpf.SharpDX 3.1.2 的一切外部包行为均未在本仓验证**（NuGet 可还原性、传递依赖解析、`net10.0-windows` 向前兼容、命名空间定位 `Vector3Collection`/`Color4`/`PointGeometry3D`/`Viewport3DX`、XAML URI `http://helix-toolkit.org/wpf/SharpDX`、`Vector3Collection(pointCount)` 容量构造、`PointGeometryModel3D.Size`/`Color`、`UpdateVertices()` 是否存在及是否触发 GPU 顶点重传、`DefaultEffectsManager` 必需性、原生 DLL 落地）。全仓确无 `PackageReference HelixToolkit.Wpf.SharpDX`、无探针工程、无 `project.assets.json`/lock 条目（grep 仅命中文档/steering/spec）。**这不是设计缺陷**：设计已在第一节「本节性质说明」、第四节 4.2「API 存在性…本仓未验证」明确标注为预期，并给出前置硬门槛（第九节步骤 1：restore/build 0 错误 + .exe 启动 + SharpDX 加载 + 刷新硬约束）、回退条款（换同系列稳定版）、`UpdateVertices()` 回退分支（`Positions=null` 再赋回）。任务明确禁止本阶段触发构建，故此类外部断言只能留待实现期坐实——设计的处理方式恰当，不另记 finding。
- `AvalonDock` 把 `Viewport3DX`（SharpDX/DX11 宿主）在 `DetachFromCurrentParent`/重挂时是否安全、`Loaded` 后是否自动恢复渲染——未验证（原生 `Viewport3D` 无此风险）。设计第二节 2.6 已界定主路径（`_effectsManager` 由 `MainWindow` 长期持有、仅 `Closing` Dispose）+ 预写 `Loaded` 重赋回退 + 并入第九节步骤 3 验证清单。处理恰当，不另记 finding。
- `PointCloud` 的 R/G/B 与 X/Y/Z 等长不是类型层不变量（`Count` 仅取 `X.Length`）。设计把该不变量交给生成方（`SimulatedPointCloudLoop` 三/六数组同 `pointCount` 分配）保证——合理，但见 NIT 2。

---

## findings

### Finding 1 — MEDIUM：`LivePointCloudService` 的 renderer「由谁构造、何时注入」在第五节与第七节相互冲突

**位置**：第五节（字段与构造）与第七节（装配链）。

第五节写「`LivePointCloudService`…**在构造时接收一个** `Action<PointCloud>? onLiveCloud` 回调，**由 `MainWindow` 注入**」，同时又说该字段「renderer 后设——见 `SetRenderer`…`LivePointCloudService` 在 `MainViewModel` 构造时就 new 出来…字段初始为 null、经 `SetRenderer` 后设」。第七节构造示例写 `_livePointCloud = new LivePointCloudService(onLiveCloud: /*见下*/, onStreamingChanged: …, appendLog: …)`，随即解释 `MainViewModel` 无法提供 renderer、故装配链为「步骤 1 `MainViewModel` 构造时 new（`_onLiveCloud` 为 null）→ 步骤 2 `MainWindow` 构造末尾 `AttachLiveCloudRenderer(UpdateLiveCloud)` → `SetRenderer`」。

三处信息互相打架：
- 「由 `MainWindow` 在**构造时**注入 onLiveCloud」（第五节）↔「由 `MainViewModel` 构造、renderer 事后经 `SetRenderer` 注入」（第七节）——**构造者与注入时机矛盾**。
- 第七节代码片段仍把 `onLiveCloud:` 列为**构造函数命名实参**（值写成 `/*见下*/`），但紧接的散文又说该实参无法在构造时给出、必须留 null 并由 `SetRenderer` 后设。实现者据代码片段会给构造函数加一个 `onLiveCloud` 参数并被迫填值；据散文又该删掉它只留 `SetRenderer`——**同一构造签名两种互斥解读**。

这是任务重点 5（生命周期接线）主体的一处真实歧义，会让编码者自行「再发现」服务构造签名，正是本评审要拦截的类型。

**具体修复**（二选一，建议前者，与 2D `LiveCaptureService`「渲染目标在构造外设定」的思路一致）：

- 方案 A（推荐）：**构造函数不接收 renderer**。`LivePointCloudService` 构造参数定为 `(Action<bool> onStreamingChanged, Action<string,string> appendLog, Action<Action>? marshal = null, Func<…,Task>? loopFactory = null, Func<long>? nowMs = null)`；renderer 一律经 `public void SetRenderer(Action<PointCloud> renderer)` 后设。第七节代码改为 `new LivePointCloudService(onStreamingChanged: …, appendLog: …)`，删去 `onLiveCloud:` 命名实参；第五节删去「构造时接收 onLiveCloud、由 MainWindow 注入」的措辞，统一为「`_onLiveCloud` 为可空字段，经 `SetRenderer` 后设」。
- 方案 B：构造函数保留**可选** `Action<PointCloud>? onLiveCloud = null` 形参，`MainViewModel` 构造时显式传 `onLiveCloud: null`，之后仍经 `SetRenderer` 覆盖。此时第五节须删掉「由 `MainWindow` 注入（构造时）」一句，改为「构造时传 null、`MainWindow` 构造末尾经 `SetRenderer` 后设」。

无论哪种，第五节「由 MainWindow 注入（构造时）」与第七节「MainViewModel 构造 + SetRenderer 后设」的矛盾必须消除，且第七节代码片段的 `onLiveCloud:` 命名实参须与最终构造签名一致。

---

### Finding 2 — NIT：节点应显式声明 `[NodeParameter]` 来自哪个命名空间（仓库存在两个同名特性）

**位置**：第八节 8.1 `Camera3DConnectNode` 示例（`using Sz3D.Core.Infrastructure;` + `using Sz3D.Core.Infrastructure.Contracts;`，三个 `[NodeParameter]`）。

仓库里存在**两个** `NodeParameterAttribute`：`Sz3D.Core.Infrastructure.Contracts`（`INodePlugin.cs`）与 `Sz3D.Core.Operators`（`Basic/LoadNode.cs:34`）。属性面板的反射入口 `NodeEditorViewModel.AddNodeInternal` 用 `GetCustomAttribute<NodeParameterAttribute>()` 且该文件 `using Sz3D.Core.Infrastructure.Contracts`，只识别 **Contracts 版**。设计示例的 `using` 恰好正确（与 2D 节点、`Percipio3DCameraNode` 一致），故**实现无误**；但设计正文未点名这一陷阱——若实现者后续误引 `Sz3D.Core.Operators`，`PointCount`/`AnimationAmplitude`/`RandomSeed` 会标到另一特性上，属性面板**静默识别不到**，参数不可编辑且不报错。2D 评审已把它记为 NIT，3D 同理应留痕。

**具体修复**：在第八节 8.1 加一句约束：「`Camera3DConnectNode.cs` 的 `[NodeParameter]` 必须解析到 `Sz3D.Core.Infrastructure.Contracts.NodeParameterAttribute`（与 `Camera2DConnectNode`/`Percipio3DCameraNode` 一致）；不得 `using Sz3D.Core.Operators`，以免与其中同名的 `NodeParameterAttribute` 发生歧义，否则属性面板将反射不到这三个参数（静默失效）。」

---

### Finding 3 — NIT：`PointCloudGeometryBuilder` 读逐点颜色时对 R/G/B 的长度/可空未给出防御约定

**位置**：第四节 4.2（byte→Color4 映射，「若 `PointCloud` 无颜色（R/G/B 为 null）则不填 Colors」）与第十节「外部输入校验」末段（「`PointCloud` 的结构不变量由生成循环负责…`PointCloudGeometryBuilder` 按 `cloud.Count` 读取、不越界」）。

设计把「R/G/B 与 X/Y/Z 等长」完全交给生成方保证，这对本任务的 `SimulatedPointCloudLoop`（三数组同 `pointCount` 分配）成立。但 `PointCloudGeometryBuilder` 同样服务**老链路**（任意算子产出的 `CloudOutput`，如 `LoadPointCloudNode`/`TcpCameraNode` 等）——这些点云的 R/G/B 可能为 null、也可能长度与 `Count` 不一致（类型层不强制）。设计只说「R/G/B 为 null 时改单色」，未说明「R/G/B 非 null 但长度 < Count」时的行为，热路径逐点 `R[i]` 会 `IndexOutOfRange`。

**具体修复**：在第四节 4.2 明确 builder 读颜色的判定为「**仅当 `cloud.R`、`cloud.G`、`cloud.B` 三者均非 null 且长度均 `>= cloud.Count` 时**才走逐点 `Color4Collection`，否则回退 `PointGeometryModel3D.Color` 单色」，并在第十节校验表为老链路点云补一行「R/G/B 长度与 Count 不匹配 → 单色回退、记一次 `warning`，不逐点越界」。

---

## 结论

存在 1 条 MEDIUM（Finding 1）、2 条 NIT（Finding 2、3）。按机械判定：HIGH+MEDIUM 计数 = 1 > 0 →

**VERDICT: CHANGES_REQUESTED**

设计整体质量高、对真实源码的现状断言经本评审逐条坐实几乎全部属实，外部不可验证项（HelixToolkit/SharpDX、AvalonDock 摘挂）均已恰当标注为预期并配前置硬门槛与回退分支，不构成阻断。唯一阻断项是服务构造签名在第五/第七节的自相矛盾（Finding 1），须消歧后方可据此实现；两条 NIT 建议一并处理以免实现期静默踩坑。
