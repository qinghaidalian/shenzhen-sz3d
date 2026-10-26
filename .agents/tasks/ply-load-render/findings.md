# 诊断报告：静态 PLY 点云加载后 3D 视图不显示

## 摘要（结论先行）

**根因：`LoadNode.ExecuteAsync` 是个 TODO 桩，根本没有读取/解析 PLY 文件，也从不向输出端口写入任何 `PointCloud`。** 它只调用 `ctx.LogInfo($"Loaded: {FilePath}")` 后返回 `Task.CompletedTask`。因此执行整图后，`NodeEditorViewModel.ExtractOutputs` 在数据存储里扫不到任何 `PointCloud`，`CloudOutput` 保持 `null`，3D 视图的点几何体从未被填充 —— 画面当然空白。

这**不是** 3D 渲染链路的问题。实时相机链路（`Camera3DConnectNode → ILivePointCloudSink → LivePointCloudService → PointCloudGeometryBuilder → Viewport3DX/PointGeometryModel3D`）已完整实现且可渲染 500 万点。静态（一次性）点云有一条**独立且已经打通**的通道：节点经 `ctx.SetOutput<PointCloud>(...)` 输出 → `ExtractOutputs` 收集 → `CloudOutput` 属性 → `MainWindow.UpdateCloudGeometry` → 同一 `PointCloudGeometryBuilder` → `_cloudGeometry` → `CloudModel`。这条通道唯一缺的就是「源头」——`LoadNode` 没有产出 `PointCloud`。

此外还有一个会让用户**连文件路径都没法填**的次要缺陷：`LoadNode` 的 `[NodeParameter]` 解析到了错误的（同名）特性类型，导致 `FilePath` 不会出现在属性面板里（详见下文「次要缺陷」）。

**归一化与 LOD 都不是原因**：我们生成的 PLY 坐标范围经 `ComputeNormalization` 会被正确等比缩放居中，不会缩成一个点；代码库里根本没有实现任何 LOD/体素降采样路径，500 万点不会触发任何降采样分支。

---

## 证据（含文件/符号引用）

### 1. LoadNode 当前做了什么、缺了什么

`src/Sz3D.Core.Operators/Basic/LoadNode.cs`：

```csharp
public override Task ExecuteAsync(INodeExecutionContext ctx, CancellationToken ct)
{
    if (!File.Exists(FilePath)) { ctx.LogError(...); throw new FileNotFoundException(FilePath); }
    // TODO: 根据扩展名路由到图像/点云加载器
    ctx.LogInfo($"Loaded: {FilePath}");
    return Task.CompletedTask;
}
```

- 输出端口：`new("Data", typeof(object), PortDirection.Output)`。
- **缺失**：不按扩展名路由；不读取 PLY/PCD/BIN；从不 `ctx.SetOutput(...)`；从不接触 `LivePointCloudSink`。
- 文件存在时唯一的副作用就是写一条 info 日志。下游数据存储里该端口的值是 `null`。

### 2. 静态点云的渲染链路（已打通，只差源头）

`src/Sz3D.Presentation.WPF/ViewModels/NodeEditorViewModel.cs`：

- `ExecuteAsync(log)` 按拓扑序执行每个节点，节点通过 `UiContext.SetOutput<T>(portName, value)` 把输出写进 `Dictionary<PortId, object?> store`。
- 执行结束调用 `ExtractOutputs(store)`，它遍历所有节点的输出端口，对 `store` 里的值做类型分发：
  ```csharp
  case PointCloud c when cloud is null: cloud = c; found = true; break;
  ```
  优先取「叶子输出」（未连向下游的末端端口），否则回退到任意输出。
- 最终 `CloudOutput = cloud; OnPropertyChanged(nameof(HasCloudOutput));`
- `CloudOutput` 是 `PointCloud?` 属性（`HasCloudOutput => CloudOutput is not null`）。

`src/Sz3D.Presentation.WPF/MainWindow.xaml.cs`：

- 构造函数订阅：
  ```csharp
  if (e.PropertyName == nameof(NodeEditorViewModel.CloudOutput))
      UpdateCloudGeometry(_viewModel.Editor.CloudOutput);
  ```
