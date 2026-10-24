using Sz3D.Core.Infrastructure;
using Sz3D.Core.Infrastructure.Contracts;

namespace Sz3D.Plugins.Cameras.Local2D;

/// <summary>
/// 2D 相机连接节点——用 OpenCvSharp4 打开本地摄像头，实时视频显示到 2D 视图。
/// 节点自身不持有设备；运行时通过 <see cref="INodeExecutionContext.LiveFrameSink"/>
/// 委托 UI 侧服务启动一路可停止、不叠加的后台采集会话后立即返回，不阻塞整图执行。
/// </summary>
[NodeType(Category = "相机 SDK", Name = "2D 相机连接",
    Description = "连接本地摄像头，实时视频显示到 2D 视图（OpenCvSharp4）")]
public sealed class Camera2DConnectNode : NodeBase
{
    /// <summary>本地摄像头设备索引（默认 0 为系统默认摄像头）。</summary>
    [NodeParameter] public int CameraIndex { get; set; } = 0;

    public override IReadOnlyList<PortDescriptor> InputPorts  => [];
    public override IReadOnlyList<PortDescriptor> OutputPorts => [];

    /// <summary>
    /// 参数校验：摄像头索引须 &gt;= 0。
    /// 注意：当前执行引擎未调用 <see cref="Validate"/>，此方法仅用于契约与单元测试；
    /// 运行时校验由 <see cref="ExecuteAsync"/> 开头承担。
    /// </summary>
    public override ValidationResult Validate() =>
        CameraIndex >= 0 ? ValidationResult.Success : ValidationResult.Fail("摄像头索引非法（需 >= 0）");

    public override Task ExecuteAsync(INodeExecutionContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (CameraIndex < 0)
        {
            context.LogError("摄像头索引非法（需 >= 0）");
            return Task.CompletedTask;   // 不启动采集，优雅返回
        }

        if (context.LiveFrameSink is null)
        {
            context.LogWarning("当前环境不支持实时采集");
            return Task.CompletedTask;
        }

        // 启动即返回：设备打开与后台采集循环由 LiveFrameSink 实现方管理，不阻塞整图执行
        context.LiveFrameSink.StartCapture(CameraIndex);
        return Task.CompletedTask;
    }
}
