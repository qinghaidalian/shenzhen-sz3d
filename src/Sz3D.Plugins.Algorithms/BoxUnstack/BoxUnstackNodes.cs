using Sz3D.Core.Infrastructure;
using Sz3D.Core.Infrastructure.Contracts;
using Sz3D.Core.Infrastructure.Models;

namespace Sz3D.Plugins.Algorithms.BoxUnstack;

// ───────────────────────────────────────────────────────────────────────────
// 「拆垛」(Box Unstack) 分类下的占位算子（Phase 1）。
// 当前均为占位实现：记录日志并输出直通/默认值，不执行真实拆垛逻辑，
// 后续按各自算法补全。端口与参数先给出合理骨架。
// ───────────────────────────────────────────────────────────────────────────

/// <summary>调整箱子姿态——对检测到的箱子位姿做规整/修正（占位）。</summary>
[NodeType(Category = "拆垛", Name = "调整箱子姿态",
    Description = "对检测到的箱子位姿做规整/修正（占位实现，待接入姿态调整）")]
public sealed class AdjustBoxPoseNode : NodeBase
{
    public override IReadOnlyList<PortDescriptor> InputPorts  => [new("Poses", typeof(Pose[]), PortDirection.Input)];
    public override IReadOnlyList<PortDescriptor> OutputPorts => [new("Poses", typeof(Pose[]), PortDirection.Output)];

    public override Task ExecuteAsync(INodeExecutionContext ctx, CancellationToken ct)
    {
        // TODO(拆垛): 实现箱子姿态调整
        ctx.LogInfo("调整箱子姿态（占位）");
        ctx.SetOutput("Poses", ctx.GetInput<Pose[]>("Poses") ?? Array.Empty<Pose>());
        return Task.CompletedTask;
    }
}

/// <summary>建立背景——建立并扣除场景背景以突出垛型（占位）。</summary>
[NodeType(Category = "拆垛", Name = "建立背景",
    Description = "建立并扣除场景背景以突出垛型（占位实现，待接入背景建模）")]
public sealed class BuildBackgroundNode : NodeBase
{
    public override IReadOnlyList<PortDescriptor> InputPorts  => [new("Cloud", typeof(PointCloud), PortDirection.Input)];
    public override IReadOnlyList<PortDescriptor> OutputPorts => [new("Cloud", typeof(PointCloud), PortDirection.Output)];

    public override Task ExecuteAsync(INodeExecutionContext ctx, CancellationToken ct)
    {
        // TODO(拆垛): 实现背景建立
        ctx.LogInfo("建立背景（占位）");
        ctx.SetOutput("Cloud", ctx.GetInput<PointCloud>("Cloud"));
        return Task.CompletedTask;
    }
}

/// <summary>箱子排序生成器——生成拆垛抓取的箱子顺序（占位）。</summary>
[NodeType(Category = "拆垛", Name = "箱子排序生成器",
    Description = "生成拆垛抓取的箱子顺序（占位实现，待接入排序策略）")]
public sealed class BoxOrderGeneratorNode : NodeBase
{
    public override IReadOnlyList<PortDescriptor> InputPorts  => [new("Poses", typeof(Pose[]), PortDirection.Input)];
    public override IReadOnlyList<PortDescriptor> OutputPorts => [new("Poses", typeof(Pose[]), PortDirection.Output)];

    public override Task ExecuteAsync(INodeExecutionContext ctx, CancellationToken ct)
    {
        // TODO(拆垛): 实现箱子排序生成
        ctx.LogInfo("箱子排序生成器（占位）");
        ctx.SetOutput("Poses", ctx.GetInput<Pose[]>("Poses") ?? Array.Empty<Pose>());
        return Task.CompletedTask;
    }
}

/// <summary>检查箱子坐标——校验箱子坐标是否在有效工作范围内（占位）。</summary>
[NodeType(Category = "拆垛", Name = "检查箱子坐标",
    Description = "校验箱子坐标是否在有效工作范围内（占位实现，待接入校验规则）")]
public sealed class CheckBoxCoordinateNode : NodeBase
{
    public override IReadOnlyList<PortDescriptor> InputPorts  => [new("Poses", typeof(Pose[]), PortDirection.Input)];
    public override IReadOnlyList<PortDescriptor> OutputPorts => [new("Valid", typeof(bool), PortDirection.Output)];

    public override Task ExecuteAsync(INodeExecutionContext ctx, CancellationToken ct)
    {
        // TODO(拆垛): 实现箱子坐标检查
        ctx.LogInfo("检查箱子坐标（占位）");
        ctx.SetOutput("Valid", true);
        return Task.CompletedTask;
    }
}

