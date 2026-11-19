using Sz3D.Core.Infrastructure.Models;
using Sz3D.Presentation.WPF.Services;

namespace Sz3D.Presentation.WPF.Tests.Services;

public sealed class LivePointCloudServiceTests
{
    // 同步封送：直接执行，避免依赖真实 Dispatcher。
    private static readonly Action<Action> SyncMarshal = a => a();

    /// <summary>可手动驱动的假生成循环：记录调用、暴露句柄以模拟 onStarted/帧/结束。</summary>
    private sealed class FakeLoop
    {
        private readonly TaskCompletionSource _completion = new();

        public int CallCount { get; private set; }
        public int LastPointCount { get; private set; } = int.MinValue;
        public double LastAmplitude { get; private set; } = double.NaN;
        public int LastSeed { get; private set; } = int.MinValue;
        public Action? OnStarted { get; private set; }
        public Action<PointCloud>? OnCloud { get; private set; }
        public CancellationToken Token { get; private set; }

        public Func<int, double, int, Action, Action<PointCloud>, Action<string, string>, int, CancellationToken, Task> Factory =>
            (pointCount, amplitude, seed, onStarted, onCloud, _, _, token) =>
            {
                CallCount++;
                LastPointCount = pointCount;
                LastAmplitude = amplitude;
                LastSeed = seed;
                OnStarted = onStarted;
                OnCloud = onCloud;
                Token = token;
                return _completion.Task;
            };

        /// <summary>模拟生成循环自然结束。</summary>
        public void Complete() => _completion.TrySetResult();
    }

    private static LivePointCloudService CreateService(
        out List<bool> streamingLog,
        FakeLoop loop,
        Func<long>? nowMs = null)
    {
        var log = new List<bool>();
        streamingLog = log;
        return new LivePointCloudService(
            streaming => log.Add(streaming),
            (_, _) => { },
            SyncMarshal,
            loop.Factory,
            nowMs);
    }

    [Fact]
    public void StartPointCloudStream_OpensSessionAndReportsStreaming_PassesArgs()
    {
        var loop = new FakeLoop();
        var service = CreateService(out _, loop);

        service.StartPointCloudStream(5_000_000, 0.15, 1234);

        Assert.Equal(1, loop.CallCount);
        Assert.Equal(5_000_000, loop.LastPointCount);
        Assert.Equal(0.15, loop.LastAmplitude);
        Assert.Equal(1234, loop.LastSeed);
        Assert.True(service.IsStreaming);
    }

    [Fact]
    public void RepeatedStart_DoesNotRunTwoActiveSessions()
    {
        var first = new FakeLoop();
        var second = new FakeLoop();
        var sessions = new Queue<FakeLoop>([first, second]);

        var service = new LivePointCloudService(
            _ => { },
            (_, _) => { },
            SyncMarshal,
            (pc, amp, seed, started, cloud, log, fps, token) =>
                sessions.Dequeue().Factory(pc, amp, seed, started, cloud, log, fps, token),
            nowMs: null);

        service.StartPointCloudStream(1000, 0.1, 1);
        Assert.True(service.IsStreaming);

        // 第二次 Start：旧流被取消并以续延衔接；旧循环结束才启动新流。
        service.StartPointCloudStream(2000, 0.2, 2);
        Assert.True(first.Token.IsCancellationRequested);

        first.Complete();   // 旧循环结束 → 续延（线程池）启动新流

        Assert.True(SpinWait.SpinUntil(() => second.CallCount == 1, TimeSpan.FromSeconds(2)));
        Assert.True(service.IsStreaming);
    }

    [Fact]
    public void StopAll_ResetsStreamingAndReportsStopped_NonBlocking()
    {
        var loop = new FakeLoop();
        var service = CreateService(out var streamingLog, loop);

        service.StartPointCloudStream(1000, 0.1, 1);
        service.StopAll();   // 同步 marshal 下不得阻塞/死锁（不 Wait）

        Assert.False(service.IsStreaming);
        Assert.True(loop.Token.IsCancellationRequested);
        Assert.Contains(false, streamingLog);
    }

    [Fact]
    public void LoopNaturalCompletion_ResetsStreamingAndReportsStopped()
    {
        var loop = new FakeLoop();
        var service = CreateService(out var streamingLog, loop);

        service.StartPointCloudStream(1000, 0.1, 1);
        Assert.True(service.IsStreaming);

        loop.Complete();   // 模拟循环正常结束（如异常/取消）

        Assert.False(service.IsStreaming);   // OnLoopEnded 统一复位
        // OnLoopEnded 续延在 TaskScheduler.Default（线程池）执行，回送可能略有延迟 → 轮询等待。
        Assert.True(SpinWait.SpinUntil(() => streamingLog.Contains(false), TimeSpan.FromSeconds(2)));
    }

    [Fact]
    public void StopAll_IsReentrant_NoActiveSession()
    {
        var loop = new FakeLoop();
        var service = CreateService(out _, loop);

        service.StopAll();
        service.StopAll();

        Assert.False(service.IsStreaming);
    }

