# 2D 图像处理流程验证报告（image2d-flow-verify）

## 结论摘要

1. **当前源码里的算子是好的。** 用用户的图片 `C:\Users\aisha\OneDrive\图片\工业金属质感静物构图.png`（1536×1024，3 通道）把 7 个节点串起来跑了一遍，每一步都确实改了像素：二值化后只剩 2 个像素值，轮廓检测找到 73 个轮廓（中值核=3）或 64 个（中值核=5），输出图上画了绿色轮廓线。
2. **用户正在运行的程序是旧版本，旧版里的算子只是把输入原样传下去（直通占位）。**
   - 正在运行的进程：`Sz3D.Presentation.WPF`，启动于 2026-10-31 06:06:40，路径是 `src\Sz3D.Presentation.WPF\bin\Debug\net10.0-windows\Sz3D.Presentation.WPF.exe`。
   - 这个目录下的 `Sz3D.Plugins.Algorithms.dll` 编译于 06:04:08，而 `ImageProcessingNodes.cs` 最后修改于 06:39:30，DLL 比源码旧。
   - 检查 DLL 的元数据字符串：找不到 `OpenCvSharp`、`Image2DNodeRunner`、`Otsu`、`Invert`，只有 `MedianBlur` 这样的类名。Release 版本的 DLL 也是一样。
   - 结论：运行中的程序用的是 HEAD 提交（`4ba4f09`）里的版本。那个版本中，中值滤波、二值化、腐蚀、膨胀、轮廓检测全部是 `ctx.SetOutput("Image", ctx.GetInput<byte[]>("Image"))`，带 `// TODO` 注释。真正接入 OpenCV 的实现还在工作区里，**没有提交，也没有重新编译**。
3. **为什么看起来是"原图"：** 旧版里只有灰度转换（用 WPF 的 `FormatConvertedBitmap`）真正生效。这张图本身几乎就是灰色的（BGR 三通道均值 43.5/43.8/44.4），转灰度后和原图逐像素最多只差 3 个灰度级。后面 5 个节点全部直通，所以 2D 视图显示的灰度图和原图几乎一样。
4. **2D 视图显示哪个节点：** 显示的是"没有连到下游的输出端口"（叶子端口）里，按节点加入画布的顺序找到的第一个 `byte[]`。跟选中哪个节点无关，也不一定是最后执行的节点。在用户这条流程里，叶子端口只有轮廓检测的 Image、Contours、Count，所以 2D 视图应该显示**轮廓检测.Image**，也就是"黑白二值图加绿色轮廓线"。
5. **修复方法：** 关掉正在运行的 RVS，重新编译（`dotnet build Sz3D.sln`），再启动 `bin\Debug\...\Sz3D.Presentation.WPF.exe`。另外还发现 3 个不影响本次结论、但会误导排查的问题，见第 5 节。

## 1. 逐节点像素验证（问题 1）

验证方法：在 `tests/Sz3D.Plugins.Algorithms.Tests/Image2D/` 下临时加了一个 xUnit 测试 `TempFlowVerifyTests.cs`。它用 `LoadImageNode` 读入用户的图片，再按顺序调用 `GrayscaleNode → MedianBlurNode → ThresholdNode(128) → ErodeNode(3) → DilateNode(3) → FindContoursNode(MinArea=100)`，用的是**当前工作区源码**。命令：`dotnet test tests\Sz3D.Plugins.Algorithms.Tests --filter "FullyQualifiedName~TempFlowVerifyTests"`，结果 2/2 通过（中值核分别取 3 和 5）。用完后已删除这个测试文件；测试项目的 `bin/` 里还留着那次编译的产物，下次编译会覆盖。

表头说明："变化像素"和"最大差值"都是和上一步的输出比较。通道数不同时，先把上一步的图转成同样的通道数再比较。

### 中值核 = 3

