using System.Windows;
using Sz3D.Core.Infrastructure;
using Sz3D.Core.Infrastructure.Contracts;
using Sz3D.Core.Infrastructure.Models;
using Sz3D.Presentation.WPF.Services;
using Sz3D.Presentation.WPF.Tests.Fakes;
using Sz3D.Presentation.WPF.ViewModels;

namespace Sz3D.Presentation.WPF.Tests.ViewModels;

/// <summary><see cref="MainViewModel"/> 图级重入防护：运行中再次运行、新建、打开工程都被拒绝。</summary>
public sealed class MainViewModelRunGuardTests
{
    private const string BusyText = "正在运行，请等待本次运行结束";

    [Fact]
    public async Task WhileRunning_RunNewAndLoadAreRejected_ThenRunWorksAgain()
    {
        var dialogs = new FakeFileDialogService();
        var vm = new MainViewModel(dialogs);
        var node = new BlockingNode();
        vm.Editor.AddOperator(new OperatorDescriptor("test:Blocking", "Test", "Blocking", "", false, () => node), new Point());

        var t1 = vm.RunGraphAsync();
        var t2 = vm.RunGraphAsync();

        Assert.False(t1.IsCompleted);
        Assert.True(t2.IsCompleted);
        Assert.Equal(BusyText, vm.StatusText);

        vm.NewCommand.Execute(null);
        Assert.Single(vm.Editor.Nodes);
        Assert.Equal(BusyText, vm.StatusText);

        vm.LoadCommand.Execute(null);
        Assert.Equal(0, dialogs.OpenProjectFileCalls);

        node.Release();
        await t1;
        Assert.Equal(1, node.Executions);

        await vm.RunGraphAsync();
        Assert.Equal(2, node.Executions);
        Assert.NotEqual(BusyText, vm.StatusText);
    }

    [Fact]
    public async Task StopCommand_CancelsGraphOwnedNodeExecution()
    {
        var vm = new MainViewModel(new FakeFileDialogService());
        var node = new CancellableNode();
        vm.Editor.AddOperator(new OperatorDescriptor("test:Cancellable", "Test", "Cancellable", "", false, () => node), new Point());

        var run = vm.RunGraphAsync();
        Assert.False(run.IsCompleted);

        vm.StopCommand.Execute(null);
        await run;

        Assert.True(node.Canceled);
    }

    [Fact]
    public async Task StopAndResourceRelease_RequestNodeOwnedSessionStop()
    {
        var vm = new MainViewModel(new FakeFileDialogService());
        var node = new SessionControlledNode();
        vm.Editor.AddOperator(new OperatorDescriptor("test:SessionControlled", "Test", "Session", "", false, () => node), new Point());

        await vm.RunGraphAsync();
        vm.StopCommand.Execute(null);
        vm.ReleaseLiveResources();

        Assert.Equal(3, node.StopRequests);
    }

    [Theory]
    [InlineData("stop")]
    [InlineData("new")]
    [InlineData("load")]
    [InlineData("shutdown")]
    public async Task ApplicationCleanup_StopsActivePublisherDisconnectsAndDropsQueuedFrame(string cleanup)
    {
        var vm = new MainViewModel(new FakeFileDialogService());
        var node = new ActiveSessionNode();
        vm.Editor.AddOperator(
            new OperatorDescriptor("test:ActiveSession", "Test", "Active session", "", false, () => node),
            new Point());

        await vm.RunGraphAsync();
        Assert.True(node.StreamStarted);
        Assert.False(node.DeviceDisconnected);

        switch (cleanup)
        {
            case "stop":
                vm.StopCommand.Execute(null);
                break;
            case "new":
                vm.NewCommand.Execute(null);
                break;
            case "load":
                vm.LoadCommand.Execute(null);
                break;
            case "shutdown":
                vm.ReleaseLiveResources();
                break;
        }

        Assert.Equal(1, node.PublisherEndCalls);
        Assert.True(node.DeviceDisconnected);
        Assert.Empty(node.RenderedClouds);
    }

