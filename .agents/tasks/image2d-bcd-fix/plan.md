# 实现计划：修复 2D 流程的问题 B / C / D

## 约束（每一项都必须遵守）

- 直接在 `d:\kiro\Sz3D` 工作区修改，不建 worktree。工作区里有未提交的 OpenCV 改动，涉及 `src/Sz3D.Plugins.Algorithms/Image2D/ImageProcessingNodes.cs`、`Sz3D.Plugins.Algorithms.csproj`、`AlgorithmPlugin.cs`、`Image2D/CvImageCodec.cs`、`Image2D/Image2DNodeRunner.cs`，以及 `tests/Sz3D.Plugins.Algorithms.Tests/` 下未跟踪的文件。这些改动必须保留：**不要 revert、不要 stash、不要 commit、不要 push**。`Image2DNodeRunner.cs` 只做下面问题 C 描述的局部修改。
- 用户的 RVS 程序正在运行，锁住了 `src\Sz3D.Presentation.WPF\bin\...`。**不要结束这个进程。** 所有 build/test 命令都要带 `--artifacts-path d:\kiro\Sz3D\.agents\tasks\image2d-bcd-fix\artifacts`，这样输出和 obj 都写到 artifacts 目录，不会碰被锁住的 bin。
- 编码规范：私有字段用 `_camelCase`；公共 API 写 XML 注释；`ArgumentNullException.ThrowIfNull`；捕获异常必须记日志；ViewModel 不引用 `System.Windows.Controls`；code-behind 里不写业务逻辑。

## 已核实的事实（下面的步骤都依赖这些）

- `GraphModel.TopologicalOrder()`（`src/Sz3D.Core.Infrastructure/Graph/GraphModel.cs`）已有实现，用 Kahn 算法，返回 `IReadOnlyList<NodeModel>`，遇到环会抛异常。`NodeEditorViewModel.ExecuteAsync`（第 572 行起）在第 576 行已经调用它。B 直接复用它的结果。
- `INodeExecutionContext`（`src/Sz3D.Core.Infrastructure/Contracts/INodeExecutionContext.cs`）只有 `GetInput<T>`，**没有 `TryGetInput`**。`UiContext.GetInput`（`NodeEditorViewModel.cs` 第 664–666 行）在端口没有数据时抛 `InvalidOperationException`。C 的修法是把读取移进 try，不改接口，因为改公共契约的影响面太大。
- 日志回调：`ExecuteAsync(Action<string, string> log)` 的签名是 `(level, message)`，level 取 `"info"`、`"warning"`、`"error"`。`MainViewModel.RunGraphAsync`（第 241 行）把它接到 `Logs.Add(new LogEntry(Now(), "rvs_kernel", level, msg))`。B 的 warning 用的就是这个 `log`。
- `NodeModel.ExecutionState` 是 `NodeExecutionState { Idle, Running, Completed, Error }` 类型的自动属性，没有变更通知。`NodeViewModel` 在 `NodeEditorViewModel.cs` 第 37–58 行，继承 `CanvasItemViewModel` → `ViewModelBase`。`ViewModelBase.Set(ref field, value, [CallerMemberName])` 会调用 `OnPropertyChanged`。
- 项目里没有 Converter 目录，也没有任何 `IValueConverter`。现有风格是在 XAML 里用 `Style.Triggers` 加 `DataTrigger`（`MainWindow.xaml` 第 335–367 行）。D 沿用 DataTrigger 写法。
- 节点外观：`MainWindow.xaml` 第 54–61 行是 `nodify:Node` 的隐式 Style（`BorderBrush=#3F3F46`、`BorderThickness=1`、`HeaderBrush=#0E639C`）。节点 DataTemplate 在第 397–408 行（`NodifyEditor.Resources` 里的 `<DataTemplate DataType="{x:Type vm:NodeViewModel}">`）。选中高亮用的是 ItemContainer 的 `SelectedBrush=#663D9BE9`（蓝色），所以“运行中”用**黄色**，避免和选中色混淆。
- `Image2DNodeRunner` 是 `internal static`，测试项目没有 `InternalsVisibleTo`。C 的测试通过公共节点驱动：`MedianBlurNode` 走单输出重载，`FindContoursNode` 走多输出重载（带 fallback）。
- 测试项目：`tests/Sz3D.Presentation.WPF.Tests`（`UseWPF=true`，引用 WPF 项目，已有测试在测试线程上直接创建 `NodeEditorViewModel`，并通过 `ImageHelper.BytesToBitmap` 解码图像，见 `Services/LiveCaptureServiceTests.cs`）；`tests/Sz3D.Plugins.Algorithms.Tests`（引用算法插件，已有 `Image2D/ImageProcessingNodesTests.cs`，里面用私有嵌套的 `FakeContext` 模式）。两个项目都用 xUnit 2.9.2，没有 Moq/FsCheck。
- `NodeEditorViewModel.AddOperator(OperatorDescriptor, Point)`、`Connect(from, outPort, to, inPort)`、`ExecuteAsync(log)`、`ImageOutput`、`Nodes` 都是 public。`OperatorDescriptor(TypeId, Category, Name, Description, IsPhase2, Func<NodeBase> Factory)` 是公共 record，测试可以自己定义 `NodeBase` 子类后注入。
- 不在本次范围：`GrayscaleNode`（第 59 行）和 `AffineTransformNode`（第 249 行，Scale≤0 分支）也在 runner 之外调用 `GetInput`。任务只要求修 runner，这两处不改，只在最终汇报里提一句。

