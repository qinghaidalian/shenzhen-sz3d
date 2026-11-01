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