    [Fact]
    public void PushCloud_ThrottlesRapidFrames_SecondFrameDropped()
    {
        var loop = new FakeLoop();
        // 固定时钟：两帧时间戳相同 → 第二帧必落在限频窗口内被丢弃（确定性）。
        var service = CreateService(out _, loop, nowMs: () => 1000L);

        var received = new List<PointCloud>();
        service.SetRenderer(received.Add);

        service.StartPointCloudStream(1000, 0.1, 1);
        loop.OnStarted!();

        var cloud = MakeCloud(10);

        loop.OnCloud!(cloud);
        Assert.Single(received);   // 首帧更新

        loop.OnCloud!(cloud);      // 同一时刻的第二帧应被限频丢弃
        Assert.Single(received);
    }

    [Fact]
    public void SetRenderer_NotSet_PushCloudSilentlyDropsFrame()
    {
        var loop = new FakeLoop();
        // 不同时钟值避免限频干扰，专测 renderer 未注入时不抛。
        var ticks = 0L;
        var service = CreateService(out _, loop, nowMs: () => ticks += 1000);

        service.StartPointCloudStream(1000, 0.1, 1);
        loop.OnStarted!();

        // renderer 未注入：PushCloud 静默丢帧、不抛。
        var ex = Record.Exception(() => loop.OnCloud!(MakeCloud(10)));
        Assert.Null(ex);
    }

    [Fact]
    public void ExternalPublisher_ForwardsCloudAndLogsLifecycle()
    {
        var streamingStates = new List<bool>();
        var logs = new List<(string Level, string Message)>();
        var service = new LivePointCloudService(
            streamingStates.Add,
            (level, message) => logs.Add((level, message)),
            SyncMarshal,
            loopFactory: null,
            nowMs: () => 1000);
        var received = new List<PointCloud>();
        service.SetRenderer(received.Add);

        service.BeginExternalPointCloudStream();
        var cloud = MakeCloud(2);
        service.PublishExternalPointCloud(cloud);
        service.EndExternalPointCloudStream();

        Assert.False(service.IsStreaming);
        Assert.Equal([true, false], streamingStates);
        Assert.Single(received);
        Assert.Same(cloud, received[0]);
        Assert.Contains(logs, entry => entry.Message.Contains("外部点云流已开始", StringComparison.Ordinal));
        Assert.Contains(logs, entry => entry.Message.Contains("首帧相机点云", StringComparison.Ordinal));
        Assert.Contains(logs, entry => entry.Message.Contains("外部点云流已结束", StringComparison.Ordinal));
    }

    [Fact]
    public void ExternalPublisher_RepeatedEnd_DoesNotDuplicateLifecycleNotification()
    {
        var streamingStates = new List<bool>();
        var logs = new List<string>();
        var service = new LivePointCloudService(
            streamingStates.Add,
            (_, message) => logs.Add(message),
            SyncMarshal,
            loopFactory: null,
            nowMs: () => 1000);

        service.BeginExternalPointCloudStream();
        service.EndExternalPointCloudStream();
        service.EndExternalPointCloudStream();

        Assert.Equal([true, false], streamingStates);
        Assert.Single(logs, message => message.Contains("外部点云流已结束", StringComparison.Ordinal));
    }

    [Fact]
    public void StopAll_EndsExternalSessionAndDropsLateFrames()
    {
        var streamingStates = new List<bool>();
        var logs = new List<string>();
        var service = new LivePointCloudService(
            streamingStates.Add,
            (_, message) => logs.Add(message),
            SyncMarshal,
            loopFactory: null,
            nowMs: () => 1000);
        var received = new List<PointCloud>();
        service.SetRenderer(received.Add);

        service.BeginExternalPointCloudStream();
        service.StopAll();
        service.PublishExternalPointCloud(MakeCloud(2));
        service.EndExternalPointCloudStream();

        Assert.False(service.IsStreaming);
        Assert.Equal([true, false], streamingStates);
        Assert.Empty(received);
        Assert.DoesNotContain(logs, message => message.Contains("外部点云流已结束", StringComparison.Ordinal));
    }
    [Fact]
    public void StopAll_DropsAlreadyQueuedExternalFrame()
    {
        var streamingStates = new List<bool>();
        var callbacks = new List<Action>();
        var service = new LivePointCloudService(
            streamingStates.Add,
            (_, _) => { },
            callbacks.Add,
            loopFactory: null,
            nowMs: () => 1000);
        var received = new List<PointCloud>();
        service.SetRenderer(received.Add);

        service.BeginExternalPointCloudStream();
        service.PublishExternalPointCloud(MakeCloud(2));
        service.StopAll();

        foreach (var callback in callbacks)
            callback();

        Assert.False(service.IsStreaming);
        Assert.Empty(received);
        Assert.Equal([true, false], streamingStates);
    }


    private static PointCloud MakeCloud(int count) => new()
    {
        X = new float[count],
        Y = new float[count],
        Z = new float[count],
    };
}