- `UpdateCloudGeometry(PointCloud? cloud)` → `_cloudBuilder.Update(_cloudGeometry, CloudModel, cloud, useFixedScale: false)`（老链路单帧各自归一化）。
- `_cloudGeometry`（`PointGeometry3D`）在构造期挂到 `CloudModel.Geometry`；`CloudModel` 是 XAML 里的 `PointGeometryModel3D`，位于 `Viewport3DX`（`CloudViewport`）内。`DefaultEffectsManager` 构造期创建、仅 `Closing` Dispose。

**结论**：只要有节点把 `PointCloud` 经 `SetOutput` 放进末端输出端口，这条链路就会自动把它渲染到 3D 视图。实时流（`UpdateLiveCloud`）与静态老链路（`UpdateCloudGeometry`）写同一个 `_cloudGeometry`，互不依赖。

### 3. 实时相机链路（对照，用于确认静态通道走哪条路）

- 契约：`src/Sz3D.Core.Infrastructure/Contracts/ILivePointCloudSink.cs` —— `StartPointCloudStream(pointCount, animationAmplitude, randomSeed)`，面向**持续生成**的模拟/采集流，不接受文件路径、不接受现成的 `PointCloud`。
- `INodeExecutionContext.LivePointCloudSink`（`.../Contracts/INodeExecutionContext.cs`）为可空属性。
- 节点侧 `Camera3DConnectNode` 调 `context.LivePointCloudSink.StartPointCloudStream(...)` 后立即返回。
- UI 侧 `LivePointCloudService`（实现 `ILivePointCloudSink`）跑后台 `SimulatedPointCloudLoop`，每帧经 Dispatcher 封送回 `MainWindow.UpdateLiveCloud`。

**静态 PLY 不应走这条实时通道**：`ILivePointCloudSink` 的语义是「启动一路会自己不断生成帧的循环」，参数是点数/振幅/种子，没有「把这一帧现成点云显示出来」的入口。静态文件只需显示一次，正确路径是 `SetOutput<PointCloud>("Data", cloud)` 走第 2 节的老链路。

### 4. PointCloud 数据模型

`src/Sz3D.Core.Infrastructure/Models/DataModels.cs`：

```csharp
public sealed class PointCloud
{
    public float[] X, Y, Z { get; init; } = [];   // 必填
    public byte[]? R, G, B { get; init; }          // 可选颜色
    public float[]? NX, NY, NZ { get; init; }      // 可选法向量
    public int Count => X.Length;
}
```

SOA 布局；`LoadNode` 解析 PLY 后应构造这个对象（X/Y/Z 必填，RGB 来自 PLY 的 `uchar red/green/blue`）。

### 5. IVisualizer / VisualizerFactory：源码中不存在

全仓搜索 `IVisualizer`/`VisualizerFactory`/`IVisualizerFactory` 只命中 `.kiro/specs/.../design.md`、`tasks.md` 和 `coding-standards.md`（规划文档），**源码里没有任何实现**。因此不存在「另一套静态点云可视化工厂通道」。静态点云唯一的既有通道就是第 2 节的 `CloudOutput`/`ExtractOutputs`。

### 6. 归一化逻辑不会把点云缩没

`PointCloudGeometryBuilder.ComputeNormalization`（`src/Sz3D.Presentation.WPF/Services/PointCloudGeometryBuilder.cs`）：

- 对 X/Y/Z 各求 min/max，`span = max(spanX, spanY, spanZ)`；若 `span <= 1e-6` 则置 1。
- `scale = NormalizedSpan(0.9) / span`，然后 `p = (v - min) * scale + 0.05`，把点云等比缩放居中到 `[0.05, 0.95]` 立方体。

我们生成的 PLY 范围（X≈[-1.8,1.8]、Y≈[-1,1]、Z≈[-0.04,0.04]）：
- 最大跨度由 X 决定（约 3.6），`span≈3.6 > 1e-6`，不会触发「span 退化」保护，**不会缩成一个点**。
- 三轴共用同一 `scale`，等比缩放后 X 铺满约 `[0.05,0.95]`、Y 占中间约 0.45 宽、Z 变成约 0.01 的薄片 —— 这正是「浮雕文字板」的预期形状，落在视锥内，相机 `Position=0.5 0.5 2.2 / LookDirection=0 0 -1` 正对立方体中心。
- 生成脚本 `tools/Generate-TextPointCloud.ps1` 确认：X = `(fx*2-1)*aspect`、Y = `-(fy*2-1)`、Z = `(rand-0.5)*2*0.04`，与上述范围一致。

