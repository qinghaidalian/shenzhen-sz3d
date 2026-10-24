# 设计评审（Round 3）：2D 相机连接算子

评审对象：`d:\kiro\Sz3D\.agents\tasks\camera2d-connect\design.md`
评审方式：脱离设计产出上下文，独立对照真实源码核验每条关键断言。

---

## 裁决摘要

- HIGH：0
- MEDIUM：0
- NIT：4

**verdict：APPROVED**（无 HIGH/MEDIUM 阻断项）。

本轮为第三轮评审。Round 1/2 的 10 + 8 条 findings 已逐条在第十二节回应；本轮重点复核那些回应是否与真实源码一致，并查找新的歧义/缺口/未验证假设。所有被设计引为「已核实」的源码事实，本轮均已亲自读源码确认成立（见「已验证假设」）。剩余 4 条均为 NIT：不改变方案正确性，仅为实现期可能踩坑的提醒，不构成阻断。

---

## findings

### NIT 1 — `NodeParameterAttribute` 在仓库中存在两个同名定义，设计未指明节点应 `using` 哪个

**问题位置**：第四节、第七节 1（`[NodeParameter] public int CameraIndex`）。

仓库里存在两个 `NodeParameterAttribute`：
- `Sz3D.Core.Infrastructure.Contracts.NodeParameterAttribute`（`INodePlugin.cs`）
- `Sz3D.Core.Operators.NodeParameterAttribute`（`Basic/LoadNode.cs`，第 34 行）

属性面板的反射入口 `NodeEditorViewModel.AddNodeInternal` 用的是 `GetCustomAttribute<NodeParameterAttribute>()`，而该文件 `using Sz3D.Core.Infrastructure.Contracts`，解析到的是 **Contracts 版**。已存在的 `Percipio3DCameraNode` 也 `using Sz3D.Core.Infrastructure.Contracts`，其 `[NodeParameter]` 同样指向 Contracts 版——这是能被属性面板识别的那一个。

设计未写明新节点该引用哪个命名空间。若实现者误 `using Sz3D.Core.Operators`（或该命名空间碰巧被引入），`CameraIndex` 的 `[NodeParameter]` 会标到「另一个」同名特性上，属性面板反射将**识别不到** `CameraIndex`，导致参数不可编辑（静默失败，不报错）。

**具体修复**：在第七节 1 明确约束——`Camera2DConnectNode.cs` 必须 `using Sz3D.Core.Infrastructure.Contracts;` 并使用该命名空间下的 `[NodeParameter]`（与 `Percipio3DCameraNode` 保持一致）；不要引入 `Sz3D.Core.Operators` 命名空间，以免同名特性歧义。

---

### NIT 2 — §九 的 `LiveCaptureService` 单元测试缺少承载它的测试工程，且测试工程命名与规则不符

**问题位置**：第九节「可测试性」。

- 规则 `coding-standards` 写「测试文件放在 `RVS.Tests` 项目」，`build-and-test` 全程用 `RVS.Tests`/`RVS.sln`。但仓库实际没有 `RVS.*` 工程，测试工程是 `tests\Sz3D.Core.Operators.Tests` 与 `tests\Sz3D.Core.Infrastructure.Tests`。设计未指出这一命名现实差异。
- 更关键：`LiveCaptureService`、`NodeEditorViewModel.PushLiveFrame`、`Camera2DConnectNode.ExecuteAsync`（用 Moq 造 `INodeExecutionContext`）这些 §九 列出的单测都在 **Presentation.WPF / Plugins.Cameras** 层，而仓库**没有** `Sz3D.Presentation.WPF.Tests`，也没有 `Sz3D.Plugins.Cameras.Tests`。现有两个测试工程都不引用这两个被测程序集。设计把这些测试列为「可测」，却未交代它们落到哪个（需要新建的）测试工程。

**具体修复**：在第九节补一句落点——`Camera2DConnectNode` 的节点级单测放入（需新建的）`tests\Sz3D.Plugins.Cameras.Tests`，`LiveCaptureService`/`PushLiveFrame` 相关单测放入（需新建的）`tests\Sz3D.Presentation.WPF.Tests`；两个新工程按现有 `tests\Sz3D.Core.*.Tests` 的 csproj 样式建立并引用对应被测工程；文中「RVS.Tests」措辞按实仓命名统一为 `Sz3D.*.Tests`。若本次不新建工程，则在设计里显式标注「这些单测顺延到后续、本次仅做集成验证」，避免实现者以为有现成工程可放。

---

### NIT 3 — Moq 对新增 `LiveFrameSink` 成员默认返回 null 的兼容性断言，仓库里尚无既有样例可依

**问题位置**：第三节「兼容性」段（「测试里若有 mock 用 Moq 默认返回 null 即可」）。

