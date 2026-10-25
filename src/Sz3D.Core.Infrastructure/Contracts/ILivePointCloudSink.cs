namespace Sz3D.Core.Infrastructure.Contracts;

/// <summary>
/// 实时点云接收器——由 UI 侧实现，供需要持续推送点云的采集/模拟节点（如「3D 相机连接」）使用。
/// </summary>
public interface ILivePointCloudSink
{
    /// <summary>
    /// 启动一路实时点云流。实现方负责后台循环生成点云，并保证
    /// 「重复调用先停旧流再开新流」（同一时刻仅一路）。调用后应尽快返回，不得阻塞调用线程。
    /// 生成过程的日志由实现方（UI 侧服务）自行产出并封送到 UI 线程，节点无须传入 logger。
    /// </summary>
    /// <param name="pointCount">每帧生成的点数（500 万~600 万级）。</param>
    /// <param name="animationAmplitude">动画扰动幅度（控制实时起伏/旋转的可见变化强度）。</param>
    /// <param name="randomSeed">随机种子（可复现实验用）。</param>
    void StartPointCloudStream(int pointCount, double animationAmplitude, int randomSeed);
}