**归一化不是根因。**（唯一相关的小注意点：PLY 若被解析为「无逐点颜色」，builder 会单色回退为 `model.Color`，XAML 设的是 `Cyan`，仍可见；但我们的 PLY 带 RGB，应走逐点色。）

### 7. LOD / 体素降采样：代码中未实现，不触发

- 全仓搜索 `voxel/Voxel/降采样/LOD/Downsample/体素`：命中的全是文档（`design.md`/`requirements.md`/`tasks.md`/`tech-stack.md`）与一个**占位**节点 `DownsampleNode`（`src/Sz3D.Plugins.Algorithms/Image3D/PointCloud3DNodes.cs`，`// TODO` + 原样透传）。
- `PointCloudGeometryBuilder`、`LivePointCloudService`、`SimulatedPointCloudLoop` 里**没有任何** `Count > 5_000_000` 的降采样分支；实时链路按设计明确「全量 500~600 万点，不降采样」（见 `.agents/tasks/camera3d-connect/design.md`）。
- 因此 500 万点**不会**走任何降采样路径，LOD **不是**显示不出来的原因。

### 8. 次要缺陷：FilePath 参数在属性面板中不可见（NodeParameter 同名歧义）

- `LoadNode.cs` 在文件末尾**自己又定义了一个** `public sealed class NodeParameterAttribute`，命名空间为 `Sz3D.Core.Operators`（文件 namespace 是 `Sz3D.Core.Operators.Basic`）。
- 另一个同名特性在 `Sz3D.Core.Infrastructure.Contracts.NodeParameterAttribute`（`INodePlugin.cs`）。
- `LoadNode` 虽 `using Sz3D.Core.Infrastructure.Contracts;`，但 C# 名称解析优先选**外层命名空间**（`Sz3D.Core.Operators`）中的类型而非 `using` 引入的类型，所以 `FilePath` 上的 `[NodeParameter]` 绑定的是 **Operators 版**。
- 而属性面板反射入口 `NodeEditorViewModel.AddNodeInternal` 用的是 `using Sz3D.Core.Infrastructure.Contracts;`，`GetCustomAttribute<NodeParameterAttribute>()` 查的是 **Contracts 版**。
- 结果：`FilePath` 不会被识别为可编辑参数，**不出现在属性面板**，用户无法在 UI 里设置要加载的文件路径（只能靠 .rvsp 里预置，而参数序列化同样走该反射，一样读不到）。

节点本身能在算子列表出现：`NodeLibrary.ScanPlugins` 扫 `AppDomain.CurrentDomain.GetAssemblies()` 里所有带 `[NodeType]`（Contracts 版，无歧义）的 `NodeBase` 子类，`Sz3D.Core.Operators` 是 WPF 工程的 `ProjectReference`，已加载，故 `LoadNode` 以 TypeId `Sz3D.Core.Operators:LoadNode` 可见、可拖拽。问题只在参数面板。

---

## 结论与建议（只读调查，未改任何代码）

### 根因清单（按影响排序）

1. **主因**：`LoadNode.ExecuteAsync` 从不解析 PLY、从不 `SetOutput<PointCloud>`，导致 `CloudOutput` 恒为 `null`，3D 视图无数据。
2. **次因（阻断用户设路径）**：`LoadNode` 内重复定义的 `NodeParameterAttribute` 造成同名歧义，`FilePath` 不被属性面板反射识别。

### 推荐的最小实现方案

**改动文件 1：`src/Sz3D.Core.Operators/Basic/LoadNode.cs`（主修复）**

- **删除**文件末尾自定义的 `NodeParameterAttribute` 类（消除歧义，让 `[FilePath]` 绑定到 `Sz3D.Core.Infrastructure.Contracts.NodeParameterAttribute`，使参数在属性面板可编辑）。
- 在 `ExecuteAsync` 中实现按扩展名路由：
  - `.ply` → 解析 PLY（本次场景的关键）。
  - `.pcd` / `.bin` 可先抛「暂不支持」或留 TODO，但 `.ply` 必须实现。
  - 图像扩展名（.png/.jpg/.bmp/.tiff）→ 走 `byte[]` 输出（对齐 `ExtractOutputs` 的 `byte[] → ImageHelper.BytesToBitmap` 分支），可暂留 TODO 不影响点云场景。