本轮核查：仓库里 `INodeExecutionContext` 的**唯一实现**是 `NodeEditorViewModel.UiContext`；没有任何测试手写实现该接口（`: INodeExecutionContext` 零命中），也没有任何现存 `Mock<INodeExecutionContext>`（零命中）。因此设计所称「新增可空成员不破坏既有实现/测试」这一结论**成立**（确无其它实现会因新成员编译失败）。但设计把「Moq 默认返回 null」作为既定事实陈述，而仓库当前并无该用法样例——这是对将来测试写法的假设，而非对现状的核验。对 `ILiveFrameSink?`（可空引用类型）成员，Moq `Mock<INodeExecutionContext>()` 的 `DefaultValue.Empty` 确会返回 `null`，结论无误，但属「未来成立」而非「现状已验证」。

**具体修复**：把该句改为前瞻措辞，如「新增测试若用 `Mock<INodeExecutionContext>`，其 `LiveFrameSink` 在默认 `DefaultValue.Empty` 下返回 null，无需额外 setup」，并去掉「若有 mock」的既有暗示（现状无既有 mock）。不影响方案，仅澄清这是实现约定而非已验证现状。

---

### NIT 4 — 端到端图里出现「有端口的真实下游算子 + 无端口相机节点」混用时，2D 视图归属未显式说明（与现有 `ExtractOutputs` 的交互）

**问题位置**：第三节/第七节 1（决定「不加输出端口」）、第八节帧通道。

本轮核查 `NodeEditorViewModel.ExtractOutputs`：它在整图跑完后，从各节点输出端口里挑 `byte[]`/`PointCloud` 赋给 `ImageOutput`/`CloudOutput`，并 `OnPropertyChanged(HasImageOutput)`。设计让相机节点**不设输出端口**、走旁路 `PushLiveFrame` 直写 `ImageOutput`，确实能避免 `ExtractOutputs` 用相机节点的端口数据覆盖实时帧（因为它没端口）——这点成立。但有一个未点明的交互：若用户在**同一张图**里既放了「2D 相机连接」又放了别的会产出 `byte[]` 图像的算子（如 `LoadImageNode`），`RunGraphAsync` 跑完时 `ExtractOutputs` 会把那个算子的 `byte[]` 解码后赋给 `ImageOutput`，**覆盖**掉相机刚推上去的实时帧（时序上 `ExtractOutputs` 在 `ExecuteAsync` 末尾、而首帧可能更早或更晚到）。此后实时帧会继续通过 `PushLiveFrame` 刷新、把静态图又顶掉——于是 2D 视图会在「实时视频」与「那张静态图的一帧」之间抖动一下。设计第十节列了「多个相机节点」的边界，但没覆盖「相机节点 + 其它产图算子同图」这一情形。

本次实验目标是「单拖一个相机节点点运行」，该混用场景大概率不会发生，故定为 NIT 而非阻断。

**具体修复**：在第十节补一条边界说明：本次实验约定「2D 相机连接」节点单独使用；若与其它产 `byte[]` 图像的算子同图，`ExtractOutputs` 的末端输出赋值可能与实时帧短暂互相覆盖，属已知限制，后续如需共存再引入「实时源优先」的显示仲裁。无需本次改 `ExtractOutputs`。

---

## 已验证假设（读源码确认设计所述属实）

