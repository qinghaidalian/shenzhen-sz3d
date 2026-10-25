using Sz3D.Core.Infrastructure;
using Sz3D.Core.Infrastructure.Contracts;
using Sz3D.Core.Infrastructure.Models;

namespace Sz3D.Plugins.Algorithms.MotionPlanning;

// ───────────────────────────────────────────────────────────────────────────
// 「运动规划」(Motion Planning) 分类下的占位算子（Phase 1）。
// 当前均为占位实现：记录日志并输出直通/默认值，不执行真实运动规划逻辑，
// 后续按各自算法补全。端口与参数先给出合理骨架。
// ───────────────────────────────────────────────────────────────────────────

/// <summary>障碍物操控——管理场景中的碰撞避让障碍物（占位）。</summary>
[NodeType(Category = "运动规划", Name = "障碍物操控",
    Description = "管理场景中的碰撞避让障碍物（占位实现，待接入碰撞场景）")]
public sealed class ObstacleControlNode : NodeBase
{
    public override IReadOnlyList<PortDescriptor> InputPorts  => [new("Cloud", typeof(PointCloud), PortDirection.Input)];
    public override IReadOnlyList<PortDescriptor> OutputPorts => [new("Cloud", typeof(PointCloud), PortDirection.Output)];

    public override Task ExecuteAsync(INodeExecutionContext ctx, CancellationToken ct)
    {
        // TODO(运动规划): 实现障碍物操控
        ctx.LogInfo("障碍物操控（占位）");
        ctx.SetOutput("Cloud", ctx.GetInput<PointCloud>("Cloud"));
        return Task.CompletedTask;
    }
}

/// <summary>创建料框——定义抓取作业中的料框（容器）几何（占位）。</summary>
[NodeType(Category = "运动规划", Name = "创建料框",
    Description = "定义抓取作业中的料框（容器）几何（占位实现，待接入料框建模）")]
public sealed class CreateBinNode : NodeBase
{
    public override IReadOnlyList<PortDescriptor> InputPorts  => [new("Cloud", typeof(PointCloud), PortDirection.Input)];
    public override IReadOnlyList<PortDescriptor> OutputPorts => [new("Cloud", typeof(PointCloud), PortDirection.Output)];

    public override Task ExecuteAsync(INodeExecutionContext ctx, CancellationToken ct)
    {
        // TODO(运动规划): 实现料框创建
        ctx.LogInfo("创建料框（占位）");
        ctx.SetOutput("Cloud", ctx.GetInput<PointCloud>("Cloud"));
        return Task.CompletedTask;
    }
}

/// <summary>可抓物操控——管理可抓取目标物的集合与状态（占位）。</summary>
[NodeType(Category = "运动规划", Name = "可抓物操控",
    Description = "管理可抓取目标物的集合与状态（占位实现，待接入目标物管理）")]
public sealed class GraspableObjectControlNode : NodeBase
{
    public override IReadOnlyList<PortDescriptor> InputPorts  => [new("Poses", typeof(Pose[]), PortDirection.Input)];
    public override IReadOnlyList<PortDescriptor> OutputPorts => [new("Poses", typeof(Pose[]), PortDirection.Output)];

    public override Task ExecuteAsync(INodeExecutionContext ctx, CancellationToken ct)
    {
        // TODO(运动规划): 实现可抓物操控
        ctx.LogInfo("可抓物操控（占位）");
        ctx.SetOutput("Poses", ctx.GetInput<Pose[]>("Poses") ?? Array.Empty<Pose>());
        return Task.CompletedTask;
    }
}

/// <summary>抓取机器人——规划并下发抓取动作到机器人（占位）。</summary>
[NodeType(Category = "运动规划", Name = "抓取机器人",
    Description = "规划并下发抓取动作到机器人（占位实现，待接入抓取规划与机器人接口）")]
public sealed class GraspRobotNode : NodeBase
{
    public override IReadOnlyList<PortDescriptor> InputPorts  => [new("TargetPose", typeof(Pose), PortDirection.Input)];
    public override IReadOnlyList<PortDescriptor> OutputPorts => [new("Done", typeof(bool), PortDirection.Output)];

    public override Task ExecuteAsync(INodeExecutionContext ctx, CancellationToken ct)
    {
        // TODO(运动规划): 实现抓取机器人规划与下发
        ctx.LogInfo("抓取机器人（占位）");
        ctx.SetOutput("Done", true);
        return Task.CompletedTask;
    }
}
