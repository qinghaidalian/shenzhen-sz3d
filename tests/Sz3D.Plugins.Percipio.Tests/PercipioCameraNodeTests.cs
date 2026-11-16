using Sz3D.Core.Infrastructure.Common;
using Sz3D.Core.Infrastructure.Contracts;
using Sz3D.Plugins.Percipio.Nodes;

namespace Sz3D.Plugins.Percipio.Tests;

public sealed class PercipioCameraNodeTests
{
    [Fact]
    public void TriggerNotConnected_AllowsContinuousCapture()
    {
        var context = new FakeExecutionContext
        {
            GetInputException = new InvalidOperationException("输入端口 'Trigger' 没有数据。")
        };

        Assert.True(PercipioCameraNode.ShouldCapture(context));
        Assert.True(PercipioCameraNode.ShouldCapture(context));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public void ConnectedTrigger_ControlsCapture(bool trigger, bool expected)
    {
        var context = new FakeExecutionContext { Trigger = trigger };

        Assert.Equal(expected, PercipioCameraNode.ShouldCapture(context));
    }

    [Fact]
    public async Task TriggerNotConnected_ExecutesContinuousCaptureUntilStopped()
    {
        var context = new FakeExecutionContext
        {
            GetInputException = new InvalidOperationException("Trigger is not connected.")
        };
        var node = new PercipioCameraNode();
        var connectCalls = 0;
        var fetchCalls = 0;

        node.ConnectOverride = () =>
        {
            connectCalls++;
            return Result.Ok();
        };
        node.FetchFrameOverride = (_, _) =>
        {
            fetchCalls++;
            return Task.FromResult(fetchCalls <= 2
                ? Result<PercipioFrame>.Ok(new PercipioFrame(default))
                : Result<PercipioFrame>.Fail("test stop"));
        };

        await node.ExecuteAsync(context, CancellationToken.None);
        var captureTask = node.ContinuousCaptureTask;
        Assert.NotNull(captureTask);
        await captureTask!;

        Assert.Equal(1, connectCalls);
        Assert.Equal(3, fetchCalls);
        Assert.Contains(context.Errors, message => message.Contains("test stop", StringComparison.Ordinal));

        node.Dispose();
    }

    [Fact]
    public async Task ConnectedTriggerFalse_DoesNotConnectOrCapture()
    {
        var context = new FakeExecutionContext { Trigger = false };
        var connectCalls = 0;
        var node = new PercipioCameraNode
        {
            ConnectOverride = () =>
            {
                connectCalls++;
                return Result.Fail("unexpected connection");
            }
        };

        await node.ExecuteAsync(context, CancellationToken.None);

        Assert.Equal(0, connectCalls);
        node.Dispose();
    }

    [Fact]
    public async Task ConnectedTriggerTrue_ConnectsAndCapturesOneFrame()
    {
        var context = new FakeExecutionContext { Trigger = true };
        var node = new PercipioCameraNode();
        var connectCalls = 0;
        var fetchCalls = 0;
        node.ConnectOverride = () =>
        {
            connectCalls++;
            return Result.Ok();
        };
        node.FetchFrameOverride = (_, _) =>
        {
            fetchCalls++;
            return Task.FromResult(Result<PercipioFrame>.Ok(new PercipioFrame(default)));
        };

        await node.ExecuteAsync(context, CancellationToken.None);

        Assert.Equal(1, connectCalls);
        Assert.Equal(1, fetchCalls);
        Assert.Contains(context.Infos, message => message.Contains("Frame captured", StringComparison.Ordinal));
        node.Dispose();
    }

    private sealed class FakeExecutionContext : INodeExecutionContext
    {
        public bool? Trigger { get; init; }
        public Exception? GetInputException { get; init; }
        public Dictionary<string, object?> Outputs { get; } = [];
        public List<string> Infos { get; } = [];
        public List<string> Warnings { get; } = [];
        public List<string> Errors { get; } = [];
        public IProgress<NodeProgress> Progress { get; } = new Progress<NodeProgress>(_ => { });
        public ILiveFrameSink? LiveFrameSink => null;
        public ILivePointCloudSink? LivePointCloudSink => null;

        public T GetInput<T>(string portName)
        {
            if (GetInputException is not null)
                throw GetInputException;

            return (T)(object)Trigger!.Value;
        }

        public void SetOutput<T>(string portName, T value) => Outputs[portName] = value;
        public void LogInfo(string message) => Infos.Add(message);
        public void LogWarning(string message) => Warnings.Add(message);
        public void LogError(string message) => Errors.Add(message);
    }
}
