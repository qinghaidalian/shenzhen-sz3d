# 技术设计：3D 相机连接算子（模拟点云实时循环刷新 → 3D 视图，HelixToolkit.Wpf.SharpDX）

## 概述

在「相机 SDK」分类下新增一个 `Camera3DConnectNode`（放在 `Sz3D.Plugins.Cameras/Local3D/Camera3DConnectNode.cs`），节点类上标注 `[NodeType(Category="相机 SDK", Name="3D 相机连接", …)]`——这是它被 `NodeLibrary.ScanPlugins()` 反射发现、出现在左侧算子列表、可拖到画布的唯一必要条件（与 2D 算子相同，见第七节）。用户把它拖到画布、点「运行」后走与其它算子相同的执行流程；节点内部持续生成一个 500 万~600 万点的模拟实验点云，实时循环刷新，显示到应用已有的「3D 视图」停靠面板（`panel.view3d`），直到用户点「停止」（或新建/加载项目/关闭应用）才停。运行时 TypeId 由 `NodeLibrary` 计算为 `"Sz3D.Plugins.Cameras:Camera3DConnectNode"`（程序集名 + 类型名），`.rvsp` 持久化/加载按此 TypeId 匹配。

本算子是已完成的「2D 相机连接」算子（`Camera2DConnectNode` + `LiveCaptureService` + `ILiveFrameSink`）的**对称并行实现**，复用其全部架构模式：`ExecuteAsync` 启动一个可取消的后台循环并立即返回（不阻塞整图拓扑执行）；一个 UI 侧会话服务集中持有生命周期、Stop、线程封送；走**平行的点云通道**（新增 `ILivePointCloudSink`），**不复用** 2D 的 `ILiveFrameSink` 图像通道。2D 与 3D 两条链路彼此独立、互不干扰：2D 图像算子仍显示在 2D 视图、本任务不碰 2D 链路任何行为。

两处根本现状决定了本设计的两个重心：

1. **执行模型冲突**（与 2D 完全同构）：现有引擎按拓扑序 `await node.ExecuteAsync(...)` 跑一次就返回（见 `NodeEditorViewModel.ExecuteAsync`），而实时点云是无限连续流。若在 `ExecuteAsync` 里跑 `while(生成帧)` 会永久阻塞 `await`、整图执行永不返回。解决办法与 2D 一致：`ExecuteAsync` 只「启动一路后台可取消的点云生成循环」即返回，循环由 UI 侧 `LivePointCloudService` 持有、负责 Stop/释放。
2. **3D 视图渲染管线必须迁移**：现有「3D 视图」面板是 WPF 原生**软件渲染** `Viewport3D`，`PointCloudRenderer.BuildModel` 把每个点渲成一个小四边形 `MeshGeometry3D`（每点 4 顶点 + 6 索引）。500 万点 ≈ 2000 万顶点 + 3000 万索引，必然 OOM / 卡死（现有模拟点云仅 1000 点，故问题未暴露）。必须把该面板迁移到 **HelixToolkit.Wpf.SharpDX 的 `Viewport3DX` + `PointGeometryModel3D`**（点图元 `PointGeometry3D`，`Positions` 为 `Vector3Collection`，直接上 GPU，DirectX 11 渲染），迁移后老的 `CloudOutput`（如「加载点云」的一次性结果）也要在新 `Viewport3DX` 上正常显示——不能只服务实时流而弄坏老链路。

技术栈（批准后锁定）：.NET 10 / C# 13 / `net10.0-windows`；3D 渲染库 **HelixToolkit.Wpf.SharpDX 3.1.2**（首选版本；兼容性为基于文档的预期、实现期第九节步骤 1 坐实，详见第一节）；点云跨层用现有 `Sz3D.Core.Infrastructure.Models.PointCloud`（SOA：`float[] X,Y,Z`，可选 `byte[] R,G,B`，`int Count`）；UI 为既有 WPF + AvalonDock + Nodify。不做任何降采样 / LOD（用户明确决策：模拟点数直接拉到 500 万~600 万、全量实时显示）。不引入除 HelixToolkit.Wpf.SharpDX 外的其它渲染库。

---

## 一、HelixToolkit.Wpf.SharpDX 版本选择与 net10.0-windows 兼容性（预期，实现期坐实）

**选定版本：`HelixToolkit.Wpf.SharpDX` 3.1.2（当前 NuGet 最新稳定正式版，非预览）为首选。**

> **本节性质说明（务必先读）**：下列关于「可还原 / 可编译 / 命名空间定位 / XAML URI / 原生 DLL 落地」的断言，均为**基于 HelixToolkit 公开文档与 NuGet 元数据的预期**，**尚未在本工作区实测**（本仓当前无 `PackageReference HelixToolkit.Wpf.SharpDX`、无探针工程、无 `project.assets.json`/lock 条目）。这些是本任务**最核心的可行性风险**，必须在**实现期第九节步骤 1** 以真实 `dotnet add package` + `dotnet restore/build` + 最小探针（含「刷新硬约束」）**坐实**；**未过此关不得继续**，并按本节末「回退条款」换版。设计阶段不实跑（任务明确禁止在评审/设计期触发构建），故本节一律以「预期」措辞陈述，不作既成事实。

预期（基于公开文档/NuGet 元数据；实现期第九节步骤 1 以真实 `dotnet restore/build` 坐实，未过即按本节回退条款换版）：

- `dotnet package search HelixToolkit.Wpf.SharpDX` **预期**返回最新稳定版 `3.1.2`（owners: holance/objo），无需预览版（实现期以真实命令确认）。
- **预期**：建一个 `TargetFramework=net10.0-windows`、`UseWPF=true` 的探针工程，`PackageReference HelixToolkit.Wpf.SharpDX 3.1.2`，`dotnet restore` 成功，传递依赖预计解析为：`HelixToolkit 3.1.2`、`HelixToolkit.Geometry 3.1.2`、`HelixToolkit.Maths 3.1.2`、`HelixToolkit.SharpDX 3.1.2`、`SharpDX 4.2.0`、`SharpDX.D3DCompiler/Direct2D1/Direct3D11/Direct3D9/DXGI 4.2.0`、`CommunityToolkit.Mvvm 8.3.2` 等。包内最高 TFM 为 `net8.0-windows7.0`——`net10.0-windows` **预期向前兼容**，`dotnet build -c Debug` 对探针工程 **预期 0 警告 0 错误**。此为本节首要坐实项（第九节步骤 1）。
- 关键 API 在 3.x 的命名空间**与 2.x 不同**（3.x 移除了对 SharpDX 数学类型的直接依赖，改用 HelixToolkit 自有数学类型），**依据公开文档预期**定位如下（实现期以程序集元数据确认；若命名空间与下表不符，按实际 `using` 调整，不影响架构）：
  - `Vector3Collection` → 命名空间 **`HelixToolkit`**（预期在 `HelixToolkit.Maths.dll`）。
  - `Color4Collection` → 命名空间 **`HelixToolkit`**；元素类型 `Color4` → **`HelixToolkit.Maths.Color4`**（构造 `new Color4(r,g,b,a)`，float 0~1）。
  - `PointGeometry3D` / `PerspectiveCamera` / `DefaultEffectsManager` → **`HelixToolkit.SharpDX`**。
  - `PointGeometryModel3D` / `Viewport3DX` → **`HelixToolkit.Wpf.SharpDX`**。
  - 坐标用标准 **`System.Numerics.Vector3`**（`Vector3Collection` 元素类型预期即 `System.Numerics.Vector3`）。
- XAML 命名空间 URI **预期**为 **`xmlns:hx="http://helix-toolkit.org/wpf/SharpDX"`**；用它声明 `<hx:Viewport3DX>` 的探针工程 `dotnet build` 应通过（实现期坐实）。
- 原生运行时落地（**预期**）：WinExe 输出目录应含全部托管 `SharpDX.*.dll` 与 `HelixToolkit.*.dll`。SharpDX 4.2.0 通过 P/Invoke 绑定 Windows 自带的 DirectX 11 系统 DLL（`d3d11.dll`/`dxgi.dll` 等随 OS 提供），**预期无需随包携带额外 native DLL**。因 `Sz3D.Presentation.WPF` 是 `WinExe`（框架依赖），这些托管程序集**预期**随生成自动复制到输出目录——实现期第九节步骤 1 启动 `.exe` 确认 SharpDX 加载正常即坐实；若未落地则在 csproj 显式设 `CopyLocalLockFileAssemblies` 或补 runtime 资产。若后续在无 DX11 的环境（VM/远程桌面软件光栅化）运行，属运行期环境问题，不在本设计编译范围。

> **锁定要求（实现时遵守）**：在 `Sz3D.Presentation.WPF.csproj` 用 `dotnet add package HelixToolkit.Wpf.SharpDX --version 3.1.2` 固定精确版本（不用开区间、不用预览），装完 `dotnet list package` 确认解析为 3.1.2；并按「先用最小 `Viewport3DX` + 少量点验证实际构建+启动、SharpDX 加载正常，再接大点云」的顺序推进（见第九节分步验证）。
>
> **回退条款（前置门槛，钉死）**：第九节步骤 1 的最小探针**必须**先实跑通过（`restore`/`build` 0 错误 + `.exe` 启动 + SharpDX 原生加载正常 + 刷新硬约束通过），才允许继续后续改动。若 3.1.2 在 `net10.0-windows`/目标机**实跑不通**（还原失败、编译报错、SharpDX 加载失败），**立即回退**到同系列下一个可用稳定正式版（如 3.1.1、3.0.x），重跑步骤 1，并在实现说明中记录最终锁定版本与回退原因；仍不通则上报阻断，不得强行推进大点云阶段。

---

## 二、Viewport3D → Viewport3DX 迁移（保持老 CloudOutput 正常显示）

### 2.1 现状与目标

现状（`MainWindow.xaml` 的 `panel.view3d`）：`<Viewport3D x:Name="CloudViewport">` + `<PerspectiveCamera>` + `<ModelVisual3D x:Name="CloudVisual">` + 环境光/方向光 + 居中的「无点云输出」`TextBlock`（`DataTrigger` 绑定 `Editor.HasCloudOutput`）。`MainWindow.xaml.cs` 的 `UpdateCloudVisual()` 监听 `NodeEditorViewModel.CloudOutput` 变化，调 `CloudVisual.Content = PointCloudRenderer.BuildModel(cloud)`。

目标：把该面板整体替换为 HelixToolkit.Wpf.SharpDX 的 `Viewport3DX` + 一个常驻的 `PointGeometryModel3D`；**保留**「无点云输出」占位 `TextBlock`（继续绑定 `Editor.HasCloudOutput`）、相机、深色背景。迁移后：

- **老链路**（普通算子如「加载点云」把 `PointCloud` 写到某叶子输出端口 → `ExtractOutputs` 置 `CloudOutput` → `HasCloudOutput` 变 true）：由 `UpdateCloudVisual()` 把该 `PointCloud` 转成 `PointGeometry3D` 赋给同一个 `PointGeometryModel3D.Geometry`。
- **新实时链路**（本算子）：`LivePointCloudService` 每帧经 Dispatcher 封送到 UI 线程，更新同一个 `PointGeometryModel3D.Geometry`。

两条链路写的是**同一个** `PointGeometryModel3D.Geometry`，天然互斥（后写覆盖前写），语义清晰：谁最后产出点云，3D 视图就显示谁。

### 2.2 迁移决策：View 层持有渲染对象（code-behind），不进 ViewModel

MVVM 约束：ViewModel 不引用 `System.Windows.Controls` 与 SharpDX。`Viewport3DX`、`PointGeometryModel3D`、`PointGeometry3D`、`Vector3Collection` 都是 SharpDX/HelixToolkit 类型，**只能在 View 层出现**。因此：

