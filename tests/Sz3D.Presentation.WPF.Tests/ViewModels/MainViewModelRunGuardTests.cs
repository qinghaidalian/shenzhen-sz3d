using System.Windows;
using Sz3D.Core.Infrastructure;
using Sz3D.Core.Infrastructure.Contracts;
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