/// <summary>筛选箱子——按尺寸/位置等条件筛选目标箱子（占位）。</summary>
[NodeType(Category = "拆垛", Name = "筛选箱子",
    Description = "按尺寸/位置等条件筛选目标箱子（占位实现，待接入筛选规则）")]
public sealed class FilterBoxNode : NodeBase
{
    public override IReadOnlyList<PortDescriptor> InputPorts  => [new("Poses", typeof(Pose[]), PortDirection.Input)];
    public override IReadOnlyList<PortDescriptor> OutputPorts => [new("Poses", typeof(Pose[]), PortDirection.Output)];

    public override Task ExecuteAsync(INodeExecutionContext ctx, CancellationToken ct)
    {
        // TODO(拆垛): 实现箱子筛选
        ctx.LogInfo("筛选箱子（占位）");
        ctx.SetOutput("Poses", ctx.GetInput<Pose[]>("Poses") ?? Array.Empty<Pose>());
        return Task.CompletedTask;
    }
}

/// <summary>标注箱子——在点云/图像上标注识别出的箱子（占位）。</summary>
[NodeType(Category = "拆垛", Name = "标注箱子",
    Description = "在点云/图像上标注识别出的箱子（占位实现，待接入标注渲染）")]
public sealed class AnnotateBoxNode : NodeBase
{
    public override IReadOnlyList<PortDescriptor> InputPorts  => [new("Cloud", typeof(PointCloud), PortDirection.Input)];
    public override IReadOnlyList<PortDescriptor> OutputPorts => [new("Cloud", typeof(PointCloud), PortDirection.Output)];

    public override Task ExecuteAsync(INodeExecutionContext ctx, CancellationToken ct)
    {
        // TODO(拆垛): 实现箱子标注
        ctx.LogInfo("标注箱子（占位）");
        ctx.SetOutput("Cloud", ctx.GetInput<PointCloud>("Cloud"));
        return Task.CompletedTask;
    }
}

/// <summary>动态检测——对实时点云做动态箱体检测（占位）。</summary>
[NodeType(Category = "拆垛", Name = "动态检测",
    Description = "对实时点云做动态箱体检测（占位实现，待接入检测算法）")]
public sealed class DynamicDetectNode : NodeBase
{
    public override IReadOnlyList<PortDescriptor> InputPorts  => [new("Cloud", typeof(PointCloud), PortDirection.Input)];
    public override IReadOnlyList<PortDescriptor> OutputPorts => [new("Poses", typeof(Pose[]), PortDirection.Output)];

    public override Task ExecuteAsync(INodeExecutionContext ctx, CancellationToken ct)
    {
        // TODO(拆垛): 实现动态检测
        ctx.LogInfo("动态检测（占位）");
        ctx.SetOutput("Poses", Array.Empty<Pose>());
        return Task.CompletedTask;
    }
}

/// <summary>测量包裹——测量包裹/箱子的尺寸（长宽高）（占位）。</summary>
[NodeType(Category = "拆垛", Name = "测量包裹",
    Description = "测量包裹/箱子的尺寸（占位实现，待接入尺寸测量）")]
public sealed class MeasurePackageNode : NodeBase
{
    public override IReadOnlyList<PortDescriptor> InputPorts  => [new("Cloud", typeof(PointCloud), PortDirection.Input)];
    public override IReadOnlyList<PortDescriptor> OutputPorts => [new("Size", typeof(double[]), PortDirection.Output)];

    public override Task ExecuteAsync(INodeExecutionContext ctx, CancellationToken ct)
    {
        // TODO(拆垛): 实现包裹测量
        ctx.LogInfo("测量包裹（占位）");
        ctx.SetOutput("Size", new double[3]);
        return Task.CompletedTask;
    }
}

/// <summary>箱子排序——对已识别箱子按抓取优先级排序（占位）。</summary>
[NodeType(Category = "拆垛", Name = "箱子排序",
    Description = "对已识别箱子按抓取优先级排序（占位实现，待接入排序策略）")]
public sealed class SortBoxNode : NodeBase
{
    public override IReadOnlyList<PortDescriptor> InputPorts  => [new("Poses", typeof(Pose[]), PortDirection.Input)];
    public override IReadOnlyList<PortDescriptor> OutputPorts => [new("Poses", typeof(Pose[]), PortDirection.Output)];

    public override Task ExecuteAsync(INodeExecutionContext ctx, CancellationToken ct)
    {
        // TODO(拆垛): 实现箱子排序
        ctx.LogInfo("箱子排序（占位）");
        ctx.SetOutput("Poses", ctx.GetInput<Pose[]>("Poses") ?? Array.Empty<Pose>());
        return Task.CompletedTask;
    }
}
