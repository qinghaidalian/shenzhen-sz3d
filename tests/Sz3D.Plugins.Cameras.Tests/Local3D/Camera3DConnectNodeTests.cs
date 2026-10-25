using Sz3D.Core.Infrastructure.Contracts;
using Sz3D.Plugins.Cameras.Local3D;

namespace Sz3D.Plugins.Cameras.Tests.Local3D;

public sealed class Camera3DConnectNodeTests
{
    /// <summary>记录 StartPointCloudStream 实参的假点云接收器。</summary>
    private sealed class FakeLivePointCloudSink : ILivePointCloudSink
    {
        public int StartCallCount { get; private set; }
        public int LastPointCount { get; private set; } = int.MinValue;
        public double LastAmplitude { get; private set; } = double.NaN;
        public int LastSeed { get; private set; } = int.MinValue;

        public void StartPointCloudStream(int pointCount, double animationAmplitude, int randomSeed)
        {
            StartCallCount++;
            LastPointCount = pointCount;
            LastAmplitude = animationAmplitude;
            LastSeed = randomSeed;
        }
    }

    /// <summary>手写假执行上下文，记录日志调用并提供可控的 LivePointCloudSink。</summary>
    private sealed class FakeContext(ILivePointCloudSink? sink) : INodeExecutionContext
    {
        public List<string> Errors { get; } = [];
        public List<string> Warnings { get; } = [];

        public IProgress<NodeProgress> Progress { get; } = new Progress<NodeProgress>(_ => { });
        public ILiveFrameSink? LiveFrameSink => null;
        public ILivePointCloudSink? LivePointCloudSink => sink;

        public T GetInput<T>(string portName) => throw new NotSupportedException();
        public void SetOutput<T>(string portName, T value) => throw new NotSupportedException();
        public void LogInfo(string message) { }
        public void LogWarning(string message) => Warnings.Add(message);
        public void LogError(string message) => Errors.Add(message);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(-1, false)]
    [InlineData(1, true)]
    [InlineData(5_000_000, true)]
    public void Validate_ReflectsPointCountBoundary(int pointCount, bool expectedValid)
    {
        var node = new Camera3DConnectNode { PointCount = pointCount };

        Assert.Equal(expectedValid, node.Validate().IsValid);
    }

    [Fact]
    public async Task ExecuteAsync_ValidParamsWithSink_StartsStreamOnceWithExactArgsAndCompletes()
    {
        var sink = new FakeLivePointCloudSink();
        var ctx = new FakeContext(sink);
        var node = new Camera3DConnectNode
        {
            PointCount = 6_000_000,
            AnimationAmplitude = 0.25,
            RandomSeed = 77,
        };

        var task = node.ExecuteAsync(ctx, CancellationToken.None);

        Assert.True(task.IsCompleted);   // 启动即返回，不阻塞
        await task;
        Assert.Equal(1, sink.StartCallCount);
        Assert.Equal(6_000_000, sink.LastPointCount);
        Assert.Equal(0.25, sink.LastAmplitude);
        Assert.Equal(77, sink.LastSeed);
        Assert.Empty(ctx.Errors);
    }

    [Fact]
    public async Task ExecuteAsync_NonPositivePointCount_LogsErrorAndDoesNotStartStream()
    {
        var sink = new FakeLivePointCloudSink();
        var ctx = new FakeContext(sink);
        var node = new Camera3DConnectNode { PointCount = 0 };

        await node.ExecuteAsync(ctx, CancellationToken.None);

        Assert.Equal(0, sink.StartCallCount);
        Assert.Single(ctx.Errors);
    }

    [Fact]
    public async Task ExecuteAsync_NullSink_LogsWarningAndDoesNotThrow()
    {
        var ctx = new FakeContext(sink: null);
        var node = new Camera3DConnectNode { PointCount = 5_000_000 };

        await node.ExecuteAsync(ctx, CancellationToken.None);

        Assert.Single(ctx.Warnings);
        Assert.Empty(ctx.Errors);
    }
}