- PLY 解析要点（匹配生成脚本的格式）：
  - 读 ASCII 头直到 `end_header`：解析 `format`（本例 `binary_little_endian 1.0`）、`element vertex N`、各 `property`（`float x/y/z` + `uchar red/green/blue`）。
  - 按 property 声明顺序与类型逐顶点读二进制负载（小端）：每点 3×float(12B) + 3×uchar(3B) = 15B，N=5,000,000 → 75,000,000B 负载 + 头 = 约 75,000,261B，与用户文件一致。
  - 填充 SOA：`float[] X,Y,Z` 必填；`byte[] R,G,B`（PLY 含 RGB 时填充，走逐点色）。
  - 建议解析器实现为独立可单测的纯函数/类（如 `PlyPointCloudReader`，放 `Sz3D.Core.Operators` 内），`LoadNode` 调用它。
  - 健壮性：不支持的 `format`（如 ascii / big_endian）或缺 x/y/z property 时 `ctx.LogError` 并抛异常（现有 `ExecuteAsync` 已有 `FileNotFoundException` 的抛错先例；上层 `NodeEditorViewModel.ExecuteAsync` 对节点异常有 try/catch 记 error，不会崩溃整图）。
- 解析后：`ctx.SetOutput("Data", cloud)`，其中 `cloud` 为构造好的 `PointCloud`。
  - 注意输出端口类型当前是 `typeof(object)`；`ExtractOutputs` 按**运行时值类型**（`case PointCloud c`）分发，不看端口声明类型，故即使端口声明为 `object` 也能被识别。可选改进：把输出端口类型改为 `typeof(PointCloud)` 以便连线类型校验与语义清晰（非必需）。

**改动文件 2（验证用，非功能）：`tests/Sz3D.Core.Operators.Tests/`**

- 新增 PLY 解析器单测：用一个小型（几十点）`binary_little_endian` PLY 字节数组验证头解析、小端顶点解析、SOA 长度与 RGB 填充；覆盖「非 PLY 扩展名路由」「坏头/不支持 format 报错」等分支。
- 可选集成测试（标 `Category=Integration`）：对 `assets/text-pointcloud.ply` 解析，断言 `Count == 5_000_000`、X/Y/Z 范围落在预期区间、RGB 非空。

### 预期效果

删除重复特性 + 实现 PLY 解析并 `SetOutput<PointCloud>` 后：
- 属性面板出现 `FilePath`，用户可填 `assets/text-pointcloud.ply`。
- 运行整图 → `ExtractOutputs` 收到 `PointCloud` → `CloudOutput` 触发 → `UpdateCloudGeometry` → 既有 `PointCloudGeometryBuilder`/`Viewport3DX` 把「开始」文字点云归一化居中渲染到 3D 视图。
- 无需改动渲染链路、无需 LOD、无需碰实时 `ILivePointCloudSink` 通道。

### 不需要改动的部分（已核实无问题）

- 3D 渲染链路（`Viewport3DX` + `PointGeometryModel3D` + `PointCloudGeometryBuilder` + `_cloudGeometry`）—— 完整且正确。
- 归一化 `ComputeNormalization` —— 对本 PLY 范围表现正常，不会缩点/出视锥。
- LOD/降采样 —— 代码中不存在该路径，不触发，与本问题无关。
- `ExtractOutputs` 的 `PointCloud` 分发分支 —— 已就绪，只等源头产出。

### 待确认的小假设

- `.pcd`/`.bin` 是否本轮也要实现：当前场景只需 `.ply`，建议先实现 `.ply`，其余留 TODO（节点描述已宣称支持三者，长期应补齐，但不阻塞本次显示问题）。
- 输出端口类型是否改 `typeof(PointCloud)`：功能上非必需（`ExtractOutputs` 按运行时类型分发），仅为连线校验清晰度，可作为可选项。