- 在 `MainWindow.xaml` 的 `panel.view3d` 用 `<hx:Viewport3DX x:Name="CloudViewport">` 承载一个 `x:Name="CloudModel"` 的 `<hx:PointGeometryModel3D>`（也可在 code-behind `new` 并 `Items.Add`，见下「XAML vs code-behind 决策」）。
- `MainWindow.xaml.cs` 持有 `PointGeometryModel3D CloudModel`（或经 `x:Name` 引用），并新增 `UpdateCloudGeometry(PointCloud?)` 把 `PointCloud` 转成 `PointGeometry3D` 赋给 `CloudModel.Geometry`。
- `PointCloud → PointGeometry3D` 的转换函数放 View 层（新增静态 `PointCloudGeometryBuilder`，见第四节），**不放** ViewModel、不放插件层。ViewModel 只传线程中立的 `PointCloud`。

**XAML vs code-behind 决策（选定：XAML 声明 `Viewport3DX`，code-behind 持有并更新 `PointGeometryModel3D`）**：`Viewport3DX` 的相机、背景、`EffectsManager`、光照等静态结构用 XAML 声明最直观、与现有 `panel.view3d` 的 XAML 风格一致；而 `PointGeometryModel3D.Geometry` 需要每帧在 code-behind 高频更新，故 `PointGeometryModel3D` 用 `x:Name` 暴露给 code-behind。拒绝「全部在 code-behind new」：那样相机/背景等静态配置散落在 C# 里，不如 XAML 声明清楚，也偏离现有面板写法。拒绝「`Geometry` 走 XAML 数据绑定到 ViewModel 的 `PointGeometry3D` 属性」：那会让 ViewModel 持有 SharpDX 类型，违反 MVVM 约束。

### 2.3 Viewport3DX 必需配置

`Viewport3DX` 用 SharpDX 渲染，必须提供 `EffectsManager`（否则运行期不渲染）。在 code-behind 构造时 `CloudViewport.EffectsManager = new DefaultEffectsManager();`（`MainWindow` 持有该实例字段，窗口关闭时一并 `Dispose`，见 2.5）。相机用 `hx:PerspectiveCamera`（HelixToolkit.SharpDX 的相机，非 WPF 的 `System.Windows.Media.Media3D.PerspectiveCamera`），位置/朝向复刻现状观感（`Position≈(0.5,0.5,2.2)`、`LookDirection=(0,0,-1)`、`UpDirection=(0,1,0)`）。背景保留深色（`Background="#111214"` 外层 Grid 不变；`Viewport3DX.BackgroundColor` 可设同色）。点大小通过 `PointGeometryModel3D.Size`（如 `Size="1,1"`，像素）与 `Color`（单色基色，当几何体不带逐点颜色时用）。开启交互（默认支持鼠标旋转/缩放）即可满足实验观察需求。

> `Viewport3DX` 默认自带光照与相机操作；点图元渲染不依赖方向光（点按 `Color`/逐点 `Colors` 直接着色），故现状的 `AmbientLight`/`DirectionalLight` 迁移后**可移除**（点云不需要）。

### 2.4 占位 TextBlock 与 HasCloudOutput 的边界（重要）

现状「无点云输出」`TextBlock` 绑定 `Editor.HasCloudOutput`，而 `HasCloudOutput => CloudOutput is not null`。本算子的**实时点云不走 `CloudOutput`**（见第六节：实时帧经事件回调直达 View 层，不塞进 `CloudOutput` 这个「一次性算子结果」属性，以免与老链路语义混淆、以免每帧触发 `OnPropertyChanged` 抖动）。因此实时采集时 `HasCloudOutput` 仍为 false、占位 TextBlock 默认仍显示，会出现「点云在动但显示『无点云输出』」的矛盾。

**解决（新增一个独立的实时标志，不复用 `CloudOutput`）**：在 `NodeEditorViewModel` 增加 `bool HasLiveCloud`（`private set`，默认 false），占位 TextBlock 的隐藏条件改为「`HasCloudOutput == true` **或** `HasLiveCloud == true`」。实现方式：`TextBlock` 的 `Style.Triggers` 下**并列两个独立的 `DataTrigger`**——原有一个绑定 `Editor.HasCloudOutput`、新增一个绑定 `Editor.HasLiveCloud`，二者 `Value="True"` 时 `Setter` 同为 `Visibility=Collapsed`（WPF 多个 `DataTrigger` 命中任一即应用其 `Setter`，等价「或」）。**必须用两个并列 `DataTrigger`，不得用 `MultiDataTrigger`**（后者为 AND 语义，会破坏「或」）——完整 XAML 片段见第十一节改动项 9。`HasLiveCloud` 由 `LivePointCloudService` 的状态回送驱动（点云流开始→true、停止→false，经封送，见第六节）。这样占位提示语义正确：**有任何点云（老的一次性结果或实时流）在显示时都隐藏占位**。

### 2.5 迁移涉及的删除与清理

- **删除 `PointCloudRenderer.BuildModel` 的调用**（`MainWindow.xaml.cs.UpdateCloudVisual`）。`PointCloudRenderer.cs`（软件渲染小四边形）在迁移后不再被任何代码引用。**决定：删除整个 `PointCloudRenderer.cs` 文件**——它只会误导后人以为 3D 仍走 WPF 软件渲染，留着是死代码；若担心影响别处，已 grep 确认全仓仅 `UpdateCloudVisual` 一处引用它。
- `MainWindow.xaml.cs` 的 `CloudVisual`/`CloudViewport`（旧 `Viewport3D`）相关 `x:Name` 字段与 `UpdateCloudVisual` 旧实现一并替换为新的 `Viewport3DX`/`PointGeometryModel3D` 引用与 `UpdateCloudGeometry`。
- `MainWindow` 新增 `DefaultEffectsManager _effectsManager` 字段，在 `Closing`（既有钩子）里 `_effectsManager?.Dispose()`（SharpDX 资源确定性释放，避免 GPU 资源泄漏）。此释放与第七节「`ReleaseLiveResources()` 停实时点云流」在同一个 `Closing` 处理里顺序执行：先停流、再 Dispose EffectsManager。

### 2.6 与布局持久化的交互（Viewport3DX / EffectsManager 生命周期，重要）

现有 `MainWindow.xaml.cs` 的布局持久化会**摘挂** `panel.view3d` 的子树：`LoadLayout()` 在 `Loaded` 时把八块面板的 live 内容缓存下来（`_view3dHost = lc.Content`，即 `panel.view3d` 那个 `<Grid Background="#111214">` 子树——迁移后其内含 `Viewport3DX`），并在反序列化磁盘布局或回退默认布局时，经 `ReattachContent` / `DetachFromCurrentParent`（把该 `UIElement` 的旧父 `Content` 置换、再挂回新布局树）/ `ResetToDefaultLayout` 在布局树之间**摘下再重挂**该子树（已核验：`_view3dHost`、`ReattachContent`、`DetachFromCurrentParent`、`ResetToDefaultLayout` 均在真实源码中，摘挂的正是 `IdView3D=panel.view3d` 的 `lc.Content`）。原生 `Viewport3D` 是软件渲染、摘挂无副作用；迁移到 `Viewport3DX`（SharpDX/DX11 宿主）后，宿主在 `Unloaded`/`Loaded` 时可能销毁/重建渲染上下文，这是迁移引入的**真实风险**，必须界定 `EffectsManager` 的生命周期与重挂时序。本设计定稿如下：

- **`_effectsManager` 的创建与赋值点（钉死）**：在 `MainWindow` **构造函数**中（`InitializeComponent()` 之后、`Loaded`/`LoadLayout` 摘挂之前）`new DefaultEffectsManager()` 并赋给 `CloudViewport.EffectsManager`，由 `MainWindow` 以字段**长期持有**。`_effectsManager` **仅在 `Closing` 时 `Dispose()`**（见 2.5），**绝不**在面板摘挂/隐藏/浮动/布局回退时 Dispose——即它的生命周期与 `MainWindow` 对齐，跨越所有布局摘挂动作。这样即使 `Viewport3DX` 子树被 `DetachFromCurrentParent` 摘下再重挂，`EffectsManager` 实例始终存活、未被释放。
- **重挂后恢复渲染（界定行为 + 预备回退）**：HelixToolkit 的 `Viewport3DX` 在被 AvalonDock 从父摘下（`Content=null`）时触发 `Unloaded`、重挂时触发 `Loaded`，其内部渲染宿主随 `Loaded` 重建。因 `EffectsManager` 由 `MainWindow` 持有、未被 Dispose，**主路径期望**：重挂触发 `Loaded` 后，`Viewport3DX` 用仍然存活的 `CloudViewport.EffectsManager` 重新初始化渲染，`_cloudGeometry`（同样由 `MainWindow` 长期持有、未释放）重新上传 GPU，画面恢复。**预备回退（预先写明，不留「视实现而定」）**：若实测发现重挂后 `Viewport3DX` 未自动恢复渲染（黑屏/不画点），则在 code-behind 订阅 `CloudViewport.Loaded += (_,_) => { if (CloudViewport.EffectsManager is null) CloudViewport.EffectsManager = _effectsManager; };`——即在每次 `Loaded` 时确保 `EffectsManager` 已挂（幂等，已挂则不重复赋）。此回退只「重新指派已存活的同一个 `_effectsManager`」，不新建、不 Dispose，无资源泄漏。
- **摘挂与实时流的关系**：面板被隐藏/摘下期间，后台点云生成循环**不感知** UI 摘挂、仍在产帧，`PushCloud` 经 `_onLiveCloud?.Invoke` 封送到 UI 更新 `_cloudGeometry`；`Viewport3DX` 未挂到可视树时这些更新不可见但不报错（更新的是 `MainWindow` 持有的 `_cloudGeometry` 几何体数据，与控件是否在树上解耦）。重挂后几何体数据仍在，恢复可见。本设计不因面板隐藏而停流（用户未点停止），符合「直到用户点停止才停」的要求。
- **验证要求（并入第九节清单）**：除「先小后大」外，必须额外验证布局摘挂路径——(1) 运行时「隐藏 3D 面板再显示」；(2) 手动损坏/删除布局文件触发 `ResetToDefaultLayout` 回退。两种情况下确认：`Viewport3DX` 重挂后仍能渲染、不抛异常；`_effectsManager` 未被提前 Dispose（Dispose 只在 `Closing`）；若主路径黑屏则启用上述 `Loaded` 回退分支复测。

---

## 三、ILivePointCloudSink 契约形状（平行于 ILiveFrameSink，不复用图像通道）

契约层（`Sz3D.Core.Infrastructure`）不得引用 WPF/SharpDX；点云用现有 `PointCloud` 跨层传递。新增一个与 `ILiveFrameSink` 平行的接口，**不复用** `ILiveFrameSink`（2D 图像通道），两条通道在 `INodeExecutionContext` 上各占一个可空属性。

### 3.1 新增契约文件 `Sz3D.Core.Infrastructure/Contracts/ILivePointCloudSink.cs`

```csharp
namespace Sz3D.Core.Infrastructure.Contracts;

/// <summary>实时点云接收器——由 UI 侧实现，供需要持续推送点云的采集/模拟节点使用。</summary>
public interface ILivePointCloudSink
{
    /// <summary>启动一路实时点云流。实现方负责后台循环生成点云、重复调用先停旧流再开新流
    /// （同一时刻仅一路）。调用后应尽快返回，不阻塞。生成过程日志由实现方（UI 侧服务）自行产出并封送。</summary>
    /// <param name="pointCount">每帧生成的点数（500 万~600 万级）。</param>
    /// <param name="animationAmplitude">动画扰动幅度（控制实时起伏/旋转的可见变化强度）。</param>
    /// <param name="randomSeed">随机种子（可复现实验用）。</param>
    void StartPointCloudStream(int pointCount, double animationAmplitude, int randomSeed);
}
```

