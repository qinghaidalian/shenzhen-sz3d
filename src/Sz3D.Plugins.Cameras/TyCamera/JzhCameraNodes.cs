using Sz3D.Core.Infrastructure;
using Sz3D.Core.Infrastructure.Contracts;
using Sz3D.Core.Infrastructure.Models;

namespace Sz3D.Plugins.Cameras.TyCamera;

// ───────────────────────────────────────────────────────────────────────────
// 「JZH相机算子」(TyCamera) 分类下的占位算子（Phase 1）。
// 当前均为占位实现：记录日志并输出直通/默认值，不调用真实相机 SDK，
// 后续按 camport3 / JZH SDK 补全。端口与参数先给出合理骨架。
// ───────────────────────────────────────────────────────────────────────────

/// <summary>JZH 相机采集器——枚举/连接 JZH 相机并采集一帧点云/图像（占位）。</summary>
[NodeType(Category = "JZH相机算子", Name = "JZH相机采集器",
    Description = "枚举/连接 JZH 相机并采集一帧点云/图像（占位实现，待接入 JZH SDK）")]
public sealed class JzhCameraCaptureNode : NodeBase
{
    /// <summary>设备序列号（为空时取第一台可用设备）。</summary>
    [NodeParameter] public string DeviceSerial { get; set; } = "";

    public override IReadOnlyList<PortDescriptor> InputPorts  => [];
    public override IReadOnlyList<PortDescriptor> OutputPorts => [new("Cloud", typeof(PointCloud), PortDirection.Output), new("Image", typeof(byte[]), PortDirection.Output)];

    public override Task ExecuteAsync(INodeExecutionContext ctx, CancellationToken ct)
    {
        // TODO(JZH相机): 接入 JZH 相机采集 SDK
        ctx.LogInfo($"JZH相机采集器（占位）：设备={DeviceSerial}");
        ctx.SetOutput("Cloud", new PointCloud());
        ctx.SetOutput("Image", Array.Empty<byte>());
        return Task.CompletedTask;
    }
}

/// <summary>JZH 相机帧数据保存——将采集到的帧数据保存到磁盘（占位）。</summary>
[NodeType(Category = "JZH相机算子", Name = "JZH相机帧数据保存",
    Description = "将采集到的帧数据保存到磁盘（占位实现，待接入帧保存逻辑）")]
public sealed class JzhCameraFrameSaveNode : NodeBase
{
    /// <summary>保存目录。</summary>
    [NodeParameter] public string OutputDirectory { get; set; } = "";

    public override IReadOnlyList<PortDescriptor> InputPorts  => [new("Cloud", typeof(PointCloud), PortDirection.Input)];
    public override IReadOnlyList<PortDescriptor> OutputPorts => [new("Path", typeof(string), PortDirection.Output)];

    public override Task ExecuteAsync(INodeExecutionContext ctx, CancellationToken ct)
    {
        // TODO(JZH相机): 实现帧数据保存
        ctx.LogInfo($"JZH相机帧数据保存（占位）：目录={OutputDirectory}");
        ctx.SetOutput("Path", OutputDirectory);
        return Task.CompletedTask;
    }
}

/// <summary>JZH 图像预处理——对采集图像做预处理（去噪/校正等）（占位）。</summary>
[NodeType(Category = "JZH相机算子", Name = "JZH图像预处理",
    Description = "对采集图像做预处理（去噪/校正等）（占位实现，待接入预处理算法）")]
public sealed class JzhImagePreprocessNode : NodeBase
{
    public override IReadOnlyList<PortDescriptor> InputPorts  => [new("Image", typeof(byte[]), PortDirection.Input)];
    public override IReadOnlyList<PortDescriptor> OutputPorts => [new("Image", typeof(byte[]), PortDirection.Output)];

    public override Task ExecuteAsync(INodeExecutionContext ctx, CancellationToken ct)
    {
        // TODO(JZH相机): 实现图像预处理
        ctx.LogInfo("JZH图像预处理（占位）");
        ctx.SetOutput("Image", ctx.GetInput<byte[]>("Image"));
        return Task.CompletedTask;
    }
}

/// <summary>JZH 相机 ROI 切割——按感兴趣区域裁剪采集数据（占位）。</summary>
[NodeType(Category = "JZH相机算子", Name = "JZH相机ROI切割",
    Description = "按感兴趣区域裁剪采集数据（占位实现，待接入 ROI 裁剪）")]
public sealed class JzhCameraRoiCropNode : NodeBase
{
    public override IReadOnlyList<PortDescriptor> InputPorts  => [new("Image", typeof(byte[]), PortDirection.Input)];
    public override IReadOnlyList<PortDescriptor> OutputPorts => [new("Image", typeof(byte[]), PortDirection.Output)];

    public override Task ExecuteAsync(INodeExecutionContext ctx, CancellationToken ct)
    {
        // TODO(JZH相机): 实现 ROI 切割
        ctx.LogInfo("JZH相机ROI切割（占位）");
        ctx.SetOutput("Image", ctx.GetInput<byte[]>("Image"));
        return Task.CompletedTask;
    }
}

/// <summary>设置相机特性——向相机下发 SetFeature 参数设置（占位）。</summary>
[NodeType(Category = "JZH相机算子", Name = "TySetFeature",
    Description = "向相机下发 SetFeature 参数设置（占位实现，待接入 JZH SDK）")]
public sealed class TySetFeatureNode : NodeBase
{
    /// <summary>特性名称。</summary>
    [NodeParameter] public string FeatureName { get; set; } = "";

    /// <summary>特性值。</summary>
    [NodeParameter] public string FeatureValue { get; set; } = "";

    public override IReadOnlyList<PortDescriptor> InputPorts  => [];
    public override IReadOnlyList<PortDescriptor> OutputPorts => [new("Done", typeof(bool), PortDirection.Output)];

    public override Task ExecuteAsync(INodeExecutionContext ctx, CancellationToken ct)
    {
        // TODO(JZH相机): 实现 SetFeature
        ctx.LogInfo($"TySetFeature（占位）：{FeatureName}={FeatureValue}");
        ctx.SetOutput("Done", true);
        return Task.CompletedTask;
    }
}
