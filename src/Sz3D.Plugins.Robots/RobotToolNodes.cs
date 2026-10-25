using Sz3D.Core.Infrastructure;
using Sz3D.Core.Infrastructure.Contracts;
using Sz3D.Core.Infrastructure.Models;

namespace Sz3D.Plugins.Robots;

// ───────────────────────────────────────────────────────────────────────────
// 「机器人接口」分类下的占位算子（Phase 1）。
// 当前均为占位实现：记录日志并输出默认/直通值，不执行真实机器人逻辑，
// 后续按各自协议/工具链补全。端口与参数先给出合理骨架。
// ───────────────────────────────────────────────────────────────────────────

/// <summary>机器人文件生成工具——按模板与参数生成机器人程序/配置文件（占位）。</summary>
[NodeType(Category = "机器人接口", Name = "机器人文件生成工具",
    Description = "按模板与参数生成机器人程序/配置文件（占位实现，待接入具体文件格式）")]
public sealed class RobotFileGeneratorNode : NodeBase
{
    /// <summary>输出文件路径。</summary>
    [NodeParameter] public string OutputPath { get; set; } = "";

    /// <summary>生成所用模板名称。</summary>
    [NodeParameter] public string TemplateName { get; set; } = "default";

    public override IReadOnlyList<PortDescriptor> InputPorts =>
    [
        new("Poses", typeof(Pose[]), PortDirection.Input)
    ];
    public override IReadOnlyList<PortDescriptor> OutputPorts =>
    [
        new("FilePath", typeof(string), PortDirection.Output)
    ];

    public override Task ExecuteAsync(INodeExecutionContext ctx, CancellationToken ct)
    {
        // TODO(机器人接口): 按 TemplateName 生成机器人文件并写入 OutputPath
        ctx.LogInfo($"机器人文件生成工具（占位）：模板={TemplateName}，输出路径={OutputPath}");
        ctx.SetOutput("FilePath", OutputPath);
        return Task.CompletedTask;
    }
}

/// <summary>机器人运动控制工具——向机器人下发运动指令并返回关节状态（占位）。</summary>
[NodeType(Category = "机器人接口", Name = "机器人运动控制工具",
    Description = "向机器人下发运动指令并返回关节状态（占位实现，待接入运动控制协议）")]
public sealed class RobotMotionControlNode : NodeBase
{
    /// <summary>运动速度百分比（0-100）。</summary>
    [NodeParameter] public int SpeedPercent { get; set; } = 50;

    /// <summary>运动类型（如 MoveJ / MoveL）。</summary>
    [NodeParameter] public string MotionType { get; set; } = "MoveJ";

    public override IReadOnlyList<PortDescriptor> InputPorts =>
    [
        new("TargetPose", typeof(Pose), PortDirection.Input)
    ];
    public override IReadOnlyList<PortDescriptor> OutputPorts =>
    [
        new("JointState", typeof(float[]), PortDirection.Output)
    ];

    public override Task ExecuteAsync(INodeExecutionContext ctx, CancellationToken ct)
    {
        // TODO(机器人接口): 按 MotionType / SpeedPercent 下发运动指令并读取关节状态
        ctx.LogInfo($"机器人运动控制工具（占位）：类型={MotionType}，速度={SpeedPercent}%");
        ctx.SetOutput("JointState", new float[6]);
        return Task.CompletedTask;
    }
}

/// <summary>机器人操作工具——执行夹取/放置等末端操作（占位）。</summary>
[NodeType(Category = "机器人接口", Name = "机器人操作工具",
    Description = "执行夹取/放置等末端执行器操作（占位实现，待接入末端执行器控制）")]
public sealed class RobotOperationNode : NodeBase
{
    /// <summary>操作指令（如 Grip / Release）。</summary>
    [NodeParameter] public string Operation { get; set; } = "Grip";

    public override IReadOnlyList<PortDescriptor> InputPorts =>
    [
        new("Trigger", typeof(bool), PortDirection.Input)
    ];
    public override IReadOnlyList<PortDescriptor> OutputPorts =>
    [
        new("Done", typeof(bool), PortDirection.Output)
    ];

    public override Task ExecuteAsync(INodeExecutionContext ctx, CancellationToken ct)
    {
        // TODO(机器人接口): 执行 Operation 指定的末端执行器操作
        ctx.LogInfo($"机器人操作工具（占位）：操作={Operation}");
        ctx.SetOutput("Done", true);
        return Task.CompletedTask;
    }
}

/// <summary>关节值比例转换——对关节数组按比例系数与偏移做线性换算（占位）。</summary>
[NodeType(Category = "机器人接口", Name = "关节值比例转换",
    Description = "对关节数组按比例系数与偏移做线性换算（占位实现，待接入实际换算规则）")]
public sealed class JointScaleConvertNode : NodeBase
{
    /// <summary>比例系数。</summary>
    [NodeParameter] public double Scale { get; set; } = 1.0;

    /// <summary>偏移量。</summary>
    [NodeParameter] public double Offset { get; set; } = 0.0;

    public override IReadOnlyList<PortDescriptor> InputPorts =>
    [
        new("Joints", typeof(float[]), PortDirection.Input)
    ];
    public override IReadOnlyList<PortDescriptor> OutputPorts =>
    [
        new("Joints", typeof(float[]), PortDirection.Output)
    ];

    public override Task ExecuteAsync(INodeExecutionContext ctx, CancellationToken ct)
    {
        // TODO(机器人接口): 按 Scale / Offset 对关节值做线性换算
        ctx.LogInfo($"关节值比例转换（占位）：系数={Scale}，偏移={Offset}");
        ctx.SetOutput("Joints", ctx.GetInput<float[]>("Joints") ?? new float[6]);
        return Task.CompletedTask;
    }
}
