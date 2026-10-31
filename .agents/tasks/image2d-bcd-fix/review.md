# 2D 流程修复：输出取图顺序、runner 缺输入回退、节点执行状态高亮

这次改动修了 2D 演示流程里的三个小问题。B：`NodeEditorViewModel.ExtractOutputs` 原来按节点插入顺序取图，现在改为复用 `ExecuteAsync` 已经算好的拓扑序并倒序遍历。叶子阶段取最下游的 `byte[]`；兜底阶段只看 `Completed` 的节点，并通过现有的 `log` 回调记一条 warning。C：`Image2DNodeRunner` 把 `GetInput` 移进 try，缺输入时走现有的 `LogError` + `fallback(null)`。D：`NodeViewModel` 新增带变更通知的 `ExecutionState`，每次运行开始时全部复位为 Idle，XAML 用 DataTrigger 把边框颜色映射为黄、绿、红。三项都满足需求，回归测试能区分新旧逻辑，没有发现阻塞问题。OpenCV 相关的既有改动没有被 revert（只看了 `git status`/`diff`，没有逐字节比对）。

Watch for：兜底 warning 在内置 2D 算子组成的真实流程里基本不会触发（likely）。原因有两个：runner 失败时总会写回退输出；`UiContext` 的输入和输出共用同一套 `PortId` 键，这是既有问题。另外，叶子阶段不检查执行状态，失败节点写了一半的叶子输出会被直接显示，而且不告警（confirmed）。这两点都不阻塞本次需求。

**Verdict**: APPROVED

## High-level view

B 的核心是让“执行”和“取图”共用同一个拓扑序。`order` 只算一次，然后传给 `ExtractOutputs`；倒序遍历时第一个命中的就是最下游，节点内部仍按端口声明顺序遍历，所以轮廓检测仍优先取 `Image`。兜底阶段加了 `Completed` 过滤，并记录图像来源节点，用来生成 warning 文案「末端节点无图像输出，2D 视图显示的是「{DisplayName}」的结果」。没有实现“跟随选中节点”，符合需求。

C 是一个局部改动：`input` 先在 try 外声明为 null，读取放进 try，现有的 `catch … when (ex is not OperationCanceledException)` 负责记日志和回退。没有空 catch，取消信号仍然向上抛。

D 的状态同时写到 Core 的 `NodeModel.ExecutionState` 和 VM 的 `NodeViewModel.ExecutionState`，Core 模型保持 POCO。VM 只用了 `NodeExecutionState` 枚举，没有引用 `System.Windows.Controls`。XAML 的 Style 用 `BasedOn` 继承隐式样式，Idle 时外观不变；黄色避开了蓝色的选中色。code-behind 没有改动。

测试方面，B 有三个用例：叶子取最下游、兜底取最后成功节点并告警、兜底跳过半途失败的节点。另有一个 D 状态/复位用例。C 有缺输入的单输出、多输出和已取消三个用例。按插入顺序取图的旧逻辑在前三个 B 用例上都会得到不同的宽度，所以这些测试能区分新旧行为。

<details>
<summary>Issues (4)</summary>

1. **兜底 warning 实际难以触发**（likely，非阻塞）：内置 runner 失败时总会写出回退输出，再加上 `UiContext` 输入和输出同名时共用一个键（既有问题），末端节点失败时叶子阶段仍能取到图，不会进入兜底，也就不会告警。建议在汇报里告诉用户，或者另开任务拆分输入/输出的键空间。
2. **叶子阶段不过滤失败节点**（confirmed，非阻塞）：`TryCollect(leafOnly: true)` 不检查 `ExecutionState`，节点写了部分叶子输出后抛异常，2D 视图会直接显示这个半成品，而且没有 warning，和兜底阶段的 `Completed` 过滤不一致。可以考虑叶子阶段也跳过 `Error` 节点，或者这种情况也告警。
3. **取消用例没有覆盖改动行**（confirmed，非阻塞）：`MissingInput_CancelledToken_StillThrows` 在 try 之前就被 `ThrowIfCancellationRequested` 拦下了，改动前也能通过，验证不到“GetInput 抛出的 OperationCanceledException 不会被 catch 吞掉”。如有需要，可以加一个 GetInput 抛 OCE 的上下文用例。
4. **“运行中”黄色多数时候看不到、未做界面目视验证**（confirmed，已披露）：节点同步执行，UI 线程来不及重绘；RVS 正在运行，bin 被锁，只验证了 XAML 编译。用户需要关闭 RVS、重新构建后再确认。

