# 验证报告：B / C / D 修复

## 改动文件

### B：2D 视图结果来源 + 兜底时给 warning
- `src/Sz3D.Presentation.WPF/ViewModels/NodeEditorViewModel.cs`：`ExtractOutputs` 改为按拓扑倒序查找。兜底阶段只看 `Completed` 节点；兜底取到图像时在日志里写 warning：「末端节点无图像输出，2D 视图显示的是「{DisplayName}」的结果」。
- 新增测试 `tests/Sz3D.Presentation.WPF.Tests/ViewModels/NodeEditorViewModelOutputTests.cs`，覆盖三种情况：叶子阶段取最下游节点；兜底取最后一个 Completed 节点并写 warning；跳过写了部分输出后失败的节点。

### C：缺少输入时不抛异常
- `src/Sz3D.Plugins.Algorithms/Image2D/Image2DNodeRunner.cs`（未提交的 OpenCV 版本，在其上增量修改）：`GetInput` 移进 try。缺输入时 `LogError`，再以 null 回退。取消操作照常抛出。
- 新增测试 `tests/Sz3D.Plugins.Algorithms.Tests/Image2D/Image2DNodeRunnerTests.cs`，覆盖三种情况：MedianBlur 缺输入、FindContours 缺输入、取消操作。

### D：节点边框颜色显示执行状态
- `src/Sz3D.Presentation.WPF/ViewModels/NodeEditorViewModel.cs`：`NodeViewModel.ExecutionState` 带属性变更通知。每次运行开始时所有节点先复位为 Idle，再依次设为 Running、Completed 或 Error。
- `src/Sz3D.Presentation.WPF/MainWindow.xaml`：节点样式基于原样式（BasedOn），加了 DataTrigger。Running 为黄 #FFC107，Completed 为绿 #4CAF50，Error 为红 #F44336，这三种状态边框粗细为 2。
- 测试在 `NodeEditorViewModelOutputTests.cs` 中，检查 Completed/Error 状态，以及第二次运行时每个节点先复位为 Idle。

## 构建与测试

```powershell
dotnet build d:\kiro\Sz3D\Sz3D.sln --artifacts-path d:\kiro\Sz3D\.agents\tasks\image2d-bcd-fix\artifacts
dotnet test  d:\kiro\Sz3D\Sz3D.sln --artifacts-path d:\kiro\Sz3D\.agents\tasks\image2d-bcd-fix\artifacts
```

- 构建：0 错误，0 警告。这次是增量构建；完整重编译时会有 1 个既有警告 CS9113（`StepExecutionController.cs` 中的 `engine` 参数未使用），与本次改动无关。
- 测试：145 个中 144 个通过，1 个失败。
  - Sz3D.Core.Infrastructure.Tests：28/28
  - Sz3D.Plugins.Cameras.Tests：22/22
  - Sz3D.Presentation.WPF.Tests：23/23
  - Sz3D.Plugins.Algorithms.Tests：72/73
- 失败的测试是 `PlyPointCloudReaderIntegrationTests.ParsesRealAssetFile_WhenPresent`，原因是「Z 值域异常: [-0.778, 0.778]」。这是既有失败，与本次改动无关：它只在本地有未跟踪的 `assets/` PLY 文件时运行，断言 Z ∈ [-0.1, 0.1]，而这个资产文件不满足。PLY 读取代码和这个测试本次都没有改动。
- 本次改动没有引起新的失败，所以没有额外修改代码。
- 正在运行的 RVS 没有被关闭，被锁住的 `src\Sz3D.Presentation.WPF\bin` 也没有写入。

## Git 状态

没有 commit、stash 或 revert，HEAD 仍是 4ba4f09。OpenCV 相关的未提交改动都还在：
- 已修改：`ImageProcessingNodes.cs`、`Sz3D.Plugins.Algorithms.csproj`、`AlgorithmPlugin.cs`
- 未跟踪：`CvImageCodec.cs`、`Image2DNodeRunner.cs`

## 需要在 UI 里手动确认

先关掉正在运行的 RVS，再执行 `dotnet build Sz3D.sln` 并重新启动。不重启，应用加载的还是旧版本。

- D：运行流程时看节点边框颜色。成功的节点应为绿色，失败的节点应为红色。节点大多是同步执行，很快就跑完，所以「运行中」的黄色多半看不到，这是正常的。再次运行时，所有边框应先恢复默认样式，再重新着色。
- B：让末端节点没有图像输出，比如末端是失败节点，且其输出端口名不是 `Image`。这时日志面板应出现 warning，2D 视图应显示最下游成功节点的结果。
  - 限制：现有 `UiContext` 的输入键和输出键是同一套，都按「节点Id+端口名」存放。末端算子的输入、输出端口都叫 `Image` 时，即使它失败了，也会显示它收到的输入图像，不会出现 warning。这是本次范围外的既有问题。