| 步骤 | 节点 | 尺寸 | 通道 | 唯一像素值数 | 均值 | 变化像素 | 变化比例 | 最大差值 | 日志 |
|---|---|---|---|---|---|---|---|---|---|
| 0 | 加载图片 | 1536×1024 | 3 | 123430（颜色数） | 43.5/43.8/44.4 | – | – | – | 已加载 2666899 字节 |
| 1 | 灰度转换 | 1536×1024 | **1** | 256 | 43.9 | 233193 | 14.83% | 3 | – |
| 2 | 中值滤波 | 1536×1024 | 1 | 256 | 43.1 | 908780 | 57.78% | 162 | – |
| 3 | 二值化 | 1536×1024 | 1 | **2** | 24.5 | 1541779 | 98.02% | 128 | – |
| 4 | 形态学腐蚀 | 1536×1024 | 1 | 2 | 12.9 | 71913 | 4.57% | 255 | – |
| 5 | 形态学膨胀 | 1536×1024 | 1 | 2 | 21.0 | 50188 | 3.19% | 255 | – |
| 6 | 轮廓检测.Image | 1536×1024 | **3** | 3 | 14.4/24.8/14.4 | 64514 | 4.10% | 255 | 找到 **73** 个轮廓 |
| 6' | 轮廓检测.Contours（掩膜） | 1536×1024 | 1 | 2 | 21.0 | 32610 | 2.07% | 255 | – |

轮廓检测的 Count 端口输出 `Int32` 类型的 73。Image 输出里有 64514 个纯绿色像素（BGR 0,255,0），就是画上去的轮廓线。

### 中值核 = 5

| 步骤 | 节点 | 通道 | 唯一像素值数 | 均值 | 变化像素 | 变化比例 | 最大差值 | 日志 |
|---|---|---|---|---|---|---|---|---|
| 1 | 灰度转换 | 1 | 256 | 43.9 | 233193 | 14.83% | 3 | – |
| 2 | 中值滤波 | 1 | 250 | 42.5 | 1005924 | 63.95% | 211 | – |
| 3 | 二值化 | 1 | 2 | 23.6 | 1541779 | 98.02% | 128 | – |
| 4 | 形态学腐蚀 | 1 | 2 | 16.5 | 44193 | 2.81% | 255 | – |
| 5 | 形态学膨胀 | 1 | 2 | 22.5 | 37260 | 2.37% | 255 | – |
| 6 | 轮廓检测.Image | 3 | 3 | 16.4/26.0/16.4 | 59087 | 3.76% | 255 | 找到 **64** 个轮廓 |

两轮运行都没有任何 `LogError`，也没有走到"回退为原图"的分支。

