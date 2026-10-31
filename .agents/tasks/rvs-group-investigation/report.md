# 调查报告：图漾 RVS 的 Group 实现方式 & 在 Sz3D 中加入 Group 的方案

> 只读调查，未修改任何源码。
> 标注约定：【文档确认】= 图漾官方 RVS 文档原文支持；【推测】= 根据文档现象推断，未在文档中明说；【代码确认】= 已读过本仓库源码，附文件与行号；【未验证】= 未能运行或查证。

---

## 0. 结论摘要

**问题一：图漾 RVS 的 Group 怎么做的**

- RVS 的 Group 不是纯视觉框。它是一个**原地展开/折叠的容器式子图**，有明确的父子归属，自带端口（start / finished / failed + 自定义数据端口 + Mirror 镜像端口），可以暴露内部算子参数，可以嵌套，可以导出成 `*.group.xml` 模板复用。整张算子图本身就是一个根 Group（MainGroup）。【文档确认】
- 端口暴露：从内部算子的端口拖线到 Group 的 IO 端口区，就会自动生成一个同名 Group 端口。每个 Group 端口分内、外两端，两端都接上线才有意义。【文档确认】
- 执行语义：RVS 是**控制信号驱动**（start → finished/failed）加数据流。Group 可以从外部的 start 触发，也可以在内部放一个 Trigger 来触发。普通连线不能成环，循环要靠 Group 的 MirrorOutput → MirrorInput 镜像端口回送。【文档确认】
- 折叠后，配合 Group 参数面板，Group 在效果上可以当成一个普通算子用。【文档确认】

**问题二：Sz3D 现在做到哪一步，要怎么补**

- 现状【代码确认】：目前只有 Phase 1 的**纯视觉分组框**。它用 Nodify 的 `GroupingNode` 渲染，成员靠**几何包含**判定（没有持久化的归属关系），拖动时成员跟着移动，分组矩形会存进 `.sz3d`。分组和执行引擎、连线校验、端口完全没有关系，没有折叠、嵌套语义、端口、参数暴露和模板。
- 推荐方案（已定，不留"X 或 Y"给实现者）：
  1. **数据模型**：采用"**显式归属的容器式 Group + 扁平存储**"。`NodeModel`/`GroupModel` 增加 `ParentGroupId`，所有节点仍放在同一个 `GraphModel.Nodes` 里。**不采用**把子图封进 `NodeBase` 的 CompositeNode。
  2. **端口暴露**：采用 **GroupInput / GroupOutput 代理节点**（内置的直通 `NodeBase`，每个 Group 端口对应一个代理节点）。这样 `Connect`、防环、Kahn 拓扑排序、执行循环、序列化**全都不用改核心算法**。
  3. **执行**：代理节点只把引用原样直通，所以 Group 自动"展平"进现有的拓扑排序；Group 的状态由成员状态聚合得到。循环 Group（Mirror 端口）放到后期，作为一个"超级节点"递归执行子图。
  4. **校验**：在 `GraphModel.Connect` 里加"作用域规则 + 类型兼容"两道校验，都返回 `Result.Fail`。`PortTypeRegistry` 已经写好了，只是还没接入。
  5. **序列化**：`NodeDto.GroupId?`，`GroupDto` 增加 `ParentGroupId?`/`IsCollapsed`/`IsLocked`/`ExposedParameters`，代理节点作为普通 `NodeDto` 存储。`FormatVersion` 升到 1.1，打开 1.0 文件时按几何关系做一次迁移。新旧版本都能读（System.Text.Json 默认忽略未知字段）。
  6. **UI**：展开状态继续用 `GroupingNode`（换模板，加左右端口条）。折叠状态换成一个"像节点一样"的 `CollapsedGroupViewModel`，它的连接点就是代理节点的外侧端口。采用 RVS 式的原地双击折叠/展开，不做"进入子画布"。
  7. **插件契约**：`NodeBase`、`INodePlugin`、`INodeExecutionContext`、`PortDescriptor` **不需要改**，第三方插件不受影响。

---

## 1. 问题一：图漾 RVS 中 Group 的实现（证据）

