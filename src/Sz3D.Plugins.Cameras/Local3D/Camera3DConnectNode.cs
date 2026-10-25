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

    /// <summary>
    /// 参数校验：点数须 &gt; 0。
    /// 注意：当前执行引擎未调用 <see cref="Validate"/>，此方法仅用于契约与单元测试；
    /// 运行时校验由 <see cref="ExecuteAsync"/> 开头承担。
    /// </summary>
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