## 设计决定

1. **B 的遍历顺序**：`ExecuteAsync` 把已经算好的 `order` 传给 `ExtractOutputs`，`ExtractOutputs` 内部用 `order.Reverse()` 遍历。理由：不重复排序，执行和取图用同一个顺序；倒序遍历时，第一个命中的 `byte[]` 就是最下游的那个。节点内部的端口仍按声明顺序遍历，所以 FindContours 仍然优先取 `Image`。
2. **B 兜底的定义**：触发条件保持原样（`img is null && cloud is null`）。兜底阶段只考虑 `ExecutionState == Completed` 的节点，并按拓扑倒序取第一个 `byte[]`，也就是“最后一个成功产出图像的节点”。理由：报错的节点可能只写了部分输出，不应该被当作结果显示。兜底阶段取到图像时，调用 `log("warning", $"末端节点无图像输出，2D 视图显示的是「{node.DisplayName}」的结果")`。点云兜底不记 warning，因为需求只针对 2D 视图。
3. **C 的修法**：在 try 之前声明 `byte[]? input = null;`，把 `input = context.GetInput<byte[]>("Image");` 放到 try 的第一行。现有的 `catch (Exception ex) when (ex is not OperationCanceledException)` 会记录 `LogError($"{nodeName}失败: {ex.Message}")`，然后调用 `fallback(input)`，此时 input 为 null。理由：一处 catch 同时覆盖“缺输入、类型不对、解码失败、处理失败”这几种情况，和类注释的描述一致，而且会记日志。
4. **D 的状态存放**：在 `NodeViewModel` 上新增 `ExecutionState` 属性，带变更通知。`NodeEditorViewModel.ExecuteAsync` 新增一个私有辅助方法 `SetExecutionState(NodeModel, NodeExecutionState)`，同时写 `NodeModel.ExecutionState` 和对应 VM 的属性。VM 通过 `Nodes` 建一个按 `Model.Id` 索引的字典查找。理由：`NodeModel` 在 Core 层，是纯 POCO，不应该为 UI 去实现 INPC。两边同时写，可以保证 Core 侧的状态语义不变。
5. **D 的视觉效果**：用 DataTrigger 把 `ExecutionState` 映射成边框颜色：Running 用 `#FFC107`（黄），Completed 用 `#4CAF50`（绿），Error 用 `#F44336`（红）。这三种状态下 `BorderThickness` 都是 2；Idle 不设 Trigger，沿用隐式样式（`#3F3F46`，粗细 1）。Value 用 `{x:Static}` 引用枚举，避免字符串转换出问题。已知限制：节点的 `ExecuteAsync` 大多是同步完成的，UI 线程在节点执行完之前不会重绘，所以“运行中”的黄色多数情况下一闪即过或者看不到。成功和失败的颜色会保留到下次运行。本次不加 `Dispatcher.Yield`，因为那样会在 VM 里引入 Dispatcher 依赖，测试线程上也可能有问题。

