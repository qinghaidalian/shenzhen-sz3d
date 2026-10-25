using Sz3D.Core.Infrastructure;
using Sz3D.Core.Infrastructure.Contracts;
using Sz3D.Core.Infrastructure.Models;

namespace Sz3D.Plugins.Algorithms.Surface;

// ───────────────────────────────────────────────────────────────────────────
// 「多边形表面」(Surface) 分类下的占位算子（Phase 1）。
// 当前均为占位实现：记录日志并输出直通/默认值，不执行真实表面处理逻辑，
// 后续按各自算法补全。端口与参数先给出合理骨架。
// ───────────────────────────────────────────────────────────────────────────

/// <summary>元素转多边形——将几何元素转换为多边形网格表示（占位）。</summary>
[NodeType(Category = "多边形表面", Name = "元素转多边形",
    Description = "将几何元素转换为多边形网格表示（占位实现，待接入网格化算法）")]
public sealed class ElementToPolygonNode : NodeBase
{
    public override IReadOnlyList<PortDescriptor> InputPorts  => [new("Cloud", typeof(PointCloud), PortDirection.Input)];
    public override IReadOnlyList<PortDescriptor> OutputPorts => [new("Cloud", typeof(PointCloud), PortDirection.Output)];

    public override Task ExecuteAsync(INodeExecutionContext ctx, CancellationToken ct)
    {
        // TODO(多边形表面): 实现元素转多边形
        ctx.LogInfo("元素转多边形（占位）");
        ctx.SetOutput("Cloud", ctx.GetInput<PointCloud>("Cloud"));
        return Task.CompletedTask;
    }
}

/// <summary>表面网格点采样——在多边形网格表面上均匀采样点集（占位）。</summary>
[NodeType(Category = "多边形表面", Name = "表面网格点采样",
    Description = "在多边形网格表面上均匀采样点集（占位实现，待接入表面采样算法）")]
public sealed class SurfaceMeshSampleNode : NodeBase
{
    public override IReadOnlyList<PortDescriptor> InputPorts  => [new("Cloud", typeof(PointCloud), PortDirection.Input)];
    public override IReadOnlyList<PortDescriptor> OutputPorts => [new("Cloud", typeof(PointCloud), PortDirection.Output)];

    public override Task ExecuteAsync(INodeExecutionContext ctx, CancellationToken ct)
    {
        // TODO(多边形表面): 实现表面网格点采样
        ctx.LogInfo("表面网格点采样（占位）");
        ctx.SetOutput("Cloud", ctx.GetInput<PointCloud>("Cloud"));
        return Task.CompletedTask;
    }
}

/// <summary>多边形渲染点云——将多边形网格渲染/转换为点云（占位）。</summary>
[NodeType(Category = "多边形表面", Name = "多边形渲染点云",
    Description = "将多边形网格渲染/转换为点云（占位实现，待接入渲染算法）")]
public sealed class PolygonRenderToCloudNode : NodeBase
{
    public override IReadOnlyList<PortDescriptor> InputPorts  => [new("Cloud", typeof(PointCloud), PortDirection.Input)];
    public override IReadOnlyList<PortDescriptor> OutputPorts => [new("Cloud", typeof(PointCloud), PortDirection.Output)];

    public override Task ExecuteAsync(INodeExecutionContext ctx, CancellationToken ct)
    {
        // TODO(多边形表面): 实现多边形渲染点云
        ctx.LogInfo("多边形渲染点云（占位）");
        ctx.SetOutput("Cloud", ctx.GetInput<PointCloud>("Cloud"));
        return Task.CompletedTask;
    }
}

/// <summary>多边形处理工具——对多边形网格做裁剪/简化/修复等处理（占位）。</summary>
[NodeType(Category = "多边形表面", Name = "多边形处理工具",
    Description = "对多边形网格做裁剪/简化/修复等处理（占位实现，待接入网格处理）")]
public sealed class PolygonProcessToolNode : NodeBase
{
    public override IReadOnlyList<PortDescriptor> InputPorts  => [new("Cloud", typeof(PointCloud), PortDirection.Input)];
    public override IReadOnlyList<PortDescriptor> OutputPorts => [new("Cloud", typeof(PointCloud), PortDirection.Output)];

    public override Task ExecuteAsync(INodeExecutionContext ctx, CancellationToken ct)
    {
        // TODO(多边形表面): 实现多边形处理
        ctx.LogInfo("多边形处理工具（占位）");
        ctx.SetOutput("Cloud", ctx.GetInput<PointCloud>("Cloud"));
        return Task.CompletedTask;
    }
}
