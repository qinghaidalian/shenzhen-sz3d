using Sz3D.Core.Infrastructure;
using Sz3D.Core.Infrastructure.Contracts;
using Sz3D.Core.Infrastructure.Models;

namespace Sz3D.Plugins.Algorithms.Matching;

// ───────────────────────────────────────────────────────────────────────────
// 「点云模板匹配」(ICP) 分类下的占位算子（Phase 1）。
// 当前均为占位实现：记录日志并输出直通/默认值，不执行真实匹配逻辑，
// 后续按各自算法补全。端口与参数先给出合理骨架。
// 其中 Percipio3DMatching* 系列对应 Percipio SDK 的匹配算法变体。
// ───────────────────────────────────────────────────────────────────────────

/// <summary>创建匹配模型——从样本点云构建用于匹配的模板模型（占位）。</summary>
[NodeType(Category = "点云模板匹配", Name = "创建匹配模型",
    Description = "从样本点云构建用于匹配的模板模型（占位实现，待接入建模算法）")]
public sealed class CreateMatchingModelNode : NodeBase
{
    public override IReadOnlyList<PortDescriptor> InputPorts  => [new("Cloud", typeof(PointCloud), PortDirection.Input)];
    public override IReadOnlyList<PortDescriptor> OutputPorts => [new("Model", typeof(PointCloud), PortDirection.Output)];

    public override Task ExecuteAsync(INodeExecutionContext ctx, CancellationToken ct)
    {
        // TODO(点云模板匹配): 实现匹配模型创建
        ctx.LogInfo("创建匹配模型（占位）");
        ctx.SetOutput("Model", ctx.GetInput<PointCloud>("Cloud"));
        return Task.CompletedTask;
    }
}

/// <summary>提取轮廓——从点云/模型中提取特征轮廓（占位）。</summary>
[NodeType(Category = "点云模板匹配", Name = "提取轮廓",
    Description = "从点云/模型中提取特征轮廓（占位实现，待接入轮廓提取算法）")]
public sealed class ExtractContourNode : NodeBase
{
    public override IReadOnlyList<PortDescriptor> InputPorts  => [new("Cloud", typeof(PointCloud), PortDirection.Input)];
    public override IReadOnlyList<PortDescriptor> OutputPorts => [new("Cloud", typeof(PointCloud), PortDirection.Output)];

    public override Task ExecuteAsync(INodeExecutionContext ctx, CancellationToken ct)
    {
        // TODO(点云模板匹配): 实现轮廓提取
        ctx.LogInfo("提取轮廓（占位）");
        ctx.SetOutput("Cloud", ctx.GetInput<PointCloud>("Cloud"));
        return Task.CompletedTask;
    }
}

/// <summary>查找模型——在场景点云中查找并定位已建模板（占位）。</summary>
[NodeType(Category = "点云模板匹配", Name = "查找模型",
    Description = "在场景点云中查找并定位已建模板（占位实现，待接入匹配搜索）")]
public sealed class FindModelNode : NodeBase
{
    public override IReadOnlyList<PortDescriptor> InputPorts  => [new("Scene", typeof(PointCloud), PortDirection.Input), new("Model", typeof(PointCloud), PortDirection.Input)];
    public override IReadOnlyList<PortDescriptor> OutputPorts => [new("Pose", typeof(Pose), PortDirection.Output)];

    public override Task ExecuteAsync(INodeExecutionContext ctx, CancellationToken ct)
    {
        // TODO(点云模板匹配): 实现模型查找
        ctx.LogInfo("查找模型（占位）");
        ctx.SetOutput("Pose", default(Pose));
        return Task.CompletedTask;
    }
}

/// <summary>ICP算法——迭代最近点精配准（占位）。</summary>
[NodeType(Category = "点云模板匹配", Name = "ICP算法",
    Description = "迭代最近点（ICP）精配准（占位实现，待接入 ICP 算法）")]
public sealed class IcpAlgorithmNode : NodeBase
{
    public override IReadOnlyList<PortDescriptor> InputPorts  => [new("Source", typeof(PointCloud), PortDirection.Input), new("Target", typeof(PointCloud), PortDirection.Input)];
    public override IReadOnlyList<PortDescriptor> OutputPorts => [new("Aligned", typeof(PointCloud), PortDirection.Output)];

    public override Task ExecuteAsync(INodeExecutionContext ctx, CancellationToken ct)
    {
        // TODO(点云模板匹配): 实现 ICP 算法
        ctx.LogInfo("ICP算法（占位）");
        ctx.SetOutput("Aligned", ctx.GetInput<PointCloud>("Source"));
        return Task.CompletedTask;
    }
}

/// <summary>匹配3D——3D 点云模板匹配（占位）。</summary>
[NodeType(Category = "点云模板匹配", Name = "匹配3D",
    Description = "3D 点云模板匹配（占位实现，待接入 3D 匹配算法）")]