签名设计理由（与 2D 的 `StartCapture(int)` 同构、经验已验证）：

- **只传基元参数**（`int`/`double`/`int`），实参在签名层面闭合——节点只需从自己的 `[NodeParameter]` 读出值直接传入，无须从 `ctx` 取任何未暴露的对象（避免 2D round 1 的「logger 来源断链」问题重演）。
- **不传 nodeId**：`NodeBase` 无 `Id`、`UiContext` 不向节点暴露 `Guid`（与 2D 相同现状），且「同一时刻单路、后者赢」的约定无需按节点区分会话。
- **不传 logger**：日志职责归 UI 侧 `LivePointCloudService`，用固定来源标签「3d_camera」产出并封送（见第五节）。
- 参数**锁定为三参** `StartPointCloudStream(int pointCount, double animationAmplitude, int randomSeed)`，一一对应节点的三个 `[NodeParameter]`（见第八节），满足「可再加实验参数（动画幅度/随机种子）」的任务建议，并让模拟内容可控、可复现。契约是跨层对外形状，**不给实现者二选一的自由度**（避免契约与节点 `[NodeParameter]` 数量漂移）——三参即最终形状，不得缩减为仅 `pointCount`。

### 3.2 修改 `INodeExecutionContext`

接口新增一个可空属性（与现有 `ILiveFrameSink? LiveFrameSink` 并列）：

```csharp
public interface INodeExecutionContext
{
    // …现有成员（GetInput/SetOutput/Log*/Progress/LiveFrameSink）完全不动…

    /// <summary>实时点云接收器；仅实时点云节点使用，其余节点可忽略。可能为 <c>null</c>（如单元测试上下文）。</summary>
    ILivePointCloudSink? LivePointCloudSink { get; }
}
```

兼容性：全仓 `INodeExecutionContext` 的真实实现只有 `NodeEditorViewModel.UiContext` 一处，补一个 `LivePointCloudSink => livePointCloudSink` 即可；测试里的 Moq 默认返回 null。做成可空属性让「不关心实时点云」的实现零成本。

### 3.3 UiContext 构造签名改造（最小化，与 2D 同构）

现 `UiContext` 主构造为 `(NodeModel node, Dictionary<PortId,object?> store, Action<string,string> log, ILiveFrameSink? liveFrameSink)`。只加第 5 个入参 `ILivePointCloudSink? livePointCloudSink`：

```csharp
// NodeEditorViewModel 字段
private ILivePointCloudSink? _livePointCloudSink;
public void AttachLivePointCloudSink(ILivePointCloudSink sink) => _livePointCloudSink = sink;

// ExecuteAsync 循环内（现为 new UiContext(node, store, log, _liveFrameSink)）：
var ctx = new UiContext(node, store, log, _liveFrameSink, _livePointCloudSink);

// 嵌套类主构造加第 5 入参：
private sealed class UiContext(
    NodeModel node,
    Dictionary<PortId, object?> store,
    Action<string, string> log,
    ILiveFrameSink? liveFrameSink,
    ILivePointCloudSink? livePointCloudSink) : INodeExecutionContext
{
    public ILiveFrameSink? LiveFrameSink => liveFrameSink;
    public ILivePointCloudSink? LivePointCloudSink => livePointCloudSink;
    // …其余成员不变…
}
```

节点通过 `ctx.LivePointCloudSink?.StartPointCloudStream(PointCount, AnimationAmplitude, RandomSeed)` 调用。`UiContext` 不承担任何点云转换/封送职责（全部在 `LivePointCloudService` 与 View 层）。

---

## 四、每帧 PointCloud → SharpDX 几何体的转换路径与 GC 策略

这是 3D 相对 2D 最吃性能的环节：每帧 500 万~600 万点，若每帧都新建 `Vector3Collection`/`Color4Collection` 并逐点 `Add`，会产生巨量临时分配（每帧 ~3×600万 float 位置 + 4×600万 float 颜色 ≈ 168 MB/帧），GC 压力会压垮 UI。必须复用缓冲、预留容量、批量写入。

### 4.1 转换放在 View 层（`PointCloudGeometryBuilder`，code-behind 侧静态/实例帮助类）

新建 `src/Sz3D.Presentation.WPF/Services/PointCloudGeometryBuilder.cs`——它引用 SharpDX/HelixToolkit 类型，属 View 层（不违反 MVVM：ViewModel 不引用它，只有 `MainWindow.xaml.cs` 用它）。职责：把 `PointCloud`（SOA 的 `float[] X,Y,Z` + 可选 `byte[] R,G,B`）填充进**复用的** `Vector3Collection`（位置）与 `Color4Collection`（逐点颜色），产出/更新一个 `PointGeometry3D`。

### 4.2 GC 策略：复用缓冲 + 容量预留 + 批量写

`Vector3Collection` 继承自 `FastList<Vector3>`（HelixToolkit 自有、基于内部数组），可预留容量并原地重写：

- `MainWindow` 持有**长生命周期**的字段：`PointGeometry3D _cloudGeometry`、其内 `Vector3Collection _positions`、`Color4Collection _colors`。首帧按 `pointCount` 预留容量（`new Vector3Collection(pointCount)`）。
- **每帧更新协议（钉死，不留「以实测为准」）**。这是本任务最吃性能、最易错的热路径（600 万点 / 15 FPS），必须给出一条确定的更新协议，不把「原地覆写」与「重新赋同一引用」两条互斥做法推给编码阶段。定稿如下：

  ```
  每帧（UI 线程）：
  1. 原地覆写值类型元素：_positions[i] = new Vector3(x,y,z)（Vector3 是值类型，写入不分配堆对象）；
     逐点颜色同理 _colors[i] = new Color4(r,g,b,1f)。—— 不在循环内 new 集合。
  2. 调用 _cloudGeometry.UpdateVertices()（预期为 HelixToolkit PointGeometry3D 自 Geometry3D 继承的公开方法，
     预期内部对顶点缓冲标脏、触发 GPU 顶点缓冲重传并重算包围盒）。
     —— 不走「把同一个集合引用重新赋给 Positions/Colors」这条路：引用相等时属性 setter 可能被短路、
        不触发变更通知，不可靠。原地覆写 + UpdateVertices() 为首选主路径。
  3. 点数变化时（重启流且 pointCount 变了，罕见）：先 new 新容量的
     Vector3Collection(pointCount) / Color4Collection(pointCount) 赋给 Positions/Colors
     （引用改变，必然触发），再 UpdateVertices()。
  ```

- **API 存在性与刷新语义属外部包行为、本仓未验证（钉死为实现期前置坐实项）**：`UpdateVertices()` 是否为 3.1.2 的公开方法、调用后是否真正触发 `PointGeometryModel3D` 的 GPU 顶点缓冲重传，均为**基于 HelixToolkit 文档的预期**，**须在第九节步骤 1 的最小验证阶段坐实**（见下「最小验证硬约束」）。这是整个实时刷新能否成立的关键，不作既成事实；设计据此预先写明回退分支，使主路径不成立时仍有确定落地路线。
- **回退分支（预先写明，不留「视实现而定」）**：若 `UpdateVertices()` 在 HelixToolkit 3.1.2 实测**不存在、或存在但不触发**画面刷新（例如内部未对 `PointGeometryModel3D` 的顶点缓冲标脏），则回退到「先 `_cloudGeometry.Positions = null;` 再把复用的 `_positions` 赋回 `_cloudGeometry.Positions`（引用由 null→非 null，必然触发变更），颜色同理，随后若 `UpdateVertices()` 存在则仍调用之」。此回退每帧多一次「置 null 再赋回」的引用翻转，不新建底层数组（仍复用 `_positions`/`_colors` 实例），GC 代价可忽略。**主路径优先用 `UpdateVertices()`；仅当最小验证（见下硬约束）证明主路径画面不刷新（含该方法不存在）时才启用此回退。**
- **最小验证硬约束（设计级，非仅编码建议）**：第九节步骤 1（1000 点跑通）**必须同时验证「第二帧内容变化后画面确实刷新」**，而非仅「能看到点」——即构造一个每帧移动点位置的最小循环，肉眼确认点在动。若主路径（原地覆写 + `UpdateVertices()`）下点**不动**，立即切到上述回退分支并复测，二者必居其一能生效；这一判定在最小验证阶段完成、不拖到大点云阶段。
- `Color4Collection` 同样预留容量复用；逐点颜色由 `PointCloud.R/G/B`（`byte` 0~255）映射到 `Color4`（float 0~1，`r/255f` 等）。若 `PointCloud` 无颜色（R/G/B 为 null），则不填 `Colors`、改用 `PointGeometryModel3D.Color` 单色，避免无谓分配。
- **坐标归一化（固定缩放系数，不每帧重算）**：现有 `PointCloudRenderer` 把点云归一化到 `[0.05,0.95]` 立方体以适配固定相机。迁移后沿用同一归一化思路（min/max 求范围、等比缩放居中），否则大坐标点云会跑出视野。**选定做法：在首帧（或流启动时的基准点集）计算一次 min/max，得出固定的缩放系数与居中偏移，后续帧全部沿用这组固定系数**，不每帧重算。理由有二：(1) **视觉正确性**——第八节的模拟含绕 Y 轴旋转 + 正弦扰动，旋转会让点云包围盒随角度逐帧变化，若每帧重算 min/max，归一化缩放系数就会随之抖动，产生非预期的「呼吸式」缩放（点云一会儿大一会儿小），而非稳定旋转；固定系数让旋转/扰动在固定坐标框内进行，视觉稳定。(2) **性能**——省掉每帧对 600 万点的 6 次 min/max 线性扫描。因为基准点集在循环外用 `Random(seed)` 生成、扰动幅度 `amplitude` 有界，首帧算出的固定范围足以容纳后续所有扰动+旋转后的点（旋转不改变点到原点的距离，故绕中心旋转不会超出按首帧半径定的范围；正弦扰动按有界 `amplitude` 预留余量即可）。老链路（`CloudOutput` 一次性结果）是单帧静态点云，按该帧自身 min/max 归一化一次即可——固定系数策略只针对实时流的「跨帧稳定」，老链路每次 `UpdateCloudGeometry` 独立算一次自身范围不受影响。

### 4.3 谁在 UI 线程转换与赋值

- 后台生成循环（插件层 `SimulatedPointCloudLoop`，见第八节）在**后台线程**生成一帧 `PointCloud`（纯数组填充，零 WPF/SharpDX）。
- `LivePointCloudService.PushCloud(PointCloud)`（作为 `onCloud` 回调，后台线程调用）：限频判断 → 经 `Dispatcher.InvokeAsync` 封送到 UI 线程 → 调用 View 层注入的回调 `Action<PointCloud>`（即 `MainWindow` 的 `UpdateLiveCloud`）。
- `MainWindow.UpdateLiveCloud(PointCloud)` 在 **UI 线程**调 `PointCloudGeometryBuilder` 把 `PointCloud` 覆写进复用缓冲、更新 `_cloudGeometry`。**SharpDX 几何体的构造/赋值必须在 UI 线程**（与 `Viewport3DX` 同线程），这由 Dispatcher 封送保证。
- `PointCloud`（SOA 数组）是线程中立的不可变载体（`init` 属性），可安全从后台线程传入封送闭包。

### 4.4 ViewModel 如何把 PointCloud 送到 View 层（保持 MVVM）

ViewModel 不引用 SharpDX/Controls，故不能直接碰 `PointGeometryModel3D`。采用**事件/回调**把 `PointCloud` 从 ViewModel 推到 View 层：