</details>

<details>
<summary>Details</summary>

### 叶子阶段与兜底阶段对失败节点的处理不一致

```
ExecuteAsync: order = TopologicalOrder()   ← 执行和取图共用
   ├─ 复位全部 Idle → Running → Completed / Error
   └─ ExtractOutputs(store, order, log)
        ├─ 叶子阶段：倒序，跳过已连线的输出端口，不看状态
        └─ (img/cloud 都为空) 兜底阶段：倒序，只看 Completed → 命中图像时记 warning
```

兜底阶段明确排除了 `Error` 节点，理由是失败节点可能只写了部分输出。但叶子阶段没有这条过滤：一个节点写出叶子 `byte[]` 后抛异常，它的半成品会在叶子阶段被选中，而且不会告警。按需求的字面要求（叶子阶段取最下游 `byte[]`），这不算违规，所以不阻塞。不过两个阶段对同一类数据的信任程度不同，后续可以统一。

### warning 在真实 2D 流程里基本不会出现

coder-notes 已经披露，`UiContext.GetInput` 和 `SetOutput` 都用 `new PortId(node.Id, portName)` 作为键，传播时 `store[conn.InputPort] = …` 写入的键和同一节点同名输出端口的键是同一个。所有内置 2D 算子的输入、输出都叫 `Image`，所以末端节点即使失败、没有写输出，叶子阶段也会读到它的输入图像，显示的是上游结果，而且没有告警。另外，基于 runner 的算子失败时会 `fallback(input)`，本来就会写输出，状态也是 `Completed`。综合起来，只有末端节点完全不产出 `byte[]` 的流程（例如自定义节点只输出数值），或者第三方节点的输出端口不叫 `Image` 时，才会走到新的兜底分支和 warning。测试为了绕开这个问题，把 `ThrowingNode` 的输出端口命名为 `Result`，做法是对的，但这也说明测试场景和内置算子的实际场景不一样。键冲突是既有问题，不在本次范围内，不阻塞。

### C 的取消用例没有覆盖改动

另外两个 C 用例都能验证改动：改动前 `GetInput` 在 try 外抛异常，会直接冒泡，这两个用例会失败。取消用例则在 runner 入口的 `ThrowIfCancellationRequested` 就结束了，和这次的改动无关。现在 catch 范围包含了 `GetInput`，“上下文抛出的 OCE 仍然向上传播”这条语义没有被测到；从 `when` 过滤条件来看行为是正确的。

</details>

<details>
<summary>File map</summary>

- `src/Sz3D.Presentation.WPF/ViewModels/NodeEditorViewModel.cs`：B 拓扑倒序取图 + 兜底 warning；D `NodeViewModel.ExecutionState`、`SetExecutionState`、运行前复位。
- `src/Sz3D.Presentation.WPF/MainWindow.xaml`：D `xmlns:graph`，节点 Style 加三个 DataTrigger。
- `src/Sz3D.Plugins.Algorithms/Image2D/Image2DNodeRunner.cs`（未跟踪文件，仅 C 的局部改动在评审范围内）：`GetInput` 移进 try，类注释同步更新。
- `tests/Sz3D.Presentation.WPF.Tests/ViewModels/NodeEditorViewModelOutputTests.cs`（新增）：B 三个用例 + D 状态/复位用例。
- `tests/Sz3D.Plugins.Algorithms.Tests/Image2D/Image2DNodeRunnerTests.cs`（新增）：C 三个用例。
- 不在范围内：`AlgorithmPlugin.cs`、`ImageProcessingNodes.cs`、`Sz3D.Plugins.Algorithms.csproj`、`CvImageCodec.cs` 的 OpenCV 改动。

完整 diff：`git -C d:\kiro\Sz3D diff`，加上 `git status` 中列出的未跟踪文件。

</details>