public sealed class Match3DNode : NodeBase
{
    public override IReadOnlyList<PortDescriptor> InputPorts  => [new("Scene", typeof(PointCloud), PortDirection.Input), new("Model", typeof(PointCloud), PortDirection.Input)];
    public override IReadOnlyList<PortDescriptor> OutputPorts => [new("Poses", typeof(Pose[]), PortDirection.Output)];

    public override Task ExecuteAsync(INodeExecutionContext ctx, CancellationToken ct)
    {
        // TODO(点云模板匹配): 实现 3D 匹配
        ctx.LogInfo("匹配3D（占位）");
        ctx.SetOutput("Poses", Array.Empty<Pose>());
        return Task.CompletedTask;
    }
}

/// <summary>Percipio 3D 匹配——Percipio SDK 3D 匹配（占位）。</summary>
[NodeType(Category = "点云模板匹配", Name = "Percipio3DMatching",
    Description = "Percipio SDK 3D 匹配（占位实现，待接入 Percipio 匹配 SDK）")]
public sealed class Percipio3DMatchingNode : NodeBase
{
    public override IReadOnlyList<PortDescriptor> InputPorts  => [new("Scene", typeof(PointCloud), PortDirection.Input), new("Model", typeof(PointCloud), PortDirection.Input)];
    public override IReadOnlyList<PortDescriptor> OutputPorts => [new("Poses", typeof(Pose[]), PortDirection.Output)];

    public override Task ExecuteAsync(INodeExecutionContext ctx, CancellationToken ct)
    {
        // TODO(点云模板匹配): 接入 Percipio 3D 匹配 SDK
        ctx.LogInfo("Percipio3DMatching（占位）");
        ctx.SetOutput("Poses", Array.Empty<Pose>());
        return Task.CompletedTask;
    }
}

/// <summary>Percipio 3D 粗匹配——Percipio SDK 3D 粗匹配（占位）。</summary>
[NodeType(Category = "点云模板匹配", Name = "Percipio3DMatchingCoarse",
    Description = "Percipio SDK 3D 粗匹配（占位实现，待接入 Percipio 匹配 SDK）")]
public sealed class Percipio3DMatchingCoarseNode : NodeBase
{
    public override IReadOnlyList<PortDescriptor> InputPorts  => [new("Scene", typeof(PointCloud), PortDirection.Input), new("Model", typeof(PointCloud), PortDirection.Input)];
    public override IReadOnlyList<PortDescriptor> OutputPorts => [new("Poses", typeof(Pose[]), PortDirection.Output)];

    public override Task ExecuteAsync(INodeExecutionContext ctx, CancellationToken ct)
    {
        // TODO(点云模板匹配): 接入 Percipio 3D 粗匹配 SDK
        ctx.LogInfo("Percipio3DMatchingCoarse（占位）");
        ctx.SetOutput("Poses", Array.Empty<Pose>());
        return Task.CompletedTask;
    }
}

/// <summary>Percipio 3D GMM 匹配——Percipio SDK 基于 GMM 的 3D 匹配（占位）。</summary>
[NodeType(Category = "点云模板匹配", Name = "Percipio3DMatchingGmm",
    Description = "Percipio SDK 基于 GMM 的 3D 匹配（占位实现，待接入 Percipio 匹配 SDK）")]
public sealed class Percipio3DMatchingGmmNode : NodeBase
{
    public override IReadOnlyList<PortDescriptor> InputPorts  => [new("Scene", typeof(PointCloud), PortDirection.Input), new("Model", typeof(PointCloud), PortDirection.Input)];
    public override IReadOnlyList<PortDescriptor> OutputPorts => [new("Poses", typeof(Pose[]), PortDirection.Output)];

    public override Task ExecuteAsync(INodeExecutionContext ctx, CancellationToken ct)
    {
        // TODO(点云模板匹配): 接入 Percipio 3D GMM 匹配 SDK
        ctx.LogInfo("Percipio3DMatchingGmm（占位）");
        ctx.SetOutput("Poses", Array.Empty<Pose>());
        return Task.CompletedTask;
    }
}

/// <summary>Percipio 3D GMM 精匹配——Percipio SDK 基于 GMM 的 3D 精匹配（占位）。</summary>
[NodeType(Category = "点云模板匹配", Name = "Percipio3DMatchingGmmFine",
    Description = "Percipio SDK 基于 GMM 的 3D 精匹配（占位实现，待接入 Percipio 匹配 SDK）")]
public sealed class Percipio3DMatchingGmmFineNode : NodeBase
{
    public override IReadOnlyList<PortDescriptor> InputPorts  => [new("Scene", typeof(PointCloud), PortDirection.Input), new("Model", typeof(PointCloud), PortDirection.Input)];
    public override IReadOnlyList<PortDescriptor> OutputPorts => [new("Poses", typeof(Pose[]), PortDirection.Output)];

    public override Task ExecuteAsync(INodeExecutionContext ctx, CancellationToken ct)
    {
        // TODO(点云模板匹配): 接入 Percipio 3D GMM 精匹配 SDK
        ctx.LogInfo("Percipio3DMatchingGmmFine（占位）");
        ctx.SetOutput("Poses", Array.Empty<Pose>());
        return Task.CompletedTask;
    }
}
