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

    /// <summary>手写假执行上下文，记录日志与输出，并提供可控的 LiveFrameSink。</summary>
    private sealed class FakeContext(ILiveFrameSink? sink) : INodeExecutionContext
    {
        public List<string> Errors { get; } = [];
        public List<string> Warnings { get; } = [];
        public Dictionary<string, object?> Outputs { get; } = [];

        public IProgress<NodeProgress> Progress { get; } = new Progress<NodeProgress>(_ => { });
        public ILiveFrameSink? LiveFrameSink => sink;
        public ILivePointCloudSink? LivePointCloudSink => null;

        public T GetInput<T>(string portName) => throw new NotSupportedException();
        public void SetOutput<T>(string portName, T value) => Outputs[portName] = value;
        public void LogInfo(string message) { }
        public void LogWarning(string message) => Warnings.Add(message);
        public void LogError(string message) => Errors.Add(message);
    }

    [Theory]
    [InlineData(640, 480, true)]
    [InlineData(1, 1, true)]
    [InlineData(0, 480, false)]
    [InlineData(640, -1, false)]
    public void Validate_ReflectsDimensionBoundaries(int width, int height, bool expectedValid)
    {
        var node = new Camera2DConnectNode { Width = width, Height = height };

        Assert.Equal(expectedValid, node.Validate().IsValid);
    }

    [Fact]
    public async Task ExecuteAsync_ValidParams_OutputsPngBytesToImagePort()
    {
        var ctx = new FakeContext(sink: null);
        var node = new Camera2DConnectNode { Width = 64, Height = 48 };

        var task = node.ExecuteAsync(ctx, CancellationToken.None);

        Assert.True(task.IsCompleted);   // 启动即返回，不阻塞
        await task;

        Assert.True(ctx.Outputs.ContainsKey("Image"));
        var png = Assert.IsType<byte[]>(ctx.Outputs["Image"]);
        Assert.NotEmpty(png);
        // PNG 魔数：89 50 4E 47
        Assert.Equal(0x89, png[0]);
        Assert.Equal(0x50, png[1]);
        Assert.Equal(0x4E, png[2]);
        Assert.Equal(0x47, png[3]);
        Assert.Empty(ctx.Errors);
    }

    [Theory]
    [InlineData(Camera2DPattern.Gradient)]
    [InlineData(Camera2DPattern.Checkerboard)]
    [InlineData(Camera2DPattern.Circles)]
    [InlineData(Camera2DPattern.Solid)]
    public async Task ExecuteAsync_EachPattern_ProducesNonEmptyImage(Camera2DPattern pattern)
    {
        var ctx = new FakeContext(sink: null);
        var node = new Camera2DConnectNode
        {
            Width = 80,
            Height = 60,
            Pattern = pattern,
            NoiseAmplitude = 5.0,
            NoiseSeed = 42,
        };

        await node.ExecuteAsync(ctx, CancellationToken.None);

        var png = Assert.IsType<byte[]>(ctx.Outputs["Image"]);
        Assert.NotEmpty(png);
    }

    [Fact]
    public async Task ExecuteAsync_NeverStartsRealtimeCapture_EvenWhenSinkPresent()
    {
        // 关键回归保证：模拟节点绝不启动实时采集旁路，否则后台高频帧会覆写下游算子结果。
        var sink = new FakeLiveFrameSink();
        var ctx = new FakeContext(sink);
        var node = new Camera2DConnectNode { Width = 32, Height = 32 };

        await node.ExecuteAsync(ctx, CancellationToken.None);

        Assert.Equal(0, sink.StartCaptureCallCount);
        Assert.True(ctx.Outputs.ContainsKey("Image"));
    }

    [Fact]
    public async Task ExecuteAsync_InvalidDimensions_LogsErrorAndDoesNotOutput()
    {
        var ctx = new FakeContext(sink: null);
        var node = new Camera2DConnectNode { Width = 0, Height = 480 };

        await node.ExecuteAsync(ctx, CancellationToken.None);

        Assert.False(ctx.Outputs.ContainsKey("Image"));
        Assert.Single(ctx.Errors);
    }

    [Fact]
    public void OutputPorts_ExposeImagePort()
    {
        var node = new Camera2DConnectNode();

        var port = Assert.Single(node.OutputPorts);
        Assert.Equal("Image", port.Name);
        Assert.Equal(typeof(byte[]), port.DataType);
        Assert.Equal(PortDirection.Output, port.Direction);
    }
}