中间结果图片都在 `d:\kiro\Sz3D\.agents\tasks\image2d-flow-verify\steps\`：
- 中值核=3：`k3_0_load.png`、`k3_1_gray.png`、`k3_2_median.png`、`k3_3_threshold.png`、`k3_4_erode.png`、`k3_5_dilate.png`、`k3_6_contours.png`、`k3_6_contours_mask.png`
- 中值核=5：同样的一组文件，前缀是 `k5_`
- 统计表：`stats_k3.md`、`stats_k5.md`；测试运行日志：`..\testrun.log`

我看了 `k3_6_contours.png`：黑底上，零件、硬币和螺丝都是白色前景，外轮廓用绿线画出。硬币上的字和零件上的纹理带来不少碎轮廓。

关于每个节点的观察：
- **灰度转换**：通道数从 3 变为 1，说明转换确实发生了。但这张图本身接近中性灰，所以肉眼看不出和原图的区别。
- **中值滤波**：金属表面的颗粒纹理被平滑掉，所以有约 58% 到 64% 的像素发生了变化。
- **二值化**：结果严格只有 {0, 255} 两个值。阈值 128 对这张图偏高（原图均值只有约 44），只保留了高光区域，所以前景是零碎的斑块。
- **腐蚀/膨胀**：两步都只在边缘处改动了 2% 到 5% 的像素，符合预期。腐蚀后均值从 24.5 降到 12.9，膨胀后回升到 21.0。

## 2. 2D 视图显示的是谁（问题 2）

- 2D 视图的绑定：`src/Sz3D.Presentation.WPF/MainWindow.xaml:356`，`<Image Source="{Binding Editor.ImageOutput}">`。
- 只有以下三处会给 `ImageOutput` 赋值：`NodeEditorViewModel.ExtractOutputs`（第 601 行起，每次运行结束时调用）、`PushLiveFrame`（实时相机帧）、清空画布时置为 `null`。
- `ExtractOutputs` 的取图规则（第 601 到 648 行）：
  1. 先只看"叶子"输出端口，也就是没有任何连线从它出发的输出端口。
  2. 按 `_graph.Nodes` 的顺序遍历（第 614 行）。这是节点加入画布的顺序，**不是拓扑顺序**。取到第一个 `byte[]` 就停。
  3. 如果所有叶子端口都没有数据，就退回到所有端口再找一遍（第 641 行 `TryCollect(leafOnly: false)`）。这时取到的往往是最先加入画布的"加载图片"节点的输出，也就是**原图**。
- 结论：显示什么和选中哪个节点无关。用户这条流程的叶子端口是轮廓检测的 Image、Contours、Count。Image 在节点里先声明，所以会显示**轮廓检测.Image（二值图加绿色轮廓线）**，也就是上面 `k3_6_contours.png` 的样子。

## 3. 怎么触发执行、失败时有没有提示（问题 3）

- 触发方式：只能手动。工具栏或菜单的"运行"和"单次运行"都绑定到 `MainViewModel.RunGraphAsync`（`MainViewModel.cs:118`、`:120`、`:236`），两者都会调用 `Editor.ExecuteAsync`，跑完整张图。改参数或改连线**不会自动重新运行**。
- 执行过程：在 UI 线程上按 Kahn 拓扑排序逐个执行节点，传入 `CancellationToken.None`（`NodeEditorViewModel.cs:572` 起）。
- 失败时的提示：
  - 节点抛出异常时，`ExecuteAsync` 会捕获，记一条 `"{节点名} 执行失败: …"`，然后继续执行后面的节点。
  - `Image2DNodeRunner` 内部出错时记 `LogError`，并把输入原样输出。
  - 这些日志**只显示在界面的"日志"面板**（`MainViewModel.Logs`），不写文件。
  - 节点状态 `NodeModel.ExecutionState` 会被赋值，但没有绑定到界面，画布上看不到哪个节点出错。
- 日志文件：`logs/` 目录（`bin\Debug\net10.0-windows\logs\`）下没有任何 crash 日志。按设计，节点执行失败本来也不会写 crash 日志，所以这一点不能说明有没有失败。
- 在旧版 DLL 下，直通的节点不会报任何错，日志面板只会显示"已加载图片 …"。这就是用户觉得"代码没起作用"却看不到任何报错的原因。

## 4. 轮廓检测的输出（问题 4）

`FindContoursNode` 在当前源码中（`ImageProcessingNodes.cs`，`FindContoursNode.ExecuteAsync`）的处理过程是：转灰度 → Otsu 二值化（`Invert` 参数控制正向或反向）→ 查找外轮廓 → 按 `MinArea` 过滤。它有三个输出端口：

| 端口 | 声明类型 | 实际内容 |
|---|---|---|
| `Image` | `byte[]`（PNG 编码） | 3 通道 BGR 图，用 `DrawContours` 画了 2 像素宽的绿色轮廓（实测有 64514 个绿色像素） |
| `Contours` | `byte[]`（PNG 编码） | 单通道填充掩膜：轮廓内部为 255，其余为 0。**不是**点集或几何数据 |
| `Count` | `int` | 轮廓数量（实测 73 / 64） |

旧版（HEAD）中，`Image` 和 `Contours` 都直接输出输入图像，没有画任何轮廓。

## 5. 根因与修复建议（问题 5，未修改任何源码）

### 根因 A（主因）：运行的是没有 OpenCV 实现的旧二进制

- 证据：见摘要第 2 点。可以对比 `git -C d:\kiro\Sz3D show HEAD:src/Sz3D.Plugins.Algorithms/Image2D/ImageProcessingNodes.cs`：第 83/84、113/114、158/159、174/175、209–212 行都是 TODO 加直通。而 `git status` 显示，`ImageProcessingNodes.cs`、`Sz3D.Plugins.Algorithms.csproj`（新加了 OpenCvSharp4 4.10.0.20241108 依赖）、`CvImageCodec.cs`、`Image2DNodeRunner.cs` 都还没提交。
- 修复步骤：
  1. 关闭正在运行的 `Sz3D.Presentation.WPF.exe`。否则 Debug 输出目录里的 DLL 被占用，编译时无法覆盖。
  2. 运行 `dotnet build Sz3D.sln`。
  3. 确认 `bin\Debug\net10.0-windows\Sz3D.Plugins.Algorithms.dll` 的修改时间晚于源码。
  4. 重新启动，点击"运行"。
  5. 确认工作区的改动没问题后提交，避免别人拿到 HEAD 再编译时又回到直通版本。

### 问题 B：任何一步断开都会悄悄退回显示原图（容易让人误判）

- 位置：`src/Sz3D.Presentation.WPF/ViewModels/NodeEditorViewModel.cs:641`（`TryCollect(leafOnly: false)`）配合第 614 行（按 `_graph.Nodes` 插入顺序遍历）。
- 现象：如果中间某个节点抛出异常，后面的节点都会因为拿不到输入而失败，叶子端口里没有数据。这时会兜底显示最先加入画布的节点的输出，往往就是原图，界面上没有任何明显提示。
- 建议：
  - 兜底时改为按 `_graph.TopologicalOrder()` 倒序，取最后一个成功产出的 `byte[]`；
  - 或者在兜底时 `log("warning", "末端节点无输出，显示的是 X 节点的结果")`；
  - 长期方案：让 2D 视图跟随选中的节点，显示该节点的输出（需要把 `store` 保留下来，供选中节点时读取）。

### 问题 C：`Image2DNodeRunner` 在 try 块外面读取输入

- 位置：`src/Sz3D.Plugins.Algorithms/Image2D/Image2DNodeRunner.cs:57`，`var input = context.GetInput<byte[]>("Image");` 写在 `try` 之前。
- 现象：上游没有数据时，`UiContext.GetInput` 会抛出 `InvalidOperationException`（`NodeEditorViewModel.cs:664`），这个异常不会走注释里说的"空输入 → 记错并回退"逻辑，而是直接冒泡到引擎层。好在引擎会把它记成 `"执行失败"`，功能上不至于崩溃，但和代码注释描述的行为不一致。
- 建议：把这一行移到 `try` 里面（或者改成先判断再读取的写法），让 `fallback(null)` 生效。

### 问题 D：节点执行状态在界面上看不到

- 位置：`NodeModel.ExecutionState` 没有实现属性变更通知，XAML 也没有绑定它（`docs/算子调用流程.md` §5.1 已记录这一点）。
- 建议：在 `NodeViewModel` 上暴露执行状态并绑定到节点边框颜色，这样哪个节点失败一眼就能看到。

### 演示用的参数建议（非 bug）

这张图很暗（均值约 44），金属表面纹理也多。Threshold=128 只能把高光部分分割出来，前景很碎，轮廓数在 64 到 73 之间，大部分是硬币上的字和零件纹理。如果要给客户演示，建议这样调：
- 中值核设为 5 到 7；
- 二值化阈值降到 50 到 70 左右，让零件整体成为前景；
- 腐蚀和膨胀的核设为 5；
- MinArea 提高到 2000 到 5000。

这样最后应该只剩下零件、硬币、螺丝等少数几个大轮廓。这些参数我没有实际跑过，需要在界面里调一下确认。

## 已验证与未验证

- 已验证：当前源码中 6 个算子对这张真实图片的像素处理结果（xUnit 实际运行）；运行中进程的路径和启动时间；DLL 的编译时间和其中是否包含 OpenCvSharp 符号；HEAD 版本的源码内容；`ExtractOutputs`、`ExecuteAsync`、`RunGraphAsync` 的代码逻辑。
- 未验证：没有在 WPF 界面里重新编译并运行流程（当前步骤只读，不能重启应用）；不知道用户画布上实际的节点加入顺序和连线（没有找到 .sz3d 项目文件）；只能从截图描述推断 2D 视图显示的是灰度转换的直通结果。