1. **执行模型是串行 `await` 且传 `CancellationToken.None`**：`NodeEditorViewModel.ExecuteAsync` 对 `_graph.TopologicalOrder()` 逐个 `await node.Instance.ExecuteAsync(ctx, CancellationToken.None)`。设计第一节「若在 ExecuteAsync 里 while 抓帧会阻塞整图」的根本矛盾成立，方案 A 的立论正确。
2. **引擎从不调用 `Validate()`**：`ExecuteAsync` 拓扑循环内无任何 `Validate()` 调用；`NodeBase.Validate()` 的「执行前由引擎调用」注释与实际不符。设计第四节「校验必须放 `ExecuteAsync` 开头、`Validate()` 仅存档」成立。
3. **`ImageOutput` setter 为 private，`HasImageOutput => ImageOutput is not null`，`ExtractOutputs` 赋值后手动 `OnPropertyChanged(HasImageOutput)`**：与 `NodeEditorViewModel` 实际一致。设计第三节 `PushLiveFrame` 复用 private setter + 主动通知 `HasImageOutput` 的做法可行。
4. **`UiContext` 现有构造为 `UiContext(NodeModel node, Dictionary<PortId, object?> store, Action<string,string> log)`**，主构造参数形式；`Progress`/`GetInput`/`SetOutput`/`Log*` 实现均在内。设计第三节/第七节 6「只加第 4 入参 `ILiveFrameSink?`」的最小改造成立。
5. **节点实例（`NodeBase`）拿不到自身 Guid**：`NodeBase` 无 `Id`；`Guid` 仅在 `NodeModel`。`UiContext` 内部用 `node.Id` 做 `PortId`，但**不**向节点暴露。设计 Round1 Finding1「移除 `ownerNodeId`」成立。
6. **`ImageHelper.BytesToBitmap` 返回 `BitmapImage?`、内部 `Freeze()`、空/异常返回 null**：与源码一致。设计第三/五节「解码判空丢弃 + 已 Freeze 跨线程安全」成立。
7. **`NodeLibrary.ScanPlugins` 只靠反射 `[NodeType]`，不消费 `INodePlugin.NodeTypes`**：全仓无代码用 `CameraPlugin.NodeTypes` 填充 `NodeLibrary`。设计第七节 2b「加 `[NodeType]` 即出现在列表、无需改 `CameraPlugin`」成立。
8. **运行时 TypeId = `$"{asm.GetName().Name}:{type.Name}"`**：`ScanPlugins` 如此构造；`LoadProjectFile` 用 `NodeLibrary.Operators.ToDictionary(o => o.TypeId)` 匹配。故 TypeId 确为 `"Sz3D.Plugins.Cameras:Camera2DConnectNode"`，设计更正正确。
9. **`NodeTypeAttribute` 用命名属性（`Category`/`Name`/`Description`/`Version`/`IsPhase2`），非位置构造**：设计写法 `[NodeType(Category="…", Name="…", …)]` 与既有 `Percipio3DCameraNode` 写法一致，可编译。
10. **`MainWindow` 自身 `new MainViewModel()` 持有为字段 `_viewModel` 并作 `DataContext`；`App` 无引用、无 DI；`MainWindow` 已有 `Closing += (_, _) => SaveLayout();`**：全部与源码一致。设计 Round1 Finding3「在 `Closing` 追加 `ReleaseLiveResources()`、不改 `App`」落点正确、`_viewModel` 现成可取。
11. **`MainViewModel.StopCommand` 现仅 `StatusText="已停止"`；`RunGraphAsync` 末尾无条件 `StatusText="已停止"`；`RunCommand` 与 `RunOnceCommand` 都指向 `RunGraphAsync`**：与源码一致。设计第七节 7 的改法前提成立。
12. **`UiContext` 的 `log` 闭包直接 `Logs.Add` 无任何 Dispatcher 封送**（`RunGraphAsync` 里 `(level,msg) => Logs.Add(new LogEntry(...))`）；`Logs` 是 `ObservableCollection<LogEntry>`。设计第三节「后台线程不得复用此闭包、必须自行封送」的风险判断成立。
13. **`LogEntry` 记录签名为 `(string Timestamp, string Channel, string Level, string Message)`**：设计里 `new LogEntry(Now(),"2d_camera",level,msg)` 的参数顺序/数量正确；`Now()` 为 `MainViewModel` 的 `private static`，在 `MainViewModel` 内可用。
14. **`Sz3D.Plugins.Cameras.csproj` 当前无任何 `PackageReference`，仅 `ProjectReference` 到 `Sz3D.Core.Infrastructure`**：设计第七节 9「新增 OpenCvSharp4 + runtime.win」为纯新增。全仓 `*.csproj` 搜 `OpenCvSharp` 零命中，确为新依赖。
15. **2D 视图 XAML 绑定确为 `<Image Source="{Binding Editor.ImageOutput}"/>`、`ContentId="panel.view2d"`、「无图像输出」提示用 `DataTrigger Binding Editor.HasImageOutput`**：与 `MainWindow.xaml` 一致。设计第三/八节的帧呈现链路成立。
16. **孤立节点（无连线、无端口）会被执行**：`GraphModel.TopologicalOrder()`（Kahn）把 inDegree==0 的节点入队并返回；`ExecuteAsync` 对其调用 `ExecuteAsync`。故「单拖一个无端口相机节点点运行即触发 `StartCapture`」在当前引擎下确实成立。
17. **`INodeExecutionContext` 唯一实现是 `UiContext`，无手写测试实现、无既有 Moq**：故新增可空成员 `LiveFrameSink` 不会破坏现有编译/测试（见 NIT 3 对「Moq 默认 null」的措辞提醒）。

---

## 未验证 / 存疑假设（设计中依赖、本轮无法在当前源码内确证，须实现期实测）

1. **OpenCvSharp4.runtime.win 的原生资产随 `ProjectReference` 传递到 WPF/RVS.App 输出目录**：设计第七节「依赖归属决定」已自认此为「预期行为、实现后须实测」，并给了兜底（WPF 工程显式引用/强制复制）。本轮无法在无构建的情况下验证 NuGet 原生资产传递，认同设计已把它标为待实测，不另开 finding。
2. **OpenCvSharp4 与 OpenCvSharp4.runtime.win 存在可共同锁定的同系列精确版本**：设计第七节 9 要求锁精确版本并记录。具体版本号在 NuGet 上的可用性本轮未联网核验，设计已要求「以 NuGet 上两包实际共同存在的版本为准」，属实现期动作。
3. **`Cv2.ImEncode(".jpg", mat, out byte[] buf)` 产出的 JPEG 字节能被 `ImageHelper.BytesToBitmap`（`BitmapImage` + `MemoryStream`）解码**：JPEG 是 `BitmapImage` 标准支持格式，理论成立；但端到端（含 BGR/RGB 通道序、`Mat` 类型）须集成测试实测确认不出现偏色/解码失败。设计第九节已把它列入集成测试，认同。
4. **目标机具备可用本地摄像头（index 0）与 DirectShow/MSMF 后端**：属运行环境假设，设计第九节「无摄像头走 LogError 优雅结束」已覆盖降级路径。
