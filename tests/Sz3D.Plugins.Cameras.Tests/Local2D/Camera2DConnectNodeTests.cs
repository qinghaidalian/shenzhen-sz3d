using Sz3D.Core.Infrastructure.Contracts;
using Sz3D.Plugins.Cameras.Local2D;

namespace Sz3D.Plugins.Cameras.Tests.Local2D;

public sealed class Camera2DConnectNodeTests
{
    /// <summary>记录 StartCapture 实参的假帧接收器。</summary>
    private sealed class FakeLiveFrameSink : ILiveFrameSink
    {
        public int StartCaptureCallCount { get; private set; }
        public int LastCameraIndex { get; private set; } = int.MinValue;

        public void StartCapture(int cameraIndex)
        {
            StartCaptureCallCount++;
            LastCameraIndex = cameraIndex;
        }
    }

    /// <summary>手写假执行上下文，记录日志调用并提供可控的 LiveFrameSink。</summary>
    private sealed class FakeContext(ILiveFrameSink? sink) : INodeExecutionContext
    {
        public List<string> Errors { get; } = [];
        public List<string> Warnings { get; } = [];

        public IProgress<NodeProgress> Progress { get; } = new Progress<NodeProgress>(_ => { });
        public ILiveFrameSink? LiveFrameSink => sink;
        public ILivePointCloudSink? LivePointCloudSink => null;

        public T GetInput<T>(string portName) => throw new NotSupportedException();
        public void SetOutput<T>(string portName, T value) => throw new NotSupportedException();
        public void LogInfo(string message) { }
        public void LogWarning(string message) => Warnings.Add(message);
        public void LogError(string message) => Errors.Add(message);
    }

    [Theory]
    [InlineData(-1, false)]
    [InlineData(0, true)]
    [InlineData(3, true)]
    public void Validate_ReflectsCameraIndexBoundary(int index, bool expectedValid)
    {
        var node = new Camera2DConnectNode { CameraIndex = index };

        Assert.Equal(expectedValid, node.Validate().IsValid);
    }

    [Fact]
    public async Task ExecuteAsync_ValidIndexWithSink_StartsCaptureOnceAndCompletes()
    {
        var sink = new FakeLiveFrameSink();
        var ctx = new FakeContext(sink);
        var node = new Camera2DConnectNode { CameraIndex = 0 };

        var task = node.ExecuteAsync(ctx, CancellationToken.None);

        Assert.True(task.IsCompleted);   // 启动即返回，不阻塞
        await task;
        Assert.Equal(1, sink.StartCaptureCallCount);
        Assert.Equal(0, sink.LastCameraIndex);
        Assert.Empty(ctx.Errors);
    }

    [Fact]
    public async Task ExecuteAsync_NegativeIndex_LogsErrorAndDoesNotStartCapture()
    {
        var sink = new FakeLiveFrameSink();
        var ctx = new FakeContext(sink);
        var node = new Camera2DConnectNode { CameraIndex = -1 };

        await node.ExecuteAsync(ctx, CancellationToken.None);

        Assert.Equal(0, sink.StartCaptureCallCount);
        Assert.Single(ctx.Errors);
    }

    [Fact]
    public async Task ExecuteAsync_NullSink_LogsWarningAndDoesNotThrow()
    {
        var ctx = new FakeContext(sink: null);
        var node = new Camera2DConnectNode { CameraIndex = 0 };

        await node.ExecuteAsync(ctx, CancellationToken.None);

        Assert.Single(ctx.Warnings);
        Assert.Empty(ctx.Errors);
    }
}