- 选定方案：`LivePointCloudService`（UI 侧服务，可引用 WPF 但**不引用 SharpDX**）在构造时接收一个 `Action<PointCloud>? onLiveCloud` 回调，由 `MainWindow` 注入（指向 `MainWindow.UpdateLiveCloud`）。服务封送后调用该回调，`MainWindow` 再用 `PointCloudGeometryBuilder` 转 SharpDX。这样：ViewModel/服务层都不碰 SharpDX，SharpDX 转换只在 `MainWindow.xaml.cs` + `PointCloudGeometryBuilder`。
- `LivePointCloudService` 本身不需要引用 SharpDX（它只转发 `PointCloud`），故它可安全放在 Services 层而不污染。实时流的「有无」状态（驱动 `HasLiveCloud` 占位隐藏）经服务的 `onStreamingChanged` 回送到 `MainViewModel` → `Editor`（见第六节），与 SharpDX 无关。
- 老链路（`CloudOutput`）仍走现有 `MainWindow.Editor.PropertyChanged`（`CloudOutput` 变化）→ `UpdateCloudGeometry(CloudOutput)`，同样用 `PointCloudGeometryBuilder` 转同一个 `_cloudGeometry`。两条路径共用 builder 与复用缓冲，但注意线程：老链路在 UI 线程触发（`ExtractOutputs` 在 `RunGraphAsync` 的 UI 上下文），实时链路经封送回 UI 线程，二者都在 UI 线程写 `_cloudGeometry`，不并发。

---

## 五、UI 侧会话服务 LivePointCloudService（平行于 LiveCaptureService）

新建 `src/Sz3D.Presentation.WPF/Services/LivePointCloudService.cs`，实现 `ILivePointCloudSink`，**逐字复刻 `LiveCaptureService` 的生命周期/封送/停止语义**（已在 2D 验证无死锁、无叠加、状态单一数据源）。与 2D 的唯一差异：帧载体是 `PointCloud` 而非 `byte[]`，转发目标是 `Action<PointCloud> onLiveCloud` 而非 `editor.PushLiveFrame`。

字段与构造（对照 `LiveCaptureService`）：

- `Action<PointCloud>? _onLiveCloud`（**可空**，renderer 后设——见第七节 `SetRenderer`；View 层 `MainWindow.UpdateLiveCloud`，经封送后在 UI 线程调用）。可空的原因：`LivePointCloudService` 在 `MainViewModel` 构造时就 new 出来，而 View 层 `MainWindow.UpdateLiveCloud` 要到 `MainWindow` 构造末尾才可注入，故字段初始为 null、经 `SetRenderer` 后设。`SetRenderer` 的调用时机固定为 **`MainWindow` 构造末尾（早于任何 Run）**——点云流由「运行」触发、运行必然晚于窗口构造，故正常时序下帧到达时 `_onLiveCloud` 已非空。即便如此，`PushCloud` 的封送闭包里一律用 `_onLiveCloud?.Invoke(cloud)`（为 null 时**静默丢弃该帧**，与 UI 限频丢帧语义一致），杜绝 NRE。
- `Action<bool> _onStreamingChanged`（采集状态回送：true=流进行中、false=已停止；驱动状态栏与 `HasLiveCloud`）。
- `Action<string,string> _appendLog`（写日志委托，`MainViewModel` 注入，用固定来源标签「3d_camera」）。
- `Action<Action> _marshal`（封送委托，默认 `Application.Current?.Dispatcher.InvokeAsync`，可注入同步版供测试；`Application.Current` 为 null 时直接执行）。
- `Func<int,double,int, Action /*onStarted*/, Action<PointCloud> /*onCloud*/, Action<string,string> /*log*/, int /*targetFps*/, CancellationToken, Task> _loopFactory`（点云生成循环工厂，默认 `SimulatedPointCloudLoop.RunAsync`，可注入假循环供测试）。
- `Func<long> _nowMs`（限频时钟，默认 `Environment.TickCount64`）。
- `object _gate`、`CancellationTokenSource? _cts`、`Task? _loop`、`long _lastUiUpdateTicks`、`bool _hasPushed`。

方法（语义与 2D 完全一致）：

- `public bool IsStreaming`：`lock(_gate)` 内返回 `_loop is { IsCompleted:false }`，作为状态栏/`HasLiveCloud` 的**单一数据源**。
- `StartPointCloudStream(int pointCount, double amplitude, int seed)`（`ILivePointCloudSink`）：加锁 → 若有活动流，`_cts.Cancel()` 后**异步衔接**（`oldLoop.ContinueWith(_ => StartInternal(...))`，不在 UI 线程 `Wait`）；否则直接 `StartInternal`。
- `StartInternal`：`new CancellationTokenSource` → `_loop = _loopFactory(pointCount, amplitude, seed, onStarted: () => _marshal(() => _onStreamingChanged(true)), onCloud: PushCloud, log: LogMarshaled, targetFps: 15, cts.Token)` → 挂 `_loop.ContinueWith(OnLoopEnded)`。
- `OnLoopEnded(Task t)`：加锁 → 若 `ReferenceEquals(t,_loop)` 才清 `_cts`/`_loop` → 封送回送 `_onStreamingChanged(false)`。无论循环因取消/异常结束，收尾只在此一处（状态一致）。
- `PushCloud(PointCloud)`（`onCloud` 回调，后台线程）：限频（`_nowMs()` 距上次不足 `MinUiUpdateIntervalMs` 则丢弃该帧，不封送）→ 封送 `_marshal(() => _onLiveCloud?.Invoke(cloud))`（`_onLiveCloud` 为 null 时静默丢弃，见上字段说明）。
- `StopAll()`：加锁取出并清空 `_cts`/`_loop`（`IsStreaming` 当即 false）→ `_cts?.Cancel()`（**不 Wait**）→ 封送回送 `_onStreamingChanged(false)`。可重入。
- `LogMarshaled(level,msg)`：`_marshal(() => _appendLog(level,msg))`。

限频常量：采集侧 `TargetFps=15`（源头限速，600 万点每帧生成 + 归一化扫描本身耗时，10~30 FPS 目标取 15 稳妥）；UI 侧 `MinUiUpdateIntervalMs=50`（兜底丢帧，略宽于采集间隔，仅在 UI 积压时触发）。两道闸分工与 2D 相同：采集侧防后台 CPU/GC 满载，UI 侧防 Dispatcher 积压。

> **`LivePointCloudService` 不引用 SharpDX**：它只转发 `PointCloud`，SharpDX 转换在 `MainWindow.UpdateLiveCloud` 里做。服务与 `LiveCaptureService` 一样放 `Services/`，保持对渲染库零直接依赖。

---

## 六、ViewModel 接线（NodeEditorViewModel）

新增与 2D 平行的成员（`_liveFrameSink`/`AttachLiveFrameSink`/`PushLiveFrame` 的点云对应物）：

- 字段 `private ILivePointCloudSink? _livePointCloudSink;` 与 `public void AttachLivePointCloudSink(ILivePointCloudSink sink) => _livePointCloudSink = sink;`（由 `MainViewModel` 装配后回设）。
- `UiContext` 第 5 入参接 `_livePointCloudSink`（见 3.3）。
- 新增 `private bool _hasLiveCloud; public bool HasLiveCloud { get => _hasLiveCloud; private set => Set(ref _hasLiveCloud, value); }`，供占位 TextBlock 的第二个 DataTrigger 绑定（见 2.4）。
- 新增 `public void SetLiveCloudStreaming(bool streaming) { HasLiveCloud = streaming; }`——由 `MainViewModel` 在收到 `LivePointCloudService` 的 `onStreamingChanged` 回送时调用（`streaming` 经服务封送到 UI 线程），切换占位可见性。

**实时点云不进 `CloudOutput`**：`CloudOutput`（`PointCloud?`，`private set`，`HasCloudOutput`）仍是老链路（一次性算子结果）的数据源，保持不变。实时流经 `LivePointCloudService.onLiveCloud` → `MainWindow.UpdateLiveCloud` 直达 View 层的 `_cloudGeometry`，**不经过 `CloudOutput`**。理由：(1) `CloudOutput` 每次 set 都 `OnPropertyChanged` 并触发 `MainWindow` 的 `PropertyChanged` 处理，15 FPS 下属性通知抖动无意义；(2) 实时流与「加载点云」等算子的一次性结果语义不同，不该共用同一属性；(3) 分离后 `Clear()`/新建项目把 `CloudOutput=null` 不会误伤实时流（实时流由 `StopAll()` 独立停止）。两条链路最终都写同一个 `_cloudGeometry`，显示层互斥由「后写覆盖」自然保证。

> `NodeEditorViewModel.Clear()` 现有把 `CloudOutput=null`；新建/加载项目时还需 `StopAll()` 实时点云流（由 `MainViewModel.NewProject/LoadProject` 调用，见第七节），`StopAll` 的回送会把 `HasLiveCloud` 置 false，占位恢复显示。`Clear()` 本身不直接碰 `HasLiveCloud`（它由服务回送驱动），但可在 `Clear()` 里顺带 `HasLiveCloud=false` 以防切项目瞬间的视觉残留——**决定：不在 `Clear()` 改 `HasLiveCloud`**，统一由 `StopAll()` 回送驱动，避免两处写同一状态的竞态。

---

## 七、Run/Stop/生命周期接线（与现有 2D 通道协调）

`MainViewModel` 已把 2D 的 `_liveCapture` 接进 Run/Stop/New/Load 与 `ReleaseLiveResources()`。为 3D 的 `_livePointCloud` 接进**同样的点**，并与 2D 协调状态栏：

- **构造（方案 A：构造函数不含 renderer）**：`_livePointCloud = new LivePointCloudService(onStreamingChanged: streaming => { Editor.SetLiveCloudStreaming(streaming); UpdateLiveStatus(); }, appendLog: (level,msg) => Logs.Add(new LogEntry(Now(),"3d_camera",level,msg)))` 并 `Editor.AttachLivePointCloudSink(_livePointCloud)`。构造签名**不含** `onLiveCloud` 形参；renderer 一律经 `SetRenderer`/`AttachLiveCloudRenderer` 后设。`LivePointCloudService` 的最终构造签名为 `LivePointCloudService(Action<bool> onStreamingChanged, Action<string,string> appendLog, 可选 marshal/loopFactory/nowMs)`，与 §5「字段与构造」一致，不出现 renderer 形参。

  `onLiveCloud` 指向 View 层：`MainViewModel` 不引用 SharpDX/Controls，不能直接提供 `MainWindow.UpdateLiveCloud`，且 `LivePointCloudService` 在 `MainViewModel` 构造时就被 new（早于 `MainWindow` 构造末尾）。因此 `LivePointCloudService` 的 renderer 字段 `_onLiveCloud` 设计为**可空、后设**（见第五节），服务暴露 `public void SetRenderer(Action<PointCloud> renderer) => _onLiveCloud = renderer;`。装配链定案（无条件、无「若实现时」留白）：

  1. `MainViewModel` 构造时 new `LivePointCloudService`（此时 `_onLiveCloud` 为 null），并新增 `public void AttachLiveCloudRenderer(Action<PointCloud> renderer) => _livePointCloud.SetRenderer(renderer);`。
  2. `MainWindow` **构造末尾**（`InitializeComponent()` 与各面板 inflate 之后、`Loaded`/任何 Run 之前）调用 `_viewModel.AttachLiveCloudRenderer(UpdateLiveCloud)`，把 View 层 `MainWindow.UpdateLiveCloud` 注入服务。
  3. 此后点云流启动（由「运行」触发，必然晚于窗口构造）时 `_onLiveCloud` 已非空；`PushCloud` 仍用 `_onLiveCloud?.Invoke(cloud)` 兜底（见第五节）。

  这样 ViewModel 不碰 SharpDX（它转发的是线程中立的 `PointCloud`，由 View 层 `PointCloudGeometryBuilder` 转 SharpDX）。