    private sealed class ActiveSessionNode : NodeBase, IExecutionSessionController
    {
        private readonly List<Action> _queuedCallbacks = [];
        private readonly LivePointCloudService _pointCloudService;
        private readonly RecordingPublisher _publisher;

        private bool _sessionActive;

        public ActiveSessionNode()
        {
            _pointCloudService = new(
                _ => { },
                (_, _) => { },
                _queuedCallbacks.Add,
                loopFactory: null,
                nowMs: () => 1000);
            _pointCloudService.SetRenderer(cloud => RenderedClouds.Add(cloud));
            _publisher = new(_pointCloudService);
        }

        public bool StreamStarted { get; private set; }
        public bool DeviceDisconnected { get; private set; }
        public int PublisherEndCalls => _publisher.EndCalls;
        public List<PointCloud> RenderedClouds { get; } = [];

        public override IReadOnlyList<PortDescriptor> InputPorts => [];
        public override IReadOnlyList<PortDescriptor> OutputPorts => [];

        public override Task ExecuteAsync(INodeExecutionContext context, CancellationToken cancellationToken)
        {
            _publisher.BeginExternalPointCloudStream();
            _publisher.PublishExternalPointCloud(new PointCloud
            {
                X = [0],
                Y = [0],
                Z = [1],
            });
            _sessionActive = true;
            StreamStarted = true;
            return Task.CompletedTask;
        }

        public void RequestStop()
        {
            if (!_sessionActive)
                return;

            _sessionActive = false;
            _pointCloudService.StopAll();
            _publisher.EndExternalPointCloudStream();
            DeviceDisconnected = true;
            foreach (var callback in _queuedCallbacks)
                callback();
            _queuedCallbacks.Clear();
        }
    }

    private sealed class RecordingPublisher : ILivePointCloudPublisher
    {
        private readonly ILivePointCloudPublisher _inner;

        public RecordingPublisher(ILivePointCloudPublisher inner) => _inner = inner;

        public int EndCalls { get; private set; }

        public void BeginExternalPointCloudStream() => _inner.BeginExternalPointCloudStream();

        public void PublishExternalPointCloud(PointCloud pointCloud) => _inner.PublishExternalPointCloud(pointCloud);

        public void EndExternalPointCloudStream()
        {
            EndCalls++;
            _inner.EndExternalPointCloudStream();
        }
    }

    private sealed class SessionControlledNode : NodeBase, IExecutionSessionController
    {
        public int StopRequests { get; private set; }

        public override IReadOnlyList<PortDescriptor> InputPorts => [];
        public override IReadOnlyList<PortDescriptor> OutputPorts => [];

        public void RequestStop() => StopRequests++;

        public override Task ExecuteAsync(INodeExecutionContext context, CancellationToken cancellationToken) =>
            Task.CompletedTask;
    }

    /// <summary>
    /// 测试专用节点：验证主窗口 Stop 命令把取消信号传递到节点执行。
    /// </summary>
    private sealed class CancellableNode : NodeBase
    {
        public bool Canceled { get; private set; }

        public override IReadOnlyList<PortDescriptor> InputPorts => [];
        public override IReadOnlyList<PortDescriptor> OutputPorts => [];

        public override async Task ExecuteAsync(INodeExecutionContext context, CancellationToken cancellationToken)
        {
            try
            {
                await Task.Delay(Timeout.Infinite, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                Canceled = true;
            }
        }
    }

    /// <summary>
    /// 测试专用节点：首次执行等待 <see cref="Release"/>，之后立即完成。
    /// 不加 [NodeType]，不会进入全局算子库。
    /// </summary>
    private sealed class BlockingNode : NodeBase
    {
        private readonly TaskCompletionSource _gate = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public int Executions { get; private set; }

        public void Release() => _gate.TrySetResult();

        public override IReadOnlyList<PortDescriptor> InputPorts => [];
        public override IReadOnlyList<PortDescriptor> OutputPorts => [];

        public override async Task ExecuteAsync(INodeExecutionContext context, CancellationToken cancellationToken)
        {
            Executions++;
            await _gate.Task;
        }
    }
}
