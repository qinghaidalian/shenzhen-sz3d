using Sz3D.Core.Infrastructure.Models;
using Sz3D.Plugins.Cameras.Local3D;

namespace Sz3D.Plugins.Cameras.Tests.Local3D;

public sealed class SimulatedPointCloudLoopTests
{
    [Fact]
    public async Task RunAsync_CallsOnStartedOnceAndProducesCloudsOfExpectedShape()
    {
        const int pointCount = 1000;
        var startedCount = 0;
        var clouds = new List<PointCloud>();
        using var cts = new CancellationTokenSource();

        void OnCloud(PointCloud cloud)
        {
            clouds.Add(cloud);
            // 收集若干帧后取消，让循环正常退出。
            if (clouds.Count >= 3)
                cts.Cancel();
        }

        await SimulatedPointCloudLoop.RunAsync(
            pointCount,
            amplitude: 0.15,
            seed: 1234,
            onStarted: () => startedCount++,
            onCloud: OnCloud,
            log: (_, _) => { },
            targetFps: 1000,   // 高帧率让测试快速收集帧
            cancellationToken: cts.Token);

        Assert.Equal(1, startedCount);
        Assert.True(clouds.Count >= 3);
        foreach (var cloud in clouds)
        {
            Assert.Equal(pointCount, cloud.Count);
            Assert.Equal(pointCount, cloud.X.Length);
            Assert.Equal(pointCount, cloud.Y.Length);
            Assert.Equal(pointCount, cloud.Z.Length);
            Assert.NotNull(cloud.R);
            Assert.NotNull(cloud.G);
            Assert.NotNull(cloud.B);
            Assert.Equal(pointCount, cloud.R!.Length);
            Assert.Equal(pointCount, cloud.G!.Length);
            Assert.Equal(pointCount, cloud.B!.Length);
        }
    }

    [Fact]
    public async Task RunAsync_ConsecutiveFramesDiffer_AnimationIsChanging()
    {
        const int pointCount = 500;
        // 由于 3 缓冲环，相邻帧用不同数组，须对每帧内容做快照比较而非引用比较。
        var snapshots = new List<float[]>();
        using var cts = new CancellationTokenSource();

        void OnCloud(PointCloud cloud)
        {
            snapshots.Add((float[])cloud.X.Clone());
            if (snapshots.Count >= 2)
                cts.Cancel();
        }

        await SimulatedPointCloudLoop.RunAsync(
            pointCount,
            amplitude: 0.5,
            seed: 42,
            onStarted: () => { },
            onCloud: OnCloud,
            log: (_, _) => { },
            targetFps: 1000,
            cancellationToken: cts.Token);

        Assert.True(snapshots.Count >= 2);
        // 连续两帧内容不同（旋转 + 扰动在推进）。
        var frame0 = snapshots[0];
        var frame1 = snapshots[1];
        var anyDifferent = false;
        for (var i = 0; i < pointCount; i++)
        {
            if (Math.Abs(frame0[i] - frame1[i]) > 1e-6f)
            {
                anyDifferent = true;
                break;
            }
        }
        Assert.True(anyDifferent);
    }

    [Fact]
    public async Task RunAsync_CancellationStopsLoop()
    {
        using var cts = new CancellationTokenSource();
        var frames = 0;

        var task = SimulatedPointCloudLoop.RunAsync(
            pointCount: 200,
            amplitude: 0.15,
            seed: 7,
            onStarted: () => { },
            onCloud: _ => frames++,
            log: (_, _) => { },
            targetFps: 1000,
            cancellationToken: cts.Token);

        // 给循环一点时间产出几帧，再取消。
        await Task.Delay(50);
        cts.Cancel();

        // 取消后循环应在有限时间内正常结束（不抛出到调用方）。
        await task;
        Assert.True(task.IsCompletedSuccessfully);
    }
}