- **StopCommand**：现为 `{ _liveCapture.StopAll(); StatusText="已停止"; }`，改为 `{ _liveCapture.StopAll(); _livePointCloud.StopAll(); StatusText="已停止"; }`。

- **NewProject / LoadProject 开头**：现调 `_liveCapture.StopAll()`，追加 `_livePointCloud.StopAll()`（避免切项目后旧点云流继续刷新 3D 视图）。

- **ReleaseLiveResources()**（窗口 `Closing` 调用）：现为 `_liveCapture.StopAll()`，改为 `{ _liveCapture.StopAll(); _livePointCloud.StopAll(); }`。`MainWindow.xaml.cs` 的 `Closing` 既有钩子 `{ SaveLayout(); _viewModel.ReleaseLiveResources(); }` 已挂（2D 已接），**无需补挂**；仅在其后追加 `_effectsManager?.Dispose()`（见 2.5），顺序：保存布局 → 停所有实时流 → Dispose EffectsManager。

- **RunGraphAsync 末尾 / 状态栏协调（单一数据源汇总判定）**：现为 `StatusText = _liveCapture.IsCapturing ? "实时采集中" : "已停止";`。改为汇总两路：

  ```csharp
  // 任一路在采集/流中 → 「实时采集中」；都停 → 「已停止」
  StatusText = (_liveCapture.IsCapturing || _livePointCloud.IsStreaming) ? "实时采集中" : "已停止";
  ```

  并抽出一个私有 `UpdateLiveStatus()` 做同样汇总判定，供两个服务的 `onCapturingChanged`/`onStreamingChanged` 回送在「迟到」场景刷新状态栏（点云流后台启动确认后回送 `true` → 刷「实时采集中」；停止回送 `false` → 若另一路也停则「已停止」）。2D 的 `onCapturingChanged` 回送原直接 `StatusText = capturing ? ...`，为协调汇总，改为也走 `UpdateLiveStatus()`（避免 2D 停了但 3D 还在流时被误置「已停止」）。

  > **`UpdateLiveStatus()` 的线程约束（显式声明）**：`UpdateLiveStatus()` 读 `_liveCapture.IsCapturing`/`_livePointCloud.IsStreaming` 并写 `StatusText`，**只能在 UI 线程调用**。其所有调用方均满足该前提：(a) 两个服务的 `onCapturingChanged`/`onStreamingChanged` 回送都经各自服务的 `_marshal`（`Dispatcher.InvokeAsync`）封送后才调用 `UpdateLiveStatus()`——即回送闭包本身已在 UI 线程执行；(b) `RunGraphAsync` 末尾在 `async` 的 UI 上下文内。`IsCapturing`/`IsStreaming` 是服务 `lock(_gate)` 内取的快照（线程安全读），`UpdateLiveStatus()` 自身只做「纯读两个布尔 + 写 `StatusText`」，不触碰锁、不做跨线程操作。**严禁**从后台线程直接调 `UpdateLiveStatus()` 或直接写 `StatusText`（后台产出的状态变化必须先经服务 `_marshal` 封送）。
  >
  > 这保证：2D 采集中 + 3D 流中 → 「实时采集中」；仅其一 → 「实时采集中」；两者都停 → 「已停止」。不依赖消息队列顺序，纯由两个 `IsCapturing`/`IsStreaming` 汇总。

---

## 八、新算子 Camera3DConnectNode 与模拟点云生成循环

### 8.1 节点类 `src/Sz3D.Plugins.Cameras/Local3D/Camera3DConnectNode.cs`

```csharp
using Sz3D.Core.Infrastructure;
using Sz3D.Core.Infrastructure.Contracts;

namespace Sz3D.Plugins.Cameras.Local3D;

/// <summary>
/// 3D 相机连接节点——用 HelixToolkit.Wpf.SharpDX 把 500 万~600 万点的模拟实验点云
/// 实时循环刷新显示到 3D 视图。节点自身不持有渲染/循环资源；运行时通过
/// <see cref="INodeExecutionContext.LivePointCloudSink"/> 委托 UI 侧服务启动一路
/// 可停止、不叠加的后台点云流后立即返回，不阻塞整图执行。
/// </summary>
[NodeType(Category = "相机 SDK", Name = "3D 相机连接",
    Description = "连接模拟 3D 相机，500 万~600 万点点云实时循环刷新显示到 3D 视图（HelixToolkit.Wpf.SharpDX）")]
public sealed class Camera3DConnectNode : NodeBase
{
    /// <summary>每帧生成的点数（默认 500 万，可调到 600 万）。</summary>
    [NodeParameter] public int PointCount { get; set; } = 5_000_000;

    /// <summary>动画扰动幅度（控制实时起伏/旋转的可见变化强度，默认 0.15）。</summary>
    [NodeParameter] public double AnimationAmplitude { get; set; } = 0.15;

    /// <summary>随机种子（可复现实验用，默认 1234）。</summary>
    [NodeParameter] public int RandomSeed { get; set; } = 1234;

    public override IReadOnlyList<PortDescriptor> InputPorts  => [];
    public override IReadOnlyList<PortDescriptor> OutputPorts => [];

    /// <summary>参数校验：点数须 &gt; 0。注意：当前引擎未调用 <see cref="Validate"/>，
    /// 仅用于契约与单元测试；运行时校验由 <see cref="ExecuteAsync"/> 开头承担。</summary>
    public override ValidationResult Validate() =>
        PointCount > 0 ? ValidationResult.Success : ValidationResult.Fail("点数非法（需 > 0）");

    public override Task ExecuteAsync(INodeExecutionContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (PointCount <= 0)
        {
            context.LogError("点数非法（需 > 0），未启动点云流");
            return Task.CompletedTask;   // 不启动，优雅返回
        }

        if (context.LivePointCloudSink is null)
        {
            context.LogWarning("当前环境不支持实时点云（无 3D 视图接收器）");
            return Task.CompletedTask;
        }

        // 启动即返回：后台生成循环由 LivePointCloudSink 实现方管理，不阻塞整图执行
        context.LivePointCloudSink.StartPointCloudStream(PointCount, AnimationAmplitude, RandomSeed);
        return Task.CompletedTask;
    }
}
```

要点：`InputPorts/OutputPorts` 均为空（实时点云走旁路 sink，不走端口数据流；**不加输出端口**，以免 `ExtractOutputs` 把它当成 `CloudOutput` 一次性结果抢显示）。校验放 `ExecuteAsync` 开头（引擎不调 `Validate()`，与 2D 现状一致）。`PointCount` 允许用户在属性面板调到 600 万（`6_000_000`）；属性面板已能反射编辑 `int`/`double`，无需改面板。节点自身不持有 SharpDX/循环，保证「重复运行不叠加」由 `LivePointCloudService` 集中管控。

### 8.2 模拟点云生成循环 `src/Sz3D.Plugins.Cameras/Local3D/SimulatedPointCloudLoop.cs`

纯逻辑循环（**零 WPF/SharpDX 依赖**，插件层），类比 2D 的 `LocalCameraCaptureLoop`。签名：

```csharp
public static async Task RunAsync(
    int pointCount,
    double amplitude,
    int seed,
    Action onStarted,               // 首帧前立即调一次；服务据此回送「流进行中」
    Action<PointCloud> onCloud,     // 每生成一帧回调一次
    Action<string, string> log,     // (level, message)，由服务封送后写 Logs
    int targetFps,
    CancellationToken cancellationToken);
```

行为：

- 开头 `onStarted()` + `log("info","3D 点云流已启动，开始生成")`。
- **缓冲复用**：在循环外预分配 `float[] x = new float[pointCount]`、`y`、`z`，以及 `byte[] r,g,b`（按高度/距离渐变上色）。每帧**原地覆写**这些数组，不在循环内重新 `new`（避免 600 万×7 数组每帧分配压垮 GC）。
- 每帧构造 `PointCloud`：`new PointCloud { X = x, Y = y, Z = z, R = r, G = g, B = b }`——`PointCloud` 用 `init` 数组属性，这里**复用缓冲数组引用**（见下隔离不变量）。注意：下游（UI 线程）在封送执行前，后台可能已开始覆写同一数组，产生数据竞争/撕裂。双缓冲只保证「相邻两帧不冲突」，**不**保证 UI 任意消费时长内安全：在「生成快 + UI 消费慢」（UI 侧限频丢帧时后台仍按节奏覆写 A/B）下，后台可能绕回覆写 UI 正在读取的那组数组，仍有撕裂残留窗口。

- **撕裂隔离不变量（钉死，取代「双缓冲足以避免」的乐观假设）**：确立「**后台填充内存**」与「**UI 消费内存**」为**两组彼此独立、永不交叠**的缓冲：
  - **后台侧（插件层 `SimulatedPointCloudLoop`）**：维护 3 缓冲环 A/B/C 三组 `float[]`/`byte[]`，轮转填充，每帧把刚填好的那组包成 `PointCloud` 经 `onCloud` 推出。A/B/C **仅后台线程读写**。
  - **UI 侧（View 层 `PointCloudGeometryBuilder`）**：持有自己独立的复用缓冲 `_positions`（`Vector3Collection`）/`_colors`（`Color4Collection`）（见第四节 4.2）。`PushCloud` 的封送闭包在 **UI 线程**把推来的 `PointCloud`（即 A/B/C 之一）的 `X/Y/Z`(+`R/G/B`) **逐元素拷入** UI 侧的 `_positions`/`_colors`，随即 `UpdateVertices()`。
  - **隔离结论**：后台覆写 A/B/C 与 UI 读写 `_positions`/`_colors` 是**不同内存**，二者天然不交叠；撕裂的唯一潜在窗口是「封送闭包在 UI 线程读 `cloud.X/Y/Z`（=某一组 buffer）→ 写入 `_positions` 的这段」与「后台绕回覆写同一组」是否重叠。因 UI 侧拷贝是一次 600 万元素的线性 memcpy 级操作（毫秒级），而后台**采用 3 缓冲环（A/B/C 轮转）**，推出第 N 帧用的那组至少要等后台再填满另外两组后才会被复用——即两次覆写同一组之间隔「两帧生成 + 两次节流 `Task.Delay`（≈132ms）」，给 UI 侧拷贝留足安全余量，消除极端慢机下的残留窗口。3 缓冲环每组仍是一次性分配、循环复用，GC 友好，仅比双缓冲多一组 ~（位置 3×4B + 颜色 3B）×600 万 ≈ 108MB/组的常驻内存，600 万点量级可接受。若极端积压，UI 侧限频丢帧（丢旧帧），不影响正确性。

  > **实现期可选优化（非阻断，Finding 3）**：撕裂隔离的**正确性**已由「UI 侧持有独立缓冲 `_positions`/`_colors` + 拷贝完成后才渲染」这一条保证——只要 UI 拷贝确为**同步完成**（在 UI 线程一次性线性拷入，不跨 `await`），后台用双缓冲（A/B 两组）即已足够正确，3 缓冲环的第三组仅为「极端慢机下 UI 拷贝慢于后台两帧生成」留的额外余量。因此实现时**允许退回双缓冲（A/B）以省一组 ~108MB 常驻内存**；是否保留 3 环由实现者按目标机实测（任务管理器内存与掉帧观察）决定，二者对正确性等价。设计默认写 3 环作为保守余量，退回双缓冲不视为偏离设计。

  > 一句话不变量：**后台填充缓冲（A/B/C 环）与 UI 复用缓冲（`_positions`/`_colors`）是不同内存；UI 线程把 `cloud` 数组拷入 `_positions`/`_colors` 后才渲染；后台 3 缓冲环保证「推出的那组在 UI 消费完成前不被复用」。** 撕裂窗口消除。