---

# Implementation Plan

- [ ] 1. 问题 C：把 `Image2DNodeRunner` 读取输入的代码移进 try。
      在多输出重载 `Run(context, nodeName, process, fallback, cancellationToken)` 中，把第 57 行 `var input = context.GetInput<byte[]>("Image");` 改成在 try 之前写 `byte[]? input = null;`，在 try 的第一行写 `input = context.GetInput<byte[]>("Image");`。其余逻辑不动：`Decode` 返回 null 时记错并 fallback；catch 里的 `when (ex is not OperationCanceledException)` 记 `LogError` 并调用 `fallback(input)`。同步修改类 XML 注释第一句为“输入缺失/为空/无法解码或处理失败时记录错误并执行回退输出（缺失时以 null 回退）……”。单输出重载委托给多输出重载，不需要改。
      Files: `src/Sz3D.Plugins.Algorithms/Image2D/Image2DNodeRunner.cs`
      Verify: `dotnet build d:\kiro\Sz3D\src\Sz3D.Plugins.Algorithms --artifacts-path d:\kiro\Sz3D\.agents\tasks\image2d-bcd-fix\artifacts`，0 个错误。

- [ ] 2. 为 C 添加回归测试（依赖第 1 项）。
      新建 `tests/Sz3D.Plugins.Algorithms.Tests/Image2D/Image2DNodeRunnerTests.cs`，命名空间 `Sz3D.Plugins.Algorithms.Tests.Image2D`，`public sealed class Image2DNodeRunnerTests`。在类里写一个私有嵌套类 `MissingInputContext : INodeExecutionContext`，模拟 UiContext：`GetInput<T>` 一律抛 `InvalidOperationException("输入端口 'Image' 没有数据。")`；`SetOutput` 记到 `Outputs` 字典；`LogError` 记到 `Errors`；`Progress`、`LiveFrameSink`、`LivePointCloudSink` 的实现方式照抄 `ImageProcessingNodesTests.FakeContext`。用例：
        - `MissingInput_SingleOutputNode_LogsErrorAndFallsBackToNull`：`await new MedianBlurNode().ExecuteAsync(ctx, CancellationToken.None)` 不抛异常；`Assert.Single(ctx.Errors)`，且错误内容包含“中值滤波”；`Assert.True(ctx.Outputs.ContainsKey("Image"))`，`Assert.Null(ctx.Outputs["Image"])`。
        - `MissingInput_MultiOutputNode_LogsErrorAndFallsBackToNull`：用 `FindContoursNode`，不抛异常；有 1 条错误；`Image`、`Contours` 为 null；`Count` 为 0（与现有的 `FindContours_InvalidInput_LogsErrorAndPassesThrough` 期望一致，fallback 的语义先在源码里确认一下）。
        - `MissingInput_CancelledToken_StillThrows`：传入已取消的 token，`Assert.ThrowsAnyAsync<OperationCanceledException>`，保证取消仍然向上抛。
      Files: `tests/Sz3D.Plugins.Algorithms.Tests/Image2D/Image2DNodeRunnerTests.cs`（新建）
      Verify: `dotnet test d:\kiro\Sz3D\tests\Sz3D.Plugins.Algorithms.Tests --artifacts-path d:\kiro\Sz3D\.agents\tasks\image2d-bcd-fix\artifacts`，新增的 3 个用例和现有的 `ImageProcessingNodesTests` 全部通过。（另外确认：把第 1 项的改动临时还原后，前两个用例会失败。这一步可选，只用来说明测试有效，做完必须恢复。）

