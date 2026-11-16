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

    private sealed class FakeExecutionContext : INodeExecutionContext
    {
        public bool? Trigger { get; init; }
        public Exception? GetInputException { get; init; }
        public IProgress<NodeProgress> Progress { get; } = new Progress<NodeProgress>(_ => { });
        public ILiveFrameSink? LiveFrameSink => null;
        public ILivePointCloudSink? LivePointCloudSink => null;

        public T GetInput<T>(string portName)
        {
            if (GetInputException is not null)
                throw GetInputException;

            return (T)(object)Trigger!.Value;
        }

        public void SetOutput<T>(string portName, T value) { }
        public void LogInfo(string message) { }
        public void LogWarning(string message) { }
        public void LogError(string message) { }
    }
}