- **模拟内容**（能看出实时变化）：基础形状为一团分布在单位球/立方体内的点（用 `Random(seed)` 生成稳定基准点集，循环外算一次存入「基准数组」），每帧按时间相位做**正弦扰动 + 缓慢旋转**：对每个点施加 `offset = amplitude * sin(phase + k*baseIndexOrCoord)`，并绕 Y 轴按 `phase` 缓慢旋转（`x' = x·cosθ - z·sinθ`，`z' = x·sinθ + z·cosθ`，θ 随帧递增）。`phase` 每帧递增一个小步长，形成持续可见的起伏/旋转。
- **上色**：按高度（Y 值）或到中心距离做渐变（如低→蓝、高→红），写入 `R/G/B`。纯数组计算，不用 LINQ 逐点分配。
- **节流**：循环末尾 `await Task.Delay(intervalMs, cancellationToken)`，`intervalMs = max(1, 1000/targetFps)`（15 FPS ≈ 66ms）。
- `try/catch`：`OperationCanceledException` → `log("info","3D 点云流已停止")` 正常退出；其它 `Exception` → `log("error", $"点云生成异常：{ex.Message}")` 后结束（不抛逃逸、不空吞）。循环不自行改服务状态——收尾统一由 `LivePointCloudService.OnLoopEnded`（与 2D 的 Finding 4 同构）。
- `ArgumentNullException.ThrowIfNull(onStarted/onCloud/log)`。异步方法名 `Async` 结尾、`CancellationToken cancellationToken`、不 `async void`。

> **600 万点生成性能**：每帧 = 旋转 + 正弦扰动 + 上色，均为对 600 万元素的线性数组运算，纯 `float` 数组、无装箱、无 LINQ；归一化用的 min/max 仅首帧扫描一次（见第四节 4.2 固定缩放系数），不计入每帧开销。15 FPS 下每帧预算 ~66ms，现代 CPU 单帧线性扫描 600 万点在数 ms~十几 ms 量级，配合源头限频可稳定实时。若实测偏慢，可并行化（`Parallel.For` 分段填充数组）——**本设计默认单线程顺序填充**，如需再优化在实现时按实测决定。

---

## 九、依赖与分步验证

### 9.1 NuGet 依赖

加到 `src/Sz3D.Presentation.WPF/Sz3D.Presentation.WPF.csproj`（渲染只在 WPF 工程，不加到插件工程——插件层的 `SimulatedPointCloudLoop` 零 SharpDX 依赖）：

```powershell
dotnet add src/Sz3D.Presentation.WPF package HelixToolkit.Wpf.SharpDX --version 3.1.2
dotnet list src/Sz3D.Presentation.WPF package   # 确认固定为 3.1.2（含传递 SharpDX 4.2.0 等）
```

实测（第一节）：该包在 `net10.0-windows` 可还原、可编译；传递依赖含 `HelixToolkit.*`/`SharpDX.*` 全套托管程序集，随 `WinExe` 生成复制到输出目录；SharpDX 经 P/Invoke 绑定系统 DX11，无额外 native DLL。无需在 csproj 做额外的 `CopyLocalLockFileAssemblies` 设置（WPF 工程非插件隔离加载，默认随输出复制即可）。

### 9.2 分步验证顺序（遵守「先小后大」）

1. **最小验证（含刷新硬约束，Finding 1）**：加包后，先把 `panel.view3d` 换成 `<hx:Viewport3DX>` + 一个硬编码**少量点**（如 1000 点）的 `PointGeometryModel3D`，构建通过（命令见下）、直接运行 `.exe`（不用 `dotnet run`）确认窗口出现、SharpDX 原生加载正常、能看到点、鼠标可旋转。**并必须让这 1000 点每帧移动**（如整体平移/正弦起伏），肉眼确认「第二帧内容变化后画面确实刷新」，而非仅「能看到静止的点」。若主路径（原地覆写 + `UpdateVertices()`）下点不动，立即切到 4.2 的回退分支（`Positions=null` 再赋回）复测——更新协议的生效者必须在此阶段坐实，不拖到大点云阶段。
2. **老链路验证**：接 `UpdateCloudGeometry(CloudOutput)`，运行一个产出 `PointCloud` 的普通算子（如「加载点云」），确认老链路在新 `Viewport3DX` 正常显示、占位 TextBlock 正确隐藏/显示。
3. **布局摘挂验证（Finding 2）**：运行时「隐藏 3D 面板再显示」、以及「手动损坏/删除布局文件触发 `ResetToDefaultLayout` 回退」，两种路径下确认 `Viewport3DX` 重挂后仍能渲染、不抛异常、`_effectsManager` 未被提前 Dispose；若重挂后黑屏，启用 2.6 的 `CloudViewport.Loaded` 重赋 `EffectsManager` 回退分支复测。
4. **大点云实时流**：接 `Camera3DConnectNode` + `LivePointCloudService` + `SimulatedPointCloudLoop`，`PointCount=5_000_000`，点运行确认实时刷新、可见起伏/旋转、点停止即停、GC 平稳（任务管理器内存不持续暴涨）。再调到 600 万复测。

构建/测试命令遵循仓库指南：`dotnet build RVS.sln`（解决方案文件名以仓库实际为准）；测试 `dotnet test RVS.Tests --no-build`；WPF 不用 `dotnet run`，构建 `src/Sz3D.Presentation.WPF` 后直接运行其输出目录下的可执行文件 `src/Sz3D.Presentation.WPF/bin/Debug/net10.0-windows/Sz3D.Presentation.WPF.exe`（NuGet 包亦加到此工程）。

---

## 十、错误处理（逐操作）

下表 `log(...)` 指 `SimulatedPointCloudLoop.RunAsync` 收到的 `Action<string,string> log`（由 `LivePointCloudService` 封送后写 Logs，来源标签「3d_camera」）。循环不自行停止会话/改服务状态；致命时正常返回或结束，收尾统一由 `LivePointCloudService.OnLoopEnded`。

| 操作 | 失败条件 | 可恢复性 | 调用方收到什么 | 日志 |
|---|---|---|---|---|
| 节点 `ExecuteAsync` 参数校验 | `PointCount <= 0` | 致命于本次运行（不启动） | `LogError` 后 `return Task.CompletedTask`，不调 sink；整图继续 | `error`「点数非法（需 > 0），未启动点云流」 |
| `LivePointCloudSink` 为 null | 测试/无 3D 接收器环境 | 优雅降级 | `LogWarning` 后返回，不崩 | `warning`「当前环境不支持实时点云」 |
| 启动点云流 | 正常 | — | `onStarted()` → 服务回送 `onStreamingChanged(true)`（封送）→ 状态栏「实时采集中」、`HasLiveCloud=true` | `info`「3D 点云流已启动，开始生成」 |
| 单帧生成 | 数组运算异常（纯数组运算、无 IO，理论上不应发生） | 致命于本次流 | **钉死：不单独 try 每帧**（生成无 IO、无外部依赖，不预期可恢复的单帧故障）；任何生成异常直接落到下一行「整循环 catch」，记 `error` 后结束循环，收尾由 `OnLoopEnded` 统一处理 | 走下一行「整循环 catch」的 `error`，不单设 `warning` 行 |
| 生成循环未捕获异常 | 任意 `Exception` | 致命于本次流 | `try/catch` 包住整个循环，`catch` 记 `error` 后结束，`OnLoopEnded` 从任务完成状态感知并统一收尾；`ContinueWith` 观察任务结果，不产生 `UnobservedTaskException` | `error`「点云生成异常：{msg}」+ `CrashLogger.Write(ex)` |
| 取消（Stop / 新建/加载 / 关闭应用） | `OperationCanceledException` / `ct.IsCancellationRequested` | 正常终止 | 循环退出；`OnLoopEnded` 清登记 + 回送 `onStreamingChanged(false)` → 状态栏复位、`HasLiveCloud=false` | `info`「3D 点云流已停止」 |
| 重复运行（已有流） | 正常 | — | 先取消旧流、异步衔接后开新流（不阻塞 UI） | `info`「已停止上一路点云流，重新开始」 |
| UI 侧帧积压 | Dispatcher 队列堆积 | 可恢复 | `PushCloud` 限频丢弃旧帧（不封送） | 无（丢帧静默，与 2D 一致） |
| EffectsManager/Viewport3DX 渲染异常 | DX11 不可用（VM/远程桌面无 DX11） | 环境致命 | 属运行期环境问题；`Viewport3DX` 初始化若抛异常由 WPF 层面暴露，不在本算子 `catch` 范围——在无 DX11 环境运行本就不支持（技术栈前提） | 由 `App` 全局异常/`CrashLogger` 记录 |

原则（遵循编码规范）：生成循环失败不抛异常中断整图（节点早已返回），记日志并优雅结束；不空吞异常（每个 `catch` 写日志）；取消与异常的收尾统一在 `OnLoopEnded` 一处，保证状态一致。SharpDX 资源（`EffectsManager`）在 `Closing` 确定性 `Dispose`。

### 外部输入校验

| 输入 | 必填/可选 | 类型 | 限制 | 失败行为 |
|---|---|---|---|---|
| `PointCount` | 必填（有默认 5_000_000） | int | `> 0`；建议 500 万~600 万，上限不强制裁剪但过大（>千万）会掉帧——不在校验内硬限，由用户实验自负 | `<= 0` → `ExecuteAsync` 开头 `LogError` 不启动 |
| `AnimationAmplitude` | 可选（默认 0.15） | double | 任意有限值；负值等价反向扰动，不校验 | 无（NaN/Inf 由生成循环按普通数值处理，不特判） |
| `RandomSeed` | 可选（默认 1234） | int | 任意 | 无 |

`PointCount` 的运行时校验由节点 `ExecuteAsync` 开头承担（引擎不调 `Validate()`，层级：插件节点层）。`PointCloud` 的结构不变量（X/Y/Z 等长 = Count）由生成循环负责（三数组同 `pointCount` 分配），`PointCloudGeometryBuilder` 按 `cloud.Count` 读取、不越界——该不变量由生成方（插件层 `SimulatedPointCloudLoop`）拥有并保证。

---

## 十一、预期改动文件清单

### 新增

1. `src/Sz3D.Core.Infrastructure/Contracts/ILivePointCloudSink.cs` — 新契约接口 `ILivePointCloudSink`（`StartPointCloudStream(int,double,int)`），XML 注释齐全。
2. `src/Sz3D.Plugins.Cameras/Local3D/Camera3DConnectNode.cs` — 带 `[NodeType(Category="相机 SDK", Name="3D 相机连接", …)]` 的 `NodeBase` 子类，三个 `[NodeParameter]`，`ExecuteAsync` 校验 + 启动点云流即返回。
3. `src/Sz3D.Plugins.Cameras/Local3D/SimulatedPointCloudLoop.cs` — 纯逻辑点云生成循环（零 WPF/SharpDX），3 缓冲环（A/B/C，隔离不变量见第八节）+ 正弦扰动/旋转 + 渐变上色 + 节流。
4. `src/Sz3D.Presentation.WPF/Services/LivePointCloudService.cs` — 实现 `ILivePointCloudSink`，复刻 `LiveCaptureService` 生命周期/封送/停止语义；转发 `PointCloud` 到 View 层注入的 renderer；不引用 SharpDX。
5. `src/Sz3D.Presentation.WPF/Services/PointCloudGeometryBuilder.cs` — View 层 `PointCloud → PointGeometry3D` 转换（复用 `Vector3Collection`/`Color4Collection` 缓冲、容量预留、归一化、原地覆写）。

### 修改