- [ ] 3. 问题 B：`ExtractOutputs` 改为按拓扑倒序取图，兜底时记 warning。
      在 `NodeEditorViewModel.ExecuteAsync` 里先写 `var order = _graph.TopologicalOrder();`，`foreach` 改为遍历 `order`，结尾改成 `ExtractOutputs(store, order, log)`。修改 `ExtractOutputs` 的签名为 `private void ExtractOutputs(Dictionary<PortId, object?> store, IReadOnlyList<NodeModel> order, Action<string, string> log)`：
        - `TryCollect(bool leafOnly)` 改为遍历 `order.Reverse()`（用 `Enumerable.Reverse` 或倒序 for 循环），不再遍历 `_graph.Nodes`。`leafOnly == false` 时额外跳过 `node.ExecutionState != NodeExecutionState.Completed` 的节点。
        - `TryCollect` 在 `img` 第一次被赋值时，把对应节点记到局部变量 `NodeModel? imageSource`。
        - 叶子阶段调用不变；进入兜底分支（`img is null && cloud is null` → `TryCollect(leafOnly: false)`）后，如果 `img is not null && imageSource is not null`，调用 `log("warning", $"末端节点无图像输出，2D 视图显示的是「{imageSource.DisplayName}」的结果")`。
        - 更新方法上方的注释，说明“按拓扑倒序：叶子阶段取最下游，兜底阶段取最后一个成功节点并告警”。
      不实现“跟随选中节点显示”。
      Files: `src/Sz3D.Presentation.WPF/ViewModels/NodeEditorViewModel.cs`
      Verify: `dotnet build d:\kiro\Sz3D\src\Sz3D.Presentation.WPF --artifacts-path d:\kiro\Sz3D\.agents\tasks\image2d-bcd-fix\artifacts`，0 个错误。