来源（均为图漾官方 RVS 文档 1.3.28）：
- [Group 使用指南](https://doc.percipio.xyz/rvs/latest/quick_get_start/Group_operation.html)
- [用户界面（算子图 / MainGroup / ResourceGroup / 右键菜单）](https://doc.percipio.xyz/rvs/latest/RVS_Basic_Manual/user_interface.html)
- [知识库（控制信号 / 数据信号）](https://doc.percipio.xyz/rvs/latest/quick_get_start/Operator_Description.html)
- [算子使用指南（连线规则、运行状态）](https://doc.percipio.xyz/rvs/latest/quick_get_start/Operator_operation.html)
- [Trigger 算子](https://doc.percipio.xyz/rvs/latest/basic/Trigger.html)、[Foreach 算子](https://doc.percipio.xyz/rvs/latest/basic/Foreach.html)
- 官方文档首页 [doc.percipio.xyz/rvs/latest](https://doc.percipio.xyz/rvs/latest/) 把 RVS 定义为"算子相互连接以及嵌套成组"形成项目流程。

（以下内容为转述，已为合规改写。）

### 1.1 UI 形态

| 方面 | RVS 行为 | 标注 |
|---|---|---|
| 容器还是框选 | 两种创建方式：一是在空白处（或已有 Group 内）右键"在这里创建新 Group"，得到一个可以往里放算子的空 Group；二是先选中算子，再点工具栏的"Group 选中算子"，被选中的算子会自动移进新 Group | 文档确认 |
| 往 Group 里加算子 | 只能用**拖拽**算子的方式放进 Group | 文档确认 |
| 拆散 | 工具栏的"UnGroup 选中算子"可以把 Group 拆开，算子保留 | 文档确认 |
| 删除 | Del 键或右键删除，会弹确认框。文档没写成员会不会一起删 | 文档确认 / 成员是否同删【未验证】 |
| 折叠/展开 | 新建后默认展开，**双击**在折叠和展开之间切换。折叠后隐藏内部，配合参数面板可以当普通算子用 | 文档确认 |
| 锁定 | 属性"是否锁定"设为是以后，双击不会展开，防止误操作 | 文档确认 |
| 根 Group | 整张算子图就是 **MainGroup**（全局唯一，所有 Group 和算子都在它里面）。MainGroup 内还有一个特殊的 **ResourceGroup**：放资源类算子，内部不用连线，四角没有端口区。资源算子即使没被拖进去也属于它，拖动它时会一起移动 | 文档确认 |
| 菜单 | Group 右键菜单有：Group 参数面板、重命名、删除、导出 Group XML、自动布局、在此导入 Group XML、在这里创建新 Group、复制/剪切/粘贴 | 文档确认 |
| 子画布 | 文档里没有"进入/退出 Group 子画布"的说法，交互都是在同一张画布上原地展开/折叠 | 推测（依据是文档中只有双击折叠/展开） |

> 推论：ResourceGroup 的成员关系不靠几何位置（没拖进去也属于它），说明 RVS 的归属关系是**显式存储**的，不是按坐标算出来的。【推测，依据为上表】

### 1.2 端口暴露机制

- 普通 Group 有两类端口区：**上方两侧的 IO 端口区**（固定有 start、finished、failed，可以加自定义端口），和**下方两侧的镜像端口区**（MirrorInput、MirrorOutput）。【文档确认】
- 添加端口：从任一内部算子的端口拖线到 IO 端口区松开，就自动生成一个**同名**端口，每个端口有**内外两端**。数据信号和控制信号都可以这样暴露。【文档确认】
- 连线规则和普通算子一样，但 Group 的 IO 端口**内外两端都要接上**才起作用。【文档确认】
- 端口可以删除和重命名，但自带的 finished、failed 端口不能删。【文档确认】
- 端口数据类型：文档没有单独说明。从"同名端口自动生成"和"只有相同类型的数据端口才能互连"两点看，Group 端口的类型应该继承自第一次拖出它的那个内部端口。【推测】

### 1.3 参数暴露

- 在"Group 参数面板"里，把内部某个算子参数的"是否输出"勾上，还可以改个 Group 参数名，然后点更新。之后选中这个 Group，属性栏里就能看到这个组参数，用来集中调参。【文档确认】

### 1.4 执行 / 触发语义

- RVS 有两种连线：**控制连接**（橙色 ▶，不分类型，可以互连）和**数据连接**（蓝色 ●/■，类型必须一致）。算子的 start 被触发后运行一次，结束后由 finished 或 failed 发出信号。另外还有 stop/reset/iterate 等控制端口。【文档确认】
- 运行 Group：如果 Group 的输入端口接了线，就可以从外部触发；没接线时，可以在 Group 内放一个 Trigger 来触发。【文档确认】
- 循环：普通连线只能往后流，不能成环。要做循环，就把后面算子 B 的输出接到 MirrorOutput，这时 MirrorInput 会自动出现同名端口，再把它接回前面算子 A 的输入。文档里的例子是用 finish → MirrorOutput、MirrorInput → start 来遍历目录。【文档确认】
- Foreach 本身是一个普通算子（靠 iterate 控制端口一次输出一个元素），不是一种 Group。Trigger 支持 loop 循环触发。【文档确认】
- Group 自己的 finished/failed 什么时候发出（比如内部任一算子 failed 时 Group 算不算 failed），文档没说明。【未验证】
- 运行状态有五种颜色：灰=未触发、绿=成功、蓝=线程中持续运行、黄=failed、红=严重错误。【文档确认】

### 1.5 嵌套与复用

- 嵌套：Group 内可以再建 Group，也可以在 Group 内导入 Group XML。【文档确认】
- 模板：可以把一个 Group 导出成 `*.group.xml`，再导入到算子图背景或另一个 Group 内。导入方式有三种：右键导入、从文件夹拖拽进来、放到 `runtime/group_xml` 目录（会以灰色模板图标出现在列表里，可直接拖用）。【文档确认】
- 工程文件本身是 XML，里面包含项目结构和算子输入输出信息。【文档确认】group.xml 的具体结构文档没有给出。【未验证】

---

## 2. 问题二(a)：Sz3D 当前现状（证据）

### 2.1 已完成的 Group 相关工作

两次先前的任务都已经 APPROVED：
- `.agents/tasks/node-group-phase1/`（`task.json` status=completed，`review.json` verdict=APPROVED）：新增了 `GroupModel`、`GroupMembership`、`GraphModel.Groups/AddGroup/RemoveGroup`、`GroupDto`、`CanvasItemViewModel`、`GroupViewModel`、XAML `GroupingNode` 和"新建分组"按钮。计划里明确排除了"嵌套分组、折叠/展开、按成员自动调整大小"（`plan.md`"不在范围内"一节）。
- `.agents/tasks/nodify-group-drag/`（`review.json` verdict=APPROVED）：改成由视图模型按位移量平移成员（`GroupTranslation`），把 `GroupingNode.MovementMode` 设为 `Self`，并接上 `ItemsDragStarted/CompletedCommand`。评审遗留了三项非阻断问题：`GroupTranslation.ApplyDelta` 是死代码；拖拽时序只能靠人工验证；视图模型协调层没有单测。

### 2.2 代码现状逐项【代码确认】

| 方面 | 现状 | 出处 |
|---|---|---|
| 分组模型 | `GroupModel` 只有 Id/Title/X/Y/Width/Height/Color，**没有成员列表、父分组、端口、折叠状态** | `src/Sz3D.Core.Infrastructure/Graph/GroupModel.cs` |
| 成员判定 | 纯几何判断：节点左上角落在矩形内（闭区间），多个分组重叠时取面积最小的 | `Graph/GroupMembership.cs:18-22, 48-53` |
| 图模型 | `GraphModel.Groups` 只是并列的集合，`RemoveGroup` 不碰节点和连线 | `Graph/GraphModel.cs:46, 77-97` |
| 节点模型 | `NodeModel` 没有归属字段 | `Graph/GraphModel.cs:10-22` |
| 归属映射 | `_membership` 只在新建/删除分组、拖拽结束时重算，**没有任何地方读取** | `ViewModels/NodeEditorViewModel.cs:339-349, 228` |
| 拖拽随动 | 拖拽开始时按几何拍成员快照，拖动过程中按位移量平移 | `NodeEditorViewModel.cs:207-249` |
| 渲染 | `ItemsSource="{Binding Items}"`（节点和分组混在一个集合里），`GroupingNode` 设了 `CanResize`、`MovementMode="Self"`，右键菜单只有"删除分组" | `MainWindow.xaml:383, 389-390, 413-423` |
| Nodify 能力 | `GroupingNode` 只有 HeaderBrush/CanResize/ActualSize/MovementMode/Resize*Command 等属性，**没有内置折叠和端口** | `~/.nuget/packages/nodify/7.3.0/lib/net10.0-windows7.0/Nodify.xml`（`P:Nodify.GroupingNode.*`） |
| 序列化 | `GraphDto.Groups`（`GroupDto` 与 `GroupModel` 字段一一对应），保存和加载都已接通 | `Models/ProjectDtos.cs:19, 23-32`；`NodeEditorViewModel.cs:444-462, 517-540` |
| JSON 选项 | 默认的 `JsonSerializerOptions`（没设 `UnmappedMemberHandling`），因此**未知字段会被忽略**，新旧版本互读都安全 | `Services/ProjectSerializer.cs:17-22` |

### 2.3 和 Group 设计直接相关的核心机制【代码确认】

- **端口标识**：`PortId(Guid NodeId, string PortName)`（`GraphModel.cs:7`）。连线是 `ConnectionModel{OutputPort, InputPort}`（`:27-35`），每个输入端口只能接一条线，新线会替换旧线（`:107-108`）。
- **防环**：`WouldCreateCycle` 在节点粒度上做 DFS 可达性检查（`GraphModel.cs:125-137`）。
- **拓扑排序**：Kahn 算法（`GraphModel.cs:142-166`）。`inDegree` 字典**只以 `Nodes` 的 Id 为键**（`:144-146`），如果连线指向一个不在 `Nodes` 里的 Id（比如直接用 Group 的 Guid 当端口宿主），就会抛 `KeyNotFoundException`。这是不能"把 Group 本身当端口宿主而不建代理节点"的直接原因。
- **实际执行循环在 ViewModel 里，不在 `ExecutionEngine`**：`NodeEditorViewModel.ExecuteAsync`（`:572-599`）按拓扑序逐个执行，`store[conn.InputPort] = store[conn.OutputPort]` 传递引用（`:583`），传的是 `CancellationToken.None`（`:588`），节点抛异常只记日志、**后续节点照常执行**（`:591-596`）。`ExecutionEngine.RunAsync`（`Execution/ExecutionEngine.cs:23-54`，按 Wave 并行）没有接入（`docs/算子调用流程.md` §3.3）。
- **PortValue 没被使用**：`Models/DataModels.cs:33-40` 定义了 `PortValue`，但执行路径里传的是原始对象（`docs/算子调用流程.md` §3.3）。
- **连线没有类型校验**：`TryCreateConnection` 只调用 `_graph.Connect`（`NodeEditorViewModel.cs:375-383`）。`PortTypeRegistry.AreCompatible`（`Graph/PortTypeRegistry.cs:15-20`）在 WPF 中**没有引用**。
- **没有控制信号**：端口只有 `PortDescriptor(Name, DataType, Direction, IsList)`（`Contracts/INodePlugin.cs:22-26`），没有 start/finished/failed。`TriggerNode` 只是输出一个 `bool` 数据（`Core.Operators/Basic/TriggerNode.cs:11-20`）。`ConditionalNode` 只把数据写到 True 或 False 其中一个端口，没写的那个端口下游 `GetInput` 会抛"没有数据"（`ConditionalNode.cs:21-28`；`NodeEditorViewModel.cs:664-666`）。也就是说，现在是**单次 DAG 数据流**。
- **撤销/重做没接入**：`UndoRedoManager`/`BatchCommand` 已经存在（`Graph/UndoRedoManager.cs:15-64`），`GraphCommands.cs:20-50` 也有 Add/Remove/MoveNode 命令，但 WPF 里没有任何地方实例化 `UndoRedoManager`（grep `Undo|Redo` 只在 `GraphCommands.cs` 命中）。
- **算子注册**：`NodeLibrary` 用 `[NodeType]` 加反射，`TypeId = "{程序集名}:{类名}"`（`Services/NodeLibrary.cs:65-70`）。加载项目时，不在目录里的 TypeId 会被**跳过**（`NodeEditorViewModel.cs:479-487`）。所以内置代理节点必须走一个独立的内置注册表，否则存盘再读回来会丢失。
- **插件契约**：仓库里没有独立的 `RVS.PluginContract`/`Sz3D.PluginContract` 项目，契约都在 `Sz3D.Core.Infrastructure`（`NodeBase.cs`、`Contracts/*`）。`PluginLoader` 是可回收的 ALC（`Plugins/PluginLoader.cs:7-8`），但没有接入。
- 示例算子 `Image2DNodeRunner.Run` 从 `ctx.GetInput<byte[]>("Image")` 读输入、经 `SetOutput` 输出，异常时回退为输出原输入（`Plugins.Algorithms/Image2D/Image2DNodeRunner.cs:45-70`）。算子只认 `INodeExecutionContext`，**完全不知道 Group 的存在**，这正是代理节点方案能做到零侵入的前提。

### 2.4 差距清单（现状 vs RVS 式 Group）

| RVS 能力 | Sz3D 现状 | 差距 |
|---|---|---|
| 显式归属（容器） | 几何推算，`_membership` 没人读 | 缺 `ParentGroupId` |
| "Group 选中算子" / UnGroup | 只有"新建空分组" | 缺 |
| IO 端口（自定义数据端口，内外两端） | 无 | 缺（最核心） |
| start/finished/failed 控制端口 | 系统里没有控制流 | 缺（需要先有控制流模型） |
| Mirror 端口（循环） | 不允许成环，没有迭代执行 | 缺 |
| 折叠/展开、锁定 | GroupingNode 不支持 | 缺 |
| Group 参数面板（暴露参数） | 无 | 缺 |
| 嵌套 | 几何上取最小面积的分组，没有父子语义 | 缺 |
| 导出/导入模板 | 无 | 缺 |
| Group 运行状态 | `ExecutionState` 连节点自己都没有 UI 绑定 | 缺 |
| 跨边界连线、类型校验 | 连普通连线都不做类型校验 | 缺 |
| 撤销/重做 | 整个画布都没接入 | 缺（前置条件） |

---

## 3. 问题二(b)：推荐方案（已决策）

### 3.1 数据模型：显式归属容器 + 扁平存储（不采用 CompositeNode）

| 方案 | 优点 | 缺点 |
|---|---|---|
| A. 纯视觉分组（现状） | 简单 | 无法暴露端口、折叠后当算子用、复用，和 RVS 差距最大 |
| B. CompositeNode（`NodeBase` 子类内含子 `GraphModel`，执行时递归） | 封装彻底，天然能当算子用 | 要改执行引擎（重入、上下文转发、`LiveFrameSink` 透传）；子图编辑要切画布或再嵌一个编辑器；连线和防环跨两层图很难做；序列化要改成树形；`NodeLibrary` 的反射实例化也套不上 |
| **C. 显式归属 + 扁平存储 + 边界代理节点（推荐）** | 所有节点仍在一个 `GraphModel` 里，Connect/防环/Kahn/执行/序列化**基本不改**；对应 RVS"同一画布原地展开/折叠"的交互；嵌套只是父指针 | 折叠视图要自己写一个视图模型；作用域规则要在 Connect 里补上 |

**决策：C。** RVS 的 Group 在交互上是同一画布上的原地容器（1.1），执行上折叠后才"像算子"（1.4），这和"扁平存储、视觉上按层级折叠"完全吻合。现有引擎是扁平 DAG，C 能零改动复用。

具体字段：
- `NodeModel` 增加 `Guid? ParentGroupId`（null 表示根，相当于 RVS 的 MainGroup，不需要建一个真的根 Group 对象）。
- `GroupModel` 增加 `Guid? ParentGroupId`、`bool IsCollapsed`、`bool IsLocked`、`List<ExposedParameter> ExposedParameters`（`ExposedParameter(Guid NodeId, string ParameterName, string Alias)`）。
- `GraphModel` 新增 `SetParent(Guid itemId, Guid? groupId) → Result`（防止 Group 父链成环，锁定的 Group 拒绝加入）、`GetMembers(groupId, recursive)`、`GetScope(nodeId)`。
- `GroupMembership`（几何）保留，但只用在两处："拖拽结束时判断落入了哪个 Group"，以及打开 1.0 文件时迁移。

### 3.2 端口暴露：GroupInput / GroupOutput 代理节点

**决策**：每个 Group 端口是一个内置代理节点 `NodeModel`，`Instance` 为直通实现：
- `GroupInputNode`：`ParentGroupId = 该 Group`。输入端口 `In`（外侧，属于父作用域），输出端口 `Out`（内侧，属于 Group 作用域）。
- `GroupOutputNode`：输入 `In`（内侧），输出 `Out`（外侧）。
- 两者都有实例级的 `PortName`（显示名，对应 RVS 的同名端口）和 `PortType`（`Type`，创建时从第一条内部连线的 `PortDescriptor.DataType` 推断，对应 RVS 的自动同名端口）。`InputPorts`/`OutputPorts` 按实例返回（`NodeBase` 的端口本来就是实例属性，见 `NodeBase.cs:15-18`，契约不用改）。
- `ExecuteAsync`：`ctx.SetOutput("Out", ctx.GetInput<object>("In"))`，只传引用、不拷贝。外侧没接线时，记一条 warning，什么也不输出（下游 `GetInput` 会报"没有数据"，和 RVS"内外两端都接才有意义"一致）。

不选"Group 自身当端口宿主 + 端口映射表"的理由：`PortId.NodeId` 指向 Group 的 Guid 会让 `TopologicalOrder` 抛异常（`GraphModel.cs:144-146`）；而且所有 Group 端口会合并成一个可达性顶点，`WouldCreateCycle` 会报假环。代理节点让每个端口成为独立的顶点，现有算法直接就是正确的。

代理节点放在 `Sz3D.Core.Infrastructure/Graph/Grouping/`，**不加 `[NodeType]`**（不出现在算子列表）。用 `BuiltinNodeRegistry` 提供 TypeId `"Sz3D.Core.Infrastructure:GroupInputNode"` / `":GroupOutputNode"` 和工厂，`LoadProjectFile` 构建 catalog 时合并进去（`NodeEditorViewModel.cs:479`）。

### 3.3 执行引擎

- **阶段 1–3（无循环）**：不改调度。代理节点是普通节点，Kahn 排序自然把 Group 展平。引用按现有方式 `store[in] = store[out]` 传递（`NodeEditorViewModel.cs:583`）。如果将来要省掉直通的开销，可以加一个 `GraphFlattener` 在排序前把"外部→代理→内部"折成直连。这只是性能优化，不是必需的。
- **Group 状态**：新增 `GroupExecutionStateAggregator`，规则是：任一成员 Error 则 Group 为 Error；有成员 Running 则为 Running；全部 Completed 则为 Completed（对应 RVS 的绿/红；"failed=黄"要等有了 failed 语义再加）。
- **错误传播（借这次一起修，Group 内尤其需要）**：把现在"失败后继续跑"（`:591-596`）改成"失败节点的下游**跳过**，标为 Idle 并记日志"。这样一个 Group 失败时，下游不会一连串报"没有数据"。
- **取消**：`ExecuteAsync` 增加 `CancellationToken cancellationToken` 参数，替换 `CancellationToken.None`（`:588`），由 `MainViewModel.StopCommand` 触发。代理节点在每次执行前 `ThrowIfCancellationRequested`。
- **单独运行某个 Group**（RVS 的"运行 Group"）：取 Group 的成员（递归）加上它的代理节点组成子集，用同样的 Kahn 排序执行。外侧输入从上一次整图运行缓存的 `store` 里取（这要求把 `store` 提升为 ViewModel 字段）。
- **触发信号**：系统目前没有控制流（2.3）。**决策**：阶段 1–3 不引入 start/finished/failed 控制端口，Group 跟随整图一次性运行（对应 RVS 里"外部触发"这条路径）。如果以后要做控制流，那是整个引擎的范式升级，不是 Group 专属的工作（见 §4 阶段 5）。
- **循环 Group（Mirror）**：阶段 4 新增 `GroupKind.Loop`。Mirror 端口对不存成连线（避免破坏 DAG），而是存成 `MirrorPair(Guid MirrorOutputProxyId, Guid MirrorInputProxyId)`。执行时，外层拓扑排序把 Loop Group 当成一个超级节点（外层排序时把它的成员当作一个整体），由 `LoopGroupExecutor` 按"最大迭代次数 / 某个 bool 终止端口"重复执行内部拓扑序，每一轮把 MirrorOutput 的值写入 MirrorInput。这是方案 C 中唯一需要递归调度的地方，影响范围限定在 Loop Group。

### 3.4 跨边界连线与类型校验（`Result<T>`）

在 `GraphModel.Connect`（`GraphModel.cs:101-113`）前面加两道校验，都返回 `Result<ConnectionModel>.Fail(...)`：

1. **作用域规则**（新 `GroupScopeValidator`）：
   - 普通节点的作用域就是它的 `ParentGroupId`。
   - `GroupInputNode.In` 和 `GroupOutputNode.Out` 的作用域是"所属 Group 的父作用域"（外侧）；`GroupInputNode.Out` 和 `GroupOutputNode.In` 的作用域是"所属 Group"（内侧）。
   - 只有**同一作用域内的两个端口**才能连线，否则返回失败："不能跨越 Group 边界直接连线，请通过 Group 端口连接"。
2. **类型兼容**：从 `NodeModel.Instance.OutputPorts/InputPorts` 找到 `PortDescriptor.DataType`，用 `PortTypeRegistry.AreCompatible` 判断（`PortTypeRegistry.cs:15-20`）。`object` 输入端口照常兼容所有类型（`IsAssignableFrom`）。失败消息为"端口类型不兼容：X → Y"。`GraphModel` 通过构造参数注入 `PortTypeRegistry`（默认 `new()`），现有测试的调用方式不受影响。
3. 防环保持节点粒度。因为代理节点是独立顶点，跨边界的环会被正确检测到。

`NodeEditorViewModel.TryCreateConnection`（`:375-383`）在失败时把 `result.Error` 写进日志面板（现在是静默返回 false）。

### 3.5 序列化扩展（向后兼容）

- `NodeDto` 增加 `Guid? GroupId`。
- `GroupDto` 增加 `Guid? ParentGroupId`、`bool IsCollapsed`、`bool IsLocked`、`string Kind = "Normal"`、`List<ExposedParameterDto> ExposedParameters`、`List<MirrorPairDto> MirrorPairs`（阶段 4）。
- 代理节点按普通 `NodeDto` 存储（使用内置 TypeId），`Parameters` 存 `PortName` 和 `PortType`（`Type.AssemblyQualifiedName`）。这样复用现有的参数通道（`NodeDto.Parameters`，`ProjectDtos.cs:40-41`），不需要新增 DTO 类型。
- `ProjectFile.FormatVersion` 改为 `"1.1"`。
- **读取 1.0 文件**：如果所有 `NodeDto.GroupId` 都是 null，而 `Groups` 不为空，就按 `GroupMembership.GroupContaining` 做一次几何迁移来设置归属，行为和现在一致。
- **旧版本程序读 1.1 文件**：未知字段会被忽略（`ProjectSerializer.cs:17-22`）。代理节点 TypeId 未知会被跳过（`:486`），Group 内的数据流在旧版本里会断，但不会崩溃。这一点在发布说明里写清楚即可。
- **模板文件**：`*.sz3dgroup`（JSON，`GroupTemplateDto { FormatVersion, Root GroupDto, Groups, Nodes, Connections }`），只包含 Group 子树和内部连线（作用域完全落在子树内的连线）。导入时**全部重新分配 Guid**（维护一张 oldId→newId 映射，连线和 `ParentGroupId` 一起替换）。模板目录用 `./config/group_templates/`，对应 RVS 的 `runtime/group_xml`，在算子列表里作为"Group 模板"类别显示。

### 3.6 UI（Nodify）

- **展开态**：继续用 `GroupingNode`，换一个 `ControlTemplate`：Header 加折叠按钮，左右两侧加端口条，端口条绑定该 Group 的代理节点。代理节点在展开态**不作为独立节点渲染**，内侧连接点显示在端口条的内边缘，外侧连接点显示在外边缘。实现上，`GroupViewModel` 暴露 `Inputs/Outputs : ObservableCollection<GroupPortViewModel>`，每个 `GroupPortViewModel` 持有两个 `ConnectorViewModel`（Inner/Outer，指向代理节点的 `In`/`Out`）。连线的 `Anchor` 绑定方式和现在一样（`MainWindow.xaml:22-28`）。
- **折叠态**：双击 Header 切换 `IsCollapsed`（锁定时不响应）。折叠时把这个 Group 及其所有后代从 `Items` 移除，换上一个 `CollapsedGroupViewModel : CanvasItemViewModel`，用 `nodify:Node` 渲染。它的 `Input`/`Output` 就是各端口的 Outer 连接器，所以外部连线不用重建。`Connections` 改成"可见连线"视图：两端都可见的连线才显示，内部连线在折叠时隐藏。
- **不做"进入子画布"**：RVS 本身是原地折叠（1.1），而且子画布需要第二个编辑器和导航栈，成本高、收益低。
- **归属变化**：在 `OnItemsDragCompleted`（`NodeEditorViewModel.cs:223-229`）里，如果节点落点进了或离开了某个 Group（几何判断取最内层），且目标 Group 未锁定，就调用 `SetParent`。如果这个节点有连线会因此跨越边界，**自动插入代理节点并改接连线**（对应 RVS 的"Group 选中算子"效果），整个过程作为一个撤销步骤。这一步替换掉现在没人读的 `_membership`。
- **命令**：`GroupSelectedCommand`（以选区包围盒新建 Group，把选中项设为成员，为跨边界连线自动生成代理节点）、`UngroupCommand`（每个代理节点"外侧源 → 内侧目标"改回直连后删除代理，成员的 `ParentGroupId` 改成上一级，删除 Group）、`ToggleCollapseCommand`、`ToggleLockCommand`、`ExportGroupCommand`、`ImportGroupCommand`、`OpenGroupParametersCommand`。
- **删除 Group**：保持现在"只删框、保留成员"（`GraphModel.cs:90-97`）。对应地，成员上移到父作用域，代理节点按 Ungroup 的逻辑改回直连。另外提供"删除 Group 及内容"作为第二个菜单项。RVS 删除时成员去留未验证（1.1），这里取更安全的默认行为。
- **撤销/重做**：前置条件是先把 `UndoRedoManager` 接入 `NodeEditorViewModel`（现在没接，见 2.3）。Group 的各操作封装成 `IGraphCommand`，复合操作（Group 选中算子、Ungroup、导入）用 `BatchCommand`（`UndoRedoManager.cs:59-64`）。
- **参数暴露**：属性面板选中 Group 时，按 `ExposedParameters` 找到对应成员的 `ParameterViewModel`，以 `Alias` 显示（同一个对象实例，编辑直接生效）。"Group 参数面板"对话框列出成员的全部参数，带"是否输出"勾选框和别名列。

### 3.7 嵌套与模板复用

- 嵌套 = `ParentGroupId` 链。`SetParent` 时检查目标不是自己或自己的后代。折叠时递归隐藏后代。作用域规则天然支持多层：从外层接到深层内部节点，需要逐层经过代理节点（和 RVS 每层 Group 各有端口一致）。
- 模板见 3.5。导入到某个 Group 内时，把根 Group 的 `ParentGroupId` 设为目标 Group。

### 3.8 对插件契约的影响

- **不改** `NodeBase`、`INodePlugin`、`INodeExecutionContext`、`PortDescriptor`、`NodeTypeAttribute`、`NodeParameterAttribute`。第三方算子不感知 Group（2.3 最后一条）。
- 新类型（`GroupInputNode`、`GroupOutputNode`、`BuiltinNodeRegistry`、`GroupScopeValidator`、`GroupExecutionStateAggregator`、`LoopGroupExecutor`）全部放在 `Sz3D.Core.Infrastructure` 内部。建议标 `internal` 或放进 `Sz3D.Core.Infrastructure.Graph.Grouping` 命名空间，不作为公开契约发布。
- 唯一可能影响第三方的点：连线开始做类型校验以后，以前能连上的"类型不匹配"连线会被拒绝。旧项目文件加载时 `Connect` 会失败。**建议**：加载路径（`LoadProjectFile` 第 2 步，`NodeEditorViewModel.cs:507-514`）遇到类型不兼容的旧连线时，**保留连线并告警**（加一个 `skipTypeCheck` 参数），只对新建连线严格校验。

---

## 4. 问题二(c)：分阶段实施建议

每个阶段都能独立构建和测试。验证命令：`dotnet build d:\kiro\Sz3D\Sz3D.sln`；`dotnet test d:\kiro\Sz3D\tests\Sz3D.Core.Infrastructure.Tests`（目前有 23 个测试，见 `nodify-group-drag/verification.md`）。WPF 交互需要在 VS/Rider 里手动验证。

**阶段 0（前置，独立）**：把撤销/重做接进画布；`ExecuteAsync` 接入取消；失败节点的下游跳过。
- `src/Sz3D.Presentation.WPF/ViewModels/NodeEditorViewModel.cs`、`ViewModels/MainViewModel.cs`、`Commands/GraphCommands.cs`
- 测试：`tests/Sz3D.Core.Infrastructure.Tests/UndoRedoManagerTests.cs`（已有）

**阶段 1：显式归属 + 嵌套 + Group 选中算子 / UnGroup（还没有端口）**
- `src/Sz3D.Core.Infrastructure/Graph/GraphModel.cs`（`NodeModel.ParentGroupId`、`SetParent`、`GetMembers`）
- `src/Sz3D.Core.Infrastructure/Graph/GroupModel.cs`（`ParentGroupId`、`IsCollapsed`、`IsLocked`）
- `src/Sz3D.Core.Infrastructure/Models/ProjectDtos.cs`（`NodeDto.GroupId`、`GroupDto` 新字段、FormatVersion 1.1）
- `src/Sz3D.Presentation.WPF/ViewModels/NodeEditorViewModel.cs`（拖拽结束时调用 `SetParent`、删除 `_membership`、1.0 迁移、新命令）
- `src/Sz3D.Presentation.WPF/ViewModels/GroupViewModel.cs`、`MainWindow.xaml`（工具栏的 Group/UnGroup、右键菜单）
- 测试：`tests/.../GroupModelTests.cs`、`ProjectDtoSerializationTests.cs`（读 1.0 → 迁移；1.1 往返）、新增 `GroupHierarchyTests.cs`（父链防环、递归成员）
- 这个阶段 Group 内外仍允许直接连线（作用域规则留到阶段 2）

**阶段 2：Group 端口（代理节点）+ 作用域和类型校验**
- 新增 `src/Sz3D.Core.Infrastructure/Graph/Grouping/GroupInputNode.cs`、`GroupOutputNode.cs`、`BuiltinNodeRegistry.cs`、`GroupScopeValidator.cs`
- 修改 `Graph/GraphModel.cs`（`Connect` 前置校验、注入 `PortTypeRegistry`）、`Graph/PortTypeRegistry.cs`（不改，只接入）
- 修改 `NodeEditorViewModel.cs`（`LoadProjectFile` 合并内置 catalog（`:479`）、`TryCreateConnection` 把失败写入日志、Group 选中算子时自动插入代理节点、Ungroup 时改回直连）
- 新增 `ViewModels/GroupPortViewModel.cs`；修改 `GroupViewModel.cs`、`MainWindow.xaml`（GroupingNode 模板加端口条）
- 测试：新增 `GroupScopeValidatorTests.cs`、`GroupPortExecutionTests.cs`（用一个 fake `INodeExecutionContext` 验证直通是按引用传递）、`GraphModelTests.cs` 补上类型不兼容和跨边界的失败用例；可选加 FsCheck 属性测试：随机生成嵌套和连线，"Group 选中算子 → UnGroup"往返后连线语义等价

**阶段 3：折叠/展开、锁定、参数暴露、Group 状态、模板导入导出**
- 新增 `ViewModels/CollapsedGroupViewModel.cs`、`Services/GroupTemplateSerializer.cs`、`Core.Infrastructure/Models/GroupTemplateDto.cs`（或者放进 `ProjectDtos.cs`）、`Core.Infrastructure/Graph/Grouping/GroupExecutionStateAggregator.cs`
- 修改 `NodeEditorViewModel.cs`（`Items` 和可见连线的切换、单独运行 Group）、`MainWindow.xaml`（双击折叠、"Group 参数面板"对话框、模板列表）、`MainWindow.xaml.cs`（双击和拖入 `.sz3dgroup` 文件，只做事件转发）
- 测试：模板导入时 Guid 重新分配的正确性、`ExposedParameters` 往返、状态聚合规则

**阶段 4：循环 Group（Mirror 端口）**
- 新增 `Core.Infrastructure/Graph/Grouping/LoopGroupExecutor.cs`、`MirrorPair`
- 修改 `GroupModel.cs`（`Kind`）、`ProjectDtos.cs`（`MirrorPairs`）、`NodeEditorViewModel.ExecuteAsync`（外层排序时把 Loop Group 当超级节点）
- 测试：迭代次数、Mirror 值逐轮传递、取消

**阶段 5（可选，范式级）**：引入 RVS 式的控制信号（start/finished/failed）。这需要在 `PortDescriptor` 里加一个端口种类，或者约定一个 `ControlSignal` 数据类型，影响整个引擎和插件契约，应当单独立项评估，**不应该作为 Group 的附属工作**。

---

## 5. 未验证 / 风险

- 图漾 `group.xml` 的内部结构、Group 的 finished/failed 发出规则、删除 Group 时成员的去留：官方文档都没有说明，以上设计取了保守的默认。
- 图漾的 `res1.percipio.xyz` 资源 PDF 有反爬 JS 挑战，没有获取。结论全部基于 `doc.percipio.xyz/rvs/latest` 的 HTML 页面。
- 代理节点在展开态"不作为独立节点渲染、连接点挂在 GroupingNode 端口条上"，依赖自定义 `GroupingNode` 模板里的 `nodify:Connector` 能正确更新 `Anchor`。这在 Nodify 7.3.0 下需要做原型验证。
- 折叠态 `Items` 的增删会触发 Nodify 容器重建，需要确认选择状态和连线锚点不会闪烁。
- 加载旧项目时的类型兼容放行策略（3.8）属于行为决策，实现前建议向用户确认。
- 本报告没有运行应用，所有运行时行为都只是从代码推断。