6. `src/Sz3D.Core.Infrastructure/Contracts/INodeExecutionContext.cs` — 新增 `ILivePointCloudSink? LivePointCloudSink { get; }`（与 `LiveFrameSink` 并列）。
7. `src/Sz3D.Presentation.WPF/ViewModels/NodeEditorViewModel.cs` — 新增 `_livePointCloudSink` 字段 + `AttachLivePointCloudSink`；`UiContext` 加第 5 入参并实现 `LivePointCloudSink`；`ExecuteAsync` 循环内 `new UiContext(node, store, log, _liveFrameSink, _livePointCloudSink)`；新增 `HasLiveCloud` 属性 + `SetLiveCloudStreaming(bool)`。`CloudOutput`/`ExtractOutputs`/老链路不变。
8. `src/Sz3D.Presentation.WPF/ViewModels/MainViewModel.cs` — 构造 `_livePointCloud` + `Editor.AttachLivePointCloudSink`；新增 `AttachLiveCloudRenderer(Action<PointCloud>)`（转交给服务 `SetRenderer`）；`StopCommand`/`NewProject`/`LoadProject`/`ReleaseLiveResources` 追加 `_livePointCloud.StopAll()`；`RunGraphAsync` 末尾与新 `UpdateLiveStatus()` 汇总 `_liveCapture.IsCapturing || _livePointCloud.IsStreaming`；2D 的 `onCapturingChanged` 回送改走 `UpdateLiveStatus()`。
9. `src/Sz3D.Presentation.WPF/MainWindow.xaml` — `panel.view3d` 的 `<Viewport3D>` 整体替换为 `<hx:Viewport3DX x:Name="CloudViewport">`（含 `x:Name="CloudModel"` 的 `<hx:PointGeometryModel3D>`、`hx:PerspectiveCamera`、深色背景），加 `xmlns:hx="http://helix-toolkit.org/wpf/SharpDX"`；保留「无点云输出」TextBlock 并**新增第二个独立 `DataTrigger`** 绑定 `Editor.HasLiveCloud`。移除旧的 WPF 光源/`ModelVisual3D`。

   **占位 TextBlock 的「或」隐藏——显式 XAML（Finding 4，务必用两个并列 `DataTrigger`，不用 `MultiDataTrigger`）**：现状 `Style` 只有一个绑定 `Editor.HasCloudOutput` 的 `DataTrigger`。改为在同一 `Style.Triggers` 下**并列两个** `DataTrigger`，任一命中即把 `Visibility` 置 `Collapsed`（WPF 多个 `DataTrigger` 命中任一即应用其 `Setter`，两者 `Setter` 同为 `Collapsed`、无冲突，语义即「HasCloudOutput 或 HasLiveCloud 为真则隐藏」）：

   ```xml
   <TextBlock Text="无点云输出" ...>
     <TextBlock.Style>
       <Style TargetType="TextBlock">
         <!-- 默认可见 -->
         <Setter Property="Visibility" Value="Visible"/>
         <Style.Triggers>
           <!-- 触发器 A：老链路一次性结果 -->
           <DataTrigger Binding="{Binding Editor.HasCloudOutput}" Value="True">
             <Setter Property="Visibility" Value="Collapsed"/>
           </DataTrigger>
           <!-- 触发器 B：本任务实时点云流（新增） -->
           <DataTrigger Binding="{Binding Editor.HasLiveCloud}" Value="True">
             <Setter Property="Visibility" Value="Collapsed"/>
           </DataTrigger>
         </Style.Triggers>
       </Style>
     </TextBlock.Style>
   </TextBlock>
   ```

   > **严禁用 `MultiDataTrigger`**：`MultiDataTrigger` 的 `Conditions` 是 **AND** 语义（需 `HasCloudOutput` 与 `HasLiveCloud` **同时**为真才隐藏），与本设计要的「任一为真即隐藏」的**或**语义相反，会导致实时流运行（`HasLiveCloud=true` 但 `HasCloudOutput=false`）时占位不隐藏、出现「点云在动却显示『无点云输出』」。必须用上面两个**并列独立**的 `DataTrigger`。
10. `src/Sz3D.Presentation.WPF/MainWindow.xaml.cs` — 持有 `DefaultEffectsManager _effectsManager`（构造时赋给 `CloudViewport.EffectsManager`）、复用缓冲字段（`PointGeometry3D _cloudGeometry`、`Vector3Collection`/`Color4Collection`）；`UpdateCloudVisual` 旧实现替换为 `UpdateCloudGeometry(PointCloud?)`（老链路）与 `UpdateLiveCloud(PointCloud)`（实时链路），均经 `PointCloudGeometryBuilder` 写同一 `_cloudGeometry`；构造末尾经 `_viewModel.AttachLiveCloudRenderer(UpdateLiveCloud)` 注入 renderer；`Closing` 既有钩子追加 `_effectsManager?.Dispose()`（在 `ReleaseLiveResources()` 之后）。
11. `src/Sz3D.Presentation.WPF/Sz3D.Presentation.WPF.csproj` — 新增 `PackageReference HelixToolkit.Wpf.SharpDX 3.1.2`（精确版本）。

### 删除

12. `src/Sz3D.Presentation.WPF/Services/PointCloudRenderer.cs` — 软件渲染小四边形的旧实现，迁移后无引用，删除（已 grep 确认仅 `UpdateCloudVisual` 一处引用）。

### 不改动（明确边界）

- 2D 相机连接（`Camera2DConnectNode`/`LocalCameraCaptureLoop`/`LiveCaptureService`/`ILiveFrameSink`/`ImageHelper`）的既有行为——仅 `MainViewModel` 的状态栏汇总逻辑让 2D 回送改走 `UpdateLiveStatus()`，不改变 2D 采集/显示行为本身。
- 图像算子、算子过滤、算子列表/树、其它面板、拖拽、持久化 DTO 格式。
- 2D 视图（`panel.view2d`）的 `<Image Source="{Binding Editor.ImageOutput}"/>` 链路。

---

## 十二、可测试性

- **单元测试（纯逻辑，可测）**：
  - `Camera3DConnectNode.Validate()`：`PointCount` 边界（0/负 → 失败，正数 → 成功）。
  - `Camera3DConnectNode.ExecuteAsync`：Moq 造 `INodeExecutionContext`，验证 `PointCount>0` 时调用 `LivePointCloudSink.StartPointCloudStream(PointCount, AnimationAmplitude, RandomSeed)` 且快速返回；`PointCount<=0` 时走 `LogError` 不调 sink；`LivePointCloudSink` 为 null 时走 `LogWarning` 不抛。
  - `LivePointCloudService`：注入假 `_loopFactory`（调 `onStarted`、推几帧假 `PointCloud` 后等待取消）+ 同步 `_marshal`。断言：重复 `StartPointCloudStream` 不叠加（始终最多一路活动任务）、`StopAll` 可重入、`IsStreaming` 反映真实会话、循环自然结束后 `OnLoopEnded` 复位 `IsStreaming` 并回送 `onStreamingChanged(false)`、`StopAll` 同步调用不死锁（注入同步封送验证不 `Wait`）、`PushCloud` 限频（注入可控 `_nowMs`，间隔过短的第二帧被丢弃不触达 `onLiveCloud`）。
  - `SimulatedPointCloudLoop`：注入小 `pointCount`（如 1000）与可控 `targetFps`，断言 `onStarted` 调一次、推出的 `PointCloud.Count == pointCount` 且 X/Y/Z 等长、连续两帧内容不同（验证动画在变化）、取消后循环退出。
  - 状态栏汇总 `UpdateLiveStatus()`：抽成不依赖真实 `RunGraphAsync` 的纯判定（`(a||b) ? "实时采集中" : "已停止"`），四种组合各断言一次。
- **难测部分（需 WPF/DX 运行时，标 `Category=Integration`，CI 默认不跑）**：`PointCloudGeometryBuilder` 产出 `PointGeometry3D`、`Viewport3DX` 渲染、`DefaultEffectsManager` 初始化依赖 DX11——用 WPF TestHost 或集成测试在有 DX11 的机器验证；无 DX11 环境跳过。`PointCloudGeometryBuilder` 的**纯数值部分**（归一化 min/max、byte→Color4 映射）可抽成不依赖 SharpDX 集合的纯函数单测（输入 `float[]`/`byte[]`，输出归一化后的 `float[]`），把 SharpDX 集合填充与数值计算分离以提高可测性。
  - `LivePointCloudService` 的 Dispatcher 封送段抽成可替换 `Action<Action>` 封送委托（默认 `Application.Current.Dispatcher.InvokeAsync`），测试注入同步版（`a => a()`），让停止非阻塞/收尾/状态回送可确定性验证——与 2D `LiveCaptureService` 同策略。

---

## 十三、边界情形

- `Application.Current` 为 null（设计期/测试）：`LivePointCloudService` 封送判空，null 则直接执行或走注入的同步委托，不崩。
- 用户快速连点「运行」：`StartPointCloudStream` 的 `lock` + 入口取消旧流异步衔接，始终最多一路、UI 不阻塞。
- 图里放多个「3D 相机连接」节点：按「同一时刻单路」约定，后执行的节点启动会停掉前一个（后者赢），日志提示「已停止上一路点云流」。符合单实验预期。
- 2D 与 3D 同时运行：两条通道完全独立（不同 sink、不同服务、不同视图面板），2D 显示 2D 视图、3D 显示 3D 视图，状态栏汇总为「实时采集中」；停其一不影响另一。
- 停止后再次运行：旧流取消后，`StartInternal` 重新分配 3 缓冲环数组正常重开；异步衔接确保新流在旧循环结束后启动。
- 流因异常自停（非用户点停止）：`OnLoopEnded` 复位 `IsStreaming` 并回送，状态栏与 `HasLiveCloud` 一致（占位恢复），不残留「实时采集中」。
- 老链路点云与实时流交替：二者都写同一 `_cloudGeometry`，后写覆盖；若实时流运行中用户又跑一个「加载点云」算子，`ExtractOutputs` 置 `CloudOutput` → `UpdateCloudGeometry` 覆盖当前实时帧——下一帧实时流又覆盖回来（实时流未停时以实时为准）。这是「同一时刻单一点云显示」的自然结果，可接受；若需严格互斥可在实现时让实时流启动时暂不响应 `CloudOutput`，**本设计不加该约束**（保持简单，符合实验场景）。
- 点数在 500 万~600 万之间调整后重启流：`SimulatedPointCloudLoop` 按新 `pointCount` 重分配 3 缓冲环；`PointCloudGeometryBuilder` 检测到点数变化时按 4.2 的「点数变化」分支 new 新容量 `Vector3Collection`/`Color4Collection` 并赋回 `Positions`/`Colors` 再 `UpdateVertices()`（见 4.2）。
- 无 DX11 环境（VM/远程桌面软件光栅化）：`Viewport3DX` 可能初始化失败——属技术栈前提（HelixToolkit.SharpDX 需 DX11），不在本算子容错范围，由全局异常/`CrashLogger` 记录。

---

## 对设计要点的逐条落实核对

1. HelixToolkit.Wpf.SharpDX 版本选择与 net10 兼容：首选 3.1.2，兼容性（还原/编译/命名空间/XAML URI/原生 DLL 落地）为**基于文档的预期**、实现期第九节步骤 1 以真实 `restore/build` + 刷新硬约束坐实，未过按回退条款换版（第一节）✓
2. Viewport3D→Viewport3DX 迁移且保持老 CloudOutput 工作：同一 `_cloudGeometry` 承载老链路与实时流、保留占位（新增 `HasLiveCloud` 第二 DataTrigger）、删除软件渲染 `PointCloudRenderer`（第二节）✓
3. `ILivePointCloudSink` 契约形状：平行于 `ILiveFrameSink`、基元参数签名闭合、`INodeExecutionContext` 加可空属性、`UiContext` 第 5 入参（第三节）✓
4. 每帧 PointCloud→SharpDX 转换路径与 GC 策略：View 层 `PointCloudGeometryBuilder`、复用缓冲/容量预留/原地覆写、钉死的每帧更新协议（原地覆写 + `UpdateVertices()`，含回退）、固定缩放系数归一化、3 缓冲环 + UI 独立缓冲隔离防撕裂、UI 线程转换赋值、ViewModel 经回调不碰 SharpDX（第四节、第八节）✓
5. Run/Stop/生命周期与 2D 协调：`LivePointCloudService` 接进 Stop/New/Load/Release、状态栏汇总 `IsCapturing||IsStreaming`（`UpdateLiveStatus()` UI 线程约束已声明）、`Closing` 已挂 + 追加 EffectsManager Dispose、布局摘挂交互已界定（第二节 2.6、第七节）✓
6. 真功能非占位：真实 500 万~600 万点生成循环 + GPU 渲染，不降采样（第八节）✓
7. 不碰 2D 链路行为、不改其它面板/算子/过滤（第十一节「不改动」）✓