- [ ] 4. 为 B 添加回归测试（依赖第 3 项）。
      新建 `tests/Sz3D.Presentation.WPF.Tests/ViewModels/NodeEditorViewModelOutputTests.cs`，命名空间 `Sz3D.Presentation.WPF.Tests.ViewModels`，`public sealed class NodeEditorViewModelOutputTests`。测试辅助（都写成私有嵌套类型）：
        - `static byte[] MakePng(int width)`：`BitmapSource.Create(width, 1, 96, 96, PixelFormats.Gray8, null, new byte[width], width)`，再用 `PngBitmapEncoder` 写进 `MemoryStream` 返回。用 `ImageOutput.PixelWidth` 判断 2D 视图显示的是哪个节点。
        - `SourceNode(int width, int previewWidth)`：没有输入；输出 `Image`（byte[]）和 `Preview`（byte[]）；执行时分别写入 `MakePng(width)` 和 `MakePng(previewWidth)`。
        - `PassNode(int width)`：输入 `Image`；输出 `Image`；先 `GetInput<byte[]>("Image")`，再写入 `MakePng(width)`。
        - `ThrowingNode`：输入 `Image`；输出 `Image`；执行时直接 `throw new InvalidOperationException("boom")`。
        - `static OperatorDescriptor Op(string name, Func<NodeBase> factory) => new($"Test:{name}", "Test", name, "", false, factory)`。端口用 `new PortDescriptor("Image", typeof(byte[]), PortDirection.Input/Output)` 声明，写法与 `GrayscaleNode` 相同。
        - 日志收集：`var logs = new List<(string Level, string Message)>(); await editor.ExecuteAsync((l, m) => logs.Add((l, m)));`
      用例：
        - `LeafOutputs_PicksTopologicallyMostDownstreamImage`：先 `AddOperator` 源节点 A（`SourceNode(1, 9)`，`Preview` 不连线，是叶子），再加 B（`PassNode(3)`），然后 `Connect(A, "Image", B, "Image")`。断言 `editor.ImageOutput!.PixelWidth == 3`（旧逻辑按插入顺序会取到 A.Preview，宽度为 9），且 `logs` 里没有 warning。
        - `NoLeafImage_FallsBackToLastCompletedNodeAndWarns`：再写一个只有 `Image` 一个输出的源节点 `SingleSourceNode(int width)`，确保 A 不产生叶子 byte[]。按顺序加 A（`SingleSourceNode(1)`）、B（`PassNode(2)`，DisplayName 记为“中间节点”）、C（`ThrowingNode`），连线 A.Image→B.Image→C.Image。唯一的叶子端口 C.Image 没有数据（C 抛了异常），进入兜底。断言：`ImageOutput!.PixelWidth == 2`，即 B 的结果（旧逻辑按插入顺序兜底会取到 A，宽度为 1）；`logs` 里恰好有 1 条 level 为 `"warning"` 的记录，内容同时包含“末端节点无图像输出”和“中间节点”；还有 1 条 `"error"` 记录包含“执行失败”。
        - （可选）`NoLeafImage_SkipsFailedNodesInFallback`：在 B 和 C 之间插入一个“先 `SetOutput("Image", MakePng(5))` 再 throw”的节点 D（A→B→D→C）。断言结果仍是宽度 2，说明兜底只看 `Completed` 的节点。
      Files: `tests/Sz3D.Presentation.WPF.Tests/ViewModels/NodeEditorViewModelOutputTests.cs`（新建）
      Verify: `dotnet test d:\kiro\Sz3D\tests\Sz3D.Presentation.WPF.Tests --artifacts-path d:\kiro\Sz3D\.agents\tasks\image2d-bcd-fix\artifacts`，2 个新用例和现有的 Services 测试全部通过。如果 BitmapSource/BitmapImage 在 xUnit 线程上报 STA 相关错误（现有的 `LiveCaptureServiceTests` 已经在同样的线程上解码图像，预计不会出现），就把用例体放到一个专门的 STA 线程里执行，不要改产品代码。

- [ ] 5. 问题 D（VM 部分）：在 `NodeViewModel` 上暴露执行状态，执行开始时重置。
      - 在 `NodeViewModel`（`NodeEditorViewModel.cs` 第 37–58 行）新增字段 `private NodeExecutionState _executionState = NodeExecutionState.Idle;`，以及属性 `public NodeExecutionState ExecutionState { get => _executionState; set => Set(ref _executionState, value); }`，写上 XML 注释“当前执行状态，驱动画布节点边框颜色”。`Set` 内部会通过 `[CallerMemberName]` 调用 `OnPropertyChanged`。
      - 在 `NodeEditorViewModel` 新增私有方法 `SetExecutionState(NodeModel node, NodeViewModel? vm, NodeExecutionState state)`，同时写 `node.ExecutionState` 和 `vm.ExecutionState`（vm 不为 null 时）。
      - 在 `ExecuteAsync` 开头（`TopologicalOrder()` 之后、主循环之前）建字典 `var vmById = Nodes.ToDictionary(n => n.Model.Id);`，先把**所有**节点重置为 `Idle`。主循环里原来对 `node.ExecutionState` 的三处赋值（Running / Completed / Error，第 579、589、593 行）都改为调用 `SetExecutionState(node, vmById.GetValueOrDefault(node.Id), …)`。
      - 不引用 `System.Windows.Controls`。`NodeExecutionState` 来自已经 using 的 `Sz3D.Core.Infrastructure.Graph`。
      - 可选：在第 4 项的测试文件里加一个用例 `ExecuteAsync_SetsNodeViewModelExecutionState`，断言 B 为 `Completed`、C 为 `Error`。再跑一次，断言每次运行开始时都会重置：比如断开 C 后重跑，C 的状态会被设为 Idle 或重新得到结果。这个用例成本很低，建议加上。
      Files: `src/Sz3D.Presentation.WPF/ViewModels/NodeEditorViewModel.cs`；可选 `tests/Sz3D.Presentation.WPF.Tests/ViewModels/NodeEditorViewModelOutputTests.cs`
      Verify: `dotnet test d:\kiro\Sz3D\tests\Sz3D.Presentation.WPF.Tests --artifacts-path d:\kiro\Sz3D\.agents\tasks\image2d-bcd-fix\artifacts`，全部通过。

