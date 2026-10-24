namespace Sz3D.Core.Infrastructure.Contracts;

/// <summary>
/// 实时帧接收器——由 UI 侧实现，供需要持续推帧的采集节点（如「2D 相机连接」）使用。
/// </summary>
public interface ILiveFrameSink
{
    /// <summary>
    /// 启动一路实时采集会话。实现方负责打开设备、在后台循环抓帧，
    /// 并保证「重复调用先停旧会话再开新会话」（同一时刻仅一路）。
    /// 调用后应尽快返回，不得阻塞调用线程。采集过程的日志由实现方（UI 侧服务）
    /// 自行产出并封送到 UI 线程，节点无须传入 logger。
    /// </summary>
    /// <param name="cameraIndex">本地摄像头设备索引（默认 0 为系统默认摄像头）。</param>
    void StartCapture(int cameraIndex);
}