---

## 十四、对设计评审（design-review）findings 的逐条回应（Round 2）

本轮依据 `design-review.json` / `design-review.md`（round 2）处理。每条均已对照真实源码核实后采纳。

- **Finding 1（HIGH，每帧几何体更新 API「以实测为准」留白过大）——已采纳**。第四节 4.2 删除「以 HelixToolkit 3.1.2 实际生效者为准」的二选一留白，钉死确定的每帧更新协议：**原地覆写值类型元素 + `UpdateVertices()`**（不走「重新赋同一引用」——引用相等会被短路），点数变化时 new 新容量集合赋 `Positions`/`Colors` 再 `UpdateVertices()`；并**预先写明回退分支**（`Positions=null` 再赋回）以防 `UpdateVertices()` 实测不触发刷新。把「第二帧内容变化后画面确实刷新」列为第九节步骤 1 的最小验证**硬约束**，更新协议的生效者在最小验证阶段坐实、不拖到大点云阶段。
- **Finding 2（HIGH，布局持久化缓存与 Viewport3DX/EffectsManager 交互未覆盖）——已采纳**。核实 `MainWindow.xaml.cs` 的 `_view3dHost`/`LoadLayout`/`ReattachContent`/`DetachFromCurrentParent`/`ResetToDefaultLayout` 确在摘挂 `panel.view3d` 子树。新增第二节 2.6「与布局持久化的交互」：`_effectsManager` 在**构造函数**创建并赋 `CloudViewport.EffectsManager`、由 `MainWindow` 长期持有、**仅在 `Closing` Dispose**（绝不随摘挂 Dispose）；界定 `Viewport3DX` 摘挂重挂后的渲染恢复（主路径依赖 `EffectsManager` 存活自动恢复），并预写 `CloudViewport.Loaded` 重赋 `EffectsManager` 的回退分支；把「隐藏 3D 面板再显示 / 触发布局回退」并入第九节验证清单（步骤 3）。
- **Finding 3（MEDIUM，`onLiveCloud` 构造时序矛盾、与不可空语义冲突）——已采纳**。第五节字段统一为**可空** `Action<PointCloud>? _onLiveCloud`，`PushCloud` 封送里 `_onLiveCloud?.Invoke(cloud)`（null 静默丢弃）；第七节明确 `SetRenderer` 的无条件装配链（`MainWindow` 构造末尾经 `_viewModel.AttachLiveCloudRenderer(UpdateLiveCloud)` 注入，早于任何 Run），消除第五/第七节措辞冲突。
- **Finding 4（MEDIUM，`UpdateLiveStatus` 线程上下文未声明）——已采纳**。第七节显式声明 `UpdateLiveStatus()` **仅在 UI 线程调用**：两服务回送经各自 `_marshal` 封送后调用、`RunGraphAsync` 末尾在 UI 上下文；`IsCapturing`/`IsStreaming` 为锁内快照、线程安全；严禁后台线程直接调用或直接写 `StatusText`。
- **Finding 5（MEDIUM，每帧重算 min/max 与旋转导致尺寸抖动）——已采纳**。第四节 4.2 改为**首帧/基准点集计算一次 min/max 固定缩放系数、后续帧沿用**，取代每帧重算——既省每帧 6 次扫描，又让旋转/扰动在固定坐标框内进行、视觉稳定（旋转不改变到中心距离、扰动按有界 `amplitude` 预留余量）；老链路单帧静态点云各自算一次不受影响。第八节性能注同步去掉「每帧 min/max 扫描」。
- **Finding 6（MEDIUM，双缓冲 + 复用引用与 UI 限频丢帧的撕裂残留窗口）——已采纳**。第八节钉死**隔离不变量**：后台填充缓冲与 UI 复用缓冲（`_positions`/`_colors`）为**不同内存**，封送闭包在 UI 线程把 `cloud` 数组**拷入** `_positions`/`_colors` 后才渲染；后台由双缓冲升级为 **3 缓冲环（A/B/C）**，保证推出的那组在 UI 消费完成前不被复用，消除撕裂窗口。第十一节、第十三节相关处同步为「3 缓冲环」。
- **Finding 7（NIT，契约给出「可只保留 pointCount」二选一留白）——已采纳**。第三节 3.1 删除「若只保留 pointCount 也可」一句，契约**锁定三参** `StartPointCloudStream(int pointCount, double animationAmplitude, int randomSeed)`，不给实现者缩减自由度，避免契约与节点 `[NodeParameter]` 数量漂移。
- **Finding 8（NIT，验证命令 `RVS.sln`/`RVS.App.exe` 与真实工程名不一致）——已采纳**。第九节去掉 `RVS.App.exe`/`Sz3D.Presentation.WPF` 并存命名，统一落到真实工程 `src/Sz3D.Presentation.WPF` 的构建产物（`src/Sz3D.Presentation.WPF/bin/Debug/net10.0-windows/Sz3D.Presentation.WPF.exe`），`.sln` 名以仓库实际为准。

### Round 3 findings（本轮，依据 `design-review.json` / `design-review.md` round 3）

已复核工作区确无 HelixToolkit 相关痕迹（全仓 `HelixToolkit` 仅命中 readme/steering/spec 与本设计文档，无 `PackageReference`、无探针工程、无 `project.assets.json`/lock 条目），据此处理如下。

- **Finding 1（MEDIUM，第一节「已实测」断言无工作区佐证、核心每帧 API 被当作既成事实）——已采纳**。核实本仓确无任何可佐证「实测」的痕迹。(1) **第一节**标题由「（已实测）」改为「（预期，实现期坐实）」，新增「本节性质说明」明确所有兼容性断言均为**基于公开文档/NuGet 元数据的预期、尚未在本工作区实测**，并把「版本可编译 / SharpDX 加载 / 刷新硬约束」列为**实现期第九节步骤 1 的前置门槛（未过不得继续）**；逐条断言（`restore`/依赖清单/`build` 0 警告 0 错误/命名空间定位/XAML URI/原生 DLL 落地）一律改为「预期…（实现期坐实）」措辞；新增「回退条款」——3.1.2 实跑不通即回退同系列下一稳定版、重跑步骤 1、记录锁定版本，仍不通则上报阻断。(2) **第四节 4.2** 对 `UpdateVertices()` 由「从 Geometry3D 继承的公开方法」改为「**预期为**该方法…」，新增一条「API 存在性与刷新语义属外部包行为、本仓未验证、须第九节步骤 1 坐实」的说明，回退分支补充「若该方法**不存在**」的情形。(3) 概述技术栈段、第一节标题、落实核对第 1 条的「实测」字样同步改为「预期 / 实现期坐实」。已有回退分支与第九节「先小后大 + 刷新硬约束」保留，作为落地防御。
- **Finding 2（NIT，第十节「单帧生成」失败行「视实现而定」留白）——已采纳**。第十节错误处理表「单帧生成」行**钉死为「不单独 try 每帧」**：生成为纯数组运算、无 IO、不预期可恢复的单帧故障，任何生成异常直接落到「整循环 catch」记 `error` 后结束循环（与第八节 8.2 仅有整循环 `try/catch`、无逐帧 try 的描述一致），删除「`warning`（限频）视实现而定」留白。
- **Finding 3（NIT，3 缓冲环与 UI 侧独立缓冲拷贝的轻度冗余）——已采纳（作为可选优化提示）**。第八节 8.2 新增实现期说明：撕裂隔离的**正确性**已由「UI 侧独立缓冲 + 同步拷贝完成后才渲染」保证，故只要 UI 拷贝为同步完成，后台**允许退回双缓冲（A/B）省一组 ~108MB 常驻内存**，是否保留 3 环由实现者按目标机实测决定，二者对正确性等价；退回双缓冲不视为偏离设计。设计默认写 3 环作为保守余量。
- **Finding 4（NIT，`HasLiveCloud` 的「或」语义应在 XAML 写清、防误用 `MultiDataTrigger`）——已采纳**。第十一节改动项 9 **显式给出新增第二个 `DataTrigger` 的完整 XAML 片段**（两个并列 `DataTrigger`：A 绑定 `Editor.HasCloudOutput`、B 绑定 `Editor.HasLiveCloud`，`Value="True"`、`Setter Visibility=Collapsed`），并加「**严禁用 `MultiDataTrigger`**（AND 语义会破坏『或』）」的显式告警；第 2.4 节同步点明「用两个并列 `DataTrigger`、不得用 `MultiDataTrigger`，完整片段见改动项 9」。


---

## 十五、Round 3 评审残留项定案（编排者补入，设计循环外敲定）

设计循环因 3 轮用尽而中止，末轮判定仅余 1 MEDIUM + 2 NIT，均为文档一致性/实现期约束，已在此定案，实现时必须遵守：

- **MEDIUM（§5 与 §7 构造矛盾）——已改**：采纳方案 A。`LivePointCloudService` 构造函数**不含** renderer 形参，签名为 `LivePointCloudService(Action<bool> onStreamingChanged, Action<string,string> appendLog, 可选 marshal/loopFactory/nowMs)`；renderer（`Action<PointCloud>`）一律经 `SetRenderer` 后设，由 `MainWindow` 构造末尾经 `MainViewModel.AttachLiveCloudRenderer(UpdateLiveCloud)` 注入。§7 构造示例已去掉 `onLiveCloud:` 实参，与 §5 一致。

- **NIT 1（NodeParameterAttribute 同名歧义）——实现约束**：`Camera3DConnectNode.cs` 的 `[NodeParameter]` 必须解析到 `Sz3D.Core.Infrastructure.Contracts.NodeParameterAttribute`（与 `Camera2DConnectNode`/`Percipio3DCameraNode` 一致）。仓库另有 `Sz3D.Core.Operators` 下的同名 `NodeParameterAttribute`（`Basic/LoadNode.cs`），属性面板反射入口 `NodeEditorViewModel` 只识别 `Contracts` 版；若误 `using Sz3D.Core.Operators`，`PointCount`/`AnimationAmplitude`/`RandomSeed` 会被属性面板静默识别不到、参数不可编辑且不报错。**不得 `using Sz3D.Core.Operators`。**

- **NIT 2（PointCloudGeometryBuilder 逐点颜色防御）——实现约束**：`PointCloud.Count` 仅由 `X.Length` 决定，`R/G/B` 等长不是类型层不变量。`PointCloudGeometryBuilder` 同时服务老链路（`CloudOutput` 来自任意算子如 `LoadPointCloudNode`/`TcpCameraNode`，其 `R/G/B` 可能为 null 或长度 < Count）。规定：**仅当 `cloud.R`、`cloud.G`、`cloud.B` 均非 null 且长度均 ≥ `cloud.Count` 时**才走逐点 `Color4Collection`；否则回退 `PointGeometryModel3D.Color` 单色，并记一次 warning，**绝不逐点 `R[i]` 越界**。第十节校验表按此补一行。