- [ ] 6. 问题 D（XAML 部分）：节点边框颜色绑定执行状态（依赖第 5 项）。
      - 在 `MainWindow.xaml` 根元素加命名空间 `xmlns:graph="clr-namespace:Sz3D.Core.Infrastructure.Graph;assembly=Sz3D.Core.Infrastructure"`。
      - 在第 397–408 行节点 DataTemplate 的 `<nodify:Node …>` 内（`Node.ContextMenu` 之前）加：
        ```xml
        <nodify:Node.Style>
            <Style TargetType="{x:Type nodify:Node}" BasedOn="{StaticResource {x:Type nodify:Node}}">
                <Style.Triggers>
                    <DataTrigger Binding="{Binding ExecutionState}" Value="{x:Static graph:NodeExecutionState.Running}">
                        <Setter Property="BorderBrush" Value="#FFC107"/>
                        <Setter Property="BorderThickness" Value="2"/>
                    </DataTrigger>
                    <!-- Completed → #4CAF50，Error → #F44336，同上 -->
                </Style.Triggers>
            </Style>
        </nodify:Node.Style>
        ```
        `BasedOn` 继承第 54–61 行的隐式样式，Idle 状态外观不变。在上面写一行注释，说明颜色含义（黄=运行中、绿=成功、红=失败）。
      - 不修改 `MainWindow.xaml.cs`。
      Files: `src/Sz3D.Presentation.WPF/MainWindow.xaml`
      Verify: `dotnet build d:\kiro\Sz3D\Sz3D.sln --artifacts-path d:\kiro\Sz3D\.agents\tasks\image2d-bcd-fix\artifacts`，0 个错误（XAML 编译会检查 `x:Static` 和命名空间是否能解析）。程序正在运行、bin 被锁，所以没法做界面上的目视验证，在汇报里如实说明。

- [ ] 7. 全量验证与收尾。
      - `dotnet build d:\kiro\Sz3D\Sz3D.sln --artifacts-path d:\kiro\Sz3D\.agents\tasks\image2d-bcd-fix\artifacts`：0 个错误，与改动前相比没有新增 warning。
      - `dotnet test d:\kiro\Sz3D\Sz3D.sln --artifacts-path d:\kiro\Sz3D\.agents\tasks\image2d-bcd-fix\artifacts`：全部测试通过（至少要跑 `Sz3D.Plugins.Algorithms.Tests` 和 `Sz3D.Presentation.WPF.Tests`）。
      - `git -C d:\kiro\Sz3D status --short`：确认原有的 OpenCV 改动（`ImageProcessingNodes.cs`、`Sz3D.Plugins.Algorithms.csproj`、`AlgorithmPlugin.cs`、`CvImageCodec.cs`）仍然在，内容没被改。`Image2DNodeRunner.cs` 只多出第 1 项的 diff。没有新的 commit 或 stash（`git stash list` 为空，`git log -1` 仍是 `4ba4f09`）。
      - 可选：在 `docs/算子调用流程.md` §5.1 表格的“执行状态高亮”一行更新为“已绑定节点边框颜色（黄/绿/红）”。
      - 汇报时说明：GrayscaleNode 和 AffineTransformNode（Scale≤0 分支）仍在 runner 外读取输入，不在本次范围内；“运行中”的黄色在同步节点上可能看不到；用户需要关闭正在运行的 RVS 并重新编译（`dotnet build Sz3D.sln`，不带 artifacts-path），才能在界面上看到 B、D 的效果。
      Files: 无新增（可选 `docs/算子调用流程.md`）
      Verify: 以上命令的结果。
