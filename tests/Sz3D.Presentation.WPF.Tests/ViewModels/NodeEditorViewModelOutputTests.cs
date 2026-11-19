using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Sz3D.Core.Infrastructure;
using Sz3D.Core.Infrastructure.Contracts;
using Sz3D.Core.Infrastructure.Graph;
using Sz3D.Presentation.WPF.Services;
using Sz3D.Presentation.WPF.ViewModels;

namespace Sz3D.Presentation.WPF.Tests.ViewModels;

/// <summary>
/// <see cref="NodeEditorViewModel.ExecuteAsync"/> 输出路由回归测试：2D 视图按拓扑倒序取图，
/// 叶子阶段取最下游，兜底阶段取最后一个成功节点并记 warning；节点执行状态同步到视图模型。
/// 以图像宽度区分 2D 视图显示的是哪个节点的输出。
/// </summary>
public sealed class NodeEditorViewModelOutputTests
{
    [Fact]
    public async Task LeafOutputs_PicksTopologicallyMostDownstreamImage()
    {
        var editor = new NodeEditorViewModel();
        // A 先加入：其 Preview 不连线也是叶子；旧逻辑按插入顺序会取到 A.Preview（宽 9）
        var a = editor.AddOperator(Op("源", () => new SourceNode(1, 9)), new Point());
        var b = editor.AddOperator(Op("处理", () => new PassNode(3)), new Point());
        Assert.True(editor.Connect(a, "Image", b, "Image"));
        var logs = new List<(string Level, string Message)>();

        await editor.ExecuteAsync((l, m) => logs.Add((l, m)));

        Assert.Equal(3, editor.ImageOutput!.PixelWidth);
        Assert.Contains(logs, entry => entry.Message.Contains("开始执行节点：源", StringComparison.Ordinal));
        Assert.Contains(logs, entry => entry.Message.Contains("节点执行完成：处理", StringComparison.Ordinal));
        Assert.DoesNotContain(logs, e => e.Level == "warning");
    }

    [Fact]
    public async Task NoLeafImage_FallsBackToLastCompletedNodeAndWarns()
    {
        var editor = new NodeEditorViewModel();
        var a = editor.AddOperator(Op("源", () => new SingleSourceNode(1)), new Point());
        var b = editor.AddOperator(Op("中间节点", () => new PassNode(2)), new Point());
        var c = editor.AddOperator(Op("末端", () => new ThrowingNode(null)), new Point());
        Assert.True(editor.Connect(a, "Image", b, "Image"));
        Assert.True(editor.Connect(b, "Image", c, "Image"));
        var logs = new List<(string Level, string Message)>();

        await editor.ExecuteAsync((l, m) => logs.Add((l, m)));

        Assert.Equal(2, editor.ImageOutput!.PixelWidth);
        var warning = Assert.Single(logs, e => e.Level == "warning");
        Assert.Contains("末端节点无图像输出", warning.Message);
        Assert.Contains("中间节点", warning.Message);
        Assert.Single(logs, e => e.Level == "error" && e.Message.Contains("执行失败"));
    }

    [Fact]
    public async Task NoLeafImage_SkipsFailedNodesInFallback()
    {
        var editor = new NodeEditorViewModel();
        var a = editor.AddOperator(Op("源", () => new SingleSourceNode(1)), new Point());
        var b = editor.AddOperator(Op("中间节点", () => new PassNode(2)), new Point());
        // D 先写出部分输出再失败，兜底不应采用它
        var d = editor.AddOperator(Op("半途失败", () => new ThrowingNode(5)), new Point());
        var c = editor.AddOperator(Op("末端", () => new ThrowingNode(null)), new Point());
        Assert.True(editor.Connect(a, "Image", b, "Image"));
        Assert.True(editor.Connect(b, "Image", d, "Image"));
        Assert.True(editor.Connect(d, "Result", c, "Image"));

        await editor.ExecuteAsync((_, _) => { });

        Assert.Equal(2, editor.ImageOutput!.PixelWidth);
    }

    [Fact]
    public async Task ExecuteAsync_SetsNodeViewModelExecutionState_AndResetsEachRun()
    {
        var editor = new NodeEditorViewModel();
        var a = editor.AddOperator(Op("源", () => new SingleSourceNode(1)), new Point());
        var b = editor.AddOperator(Op("中间节点", () => new PassNode(2)), new Point());
        var c = editor.AddOperator(Op("末端", () => new ThrowingNode(null)), new Point());
        Assert.True(editor.Connect(a, "Image", b, "Image"));
        Assert.True(editor.Connect(b, "Image", c, "Image"));

        await editor.ExecuteAsync((_, _) => { });

        Assert.Equal(NodeExecutionState.Completed, a.ExecutionState);
        Assert.Equal(NodeExecutionState.Completed, b.ExecutionState);
        Assert.Equal(NodeExecutionState.Error, c.ExecutionState);

        // 第二次运行开始时应复位：通知序列中每个节点都先回到 Idle
        var seen = new List<(NodeViewModel Node, NodeExecutionState State)>();
        foreach (var vm in new[] { a, b, c })
            vm.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(NodeViewModel.ExecutionState))
                    seen.Add((vm, vm.ExecutionState));
            };

        await editor.ExecuteAsync((_, _) => { });

        foreach (var vm in new[] { a, b, c })
            Assert.Equal(NodeExecutionState.Idle, seen.First(s => ReferenceEquals(s.Node, vm)).State);
        Assert.Equal(NodeExecutionState.Error, c.ExecutionState);
    }

    [Fact]
    public async Task BackgroundNodeLogs_AreMarshaledToCapturedSynchronizationContext()
    {
        var previousContext = SynchronizationContext.Current;
        var uiContext = new PumpSynchronizationContext();
        var logs = new List<(string Level, string Message)>();
        SynchronizationContext.SetSynchronizationContext(uiContext);

        try
        {
            var editor = new NodeEditorViewModel();
            editor.AddOperator(Op("后台日志", () => new BackgroundLoggingNode()), new Point());
            var execution = editor.ExecuteAsync((level, message) =>
            {
                Assert.Same(uiContext, SynchronizationContext.Current);
                logs.Add((level, message));
            });

            var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(2);
            while (!execution.IsCompleted && DateTime.UtcNow < deadline)
            {
                if (!uiContext.TryRunOne())
                    Thread.Sleep(1);
            }

            Assert.True(execution.IsCompleted, "节点执行未在测试期限内完成。");
            await execution;
            while (uiContext.TryRunOne())
            {
            }

            Assert.Contains(logs, entry => entry.Message == "来自后台线程的节点日志");
            Assert.Contains(logs, entry => entry.Message == "来自后台线程的节点告警");
            Assert.Contains(logs, entry => entry.Message == "来自后台线程的节点错误");
            Assert.Contains(logs, entry => entry.Message.Contains("节点执行完成：后台日志", StringComparison.Ordinal));
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previousContext);
        }
    }

    private static OperatorDescriptor Op(string name, Func<NodeBase> factory) =>
        new($"Test:{name}", "Test", name, "", false, factory);

    /// <summary>生成指定宽度、高 1 的灰度 PNG。</summary>
    private static byte[] MakePng(int width)
    {
        var bitmap = BitmapSource.Create(width, 1, 96, 96, PixelFormats.Gray8, null, new byte[width], width);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    private static PortDescriptor In(string name) => new(name, typeof(byte[]), PortDirection.Input);
    private static PortDescriptor Out(string name) => new(name, typeof(byte[]), PortDirection.Output);

    /// <summary>无输入；输出 Image 与 Preview 两张图。</summary>
    private sealed class SourceNode(int width, int previewWidth) : NodeBase
    {
        public override IReadOnlyList<PortDescriptor> InputPorts => [];
        public override IReadOnlyList<PortDescriptor> OutputPorts => [Out("Image"), Out("Preview")];

        public override Task ExecuteAsync(INodeExecutionContext context, CancellationToken cancellationToken)
        {
            context.SetOutput("Image", MakePng(width));
            context.SetOutput("Preview", MakePng(previewWidth));
            return Task.CompletedTask;
        }
    }

    /// <summary>无输入；只输出 Image。</summary>
    private sealed class SingleSourceNode(int width) : NodeBase
    {
        public override IReadOnlyList<PortDescriptor> InputPorts => [];
        public override IReadOnlyList<PortDescriptor> OutputPorts => [Out("Image")];

        public override Task ExecuteAsync(INodeExecutionContext context, CancellationToken cancellationToken)
        {
            context.SetOutput("Image", MakePng(width));
            return Task.CompletedTask;
        }
    }

    /// <summary>读取 Image 输入后输出指定宽度的新图。</summary>
    private sealed class PassNode(int width) : NodeBase
    {
        public override IReadOnlyList<PortDescriptor> InputPorts => [In("Image")];
        public override IReadOnlyList<PortDescriptor> OutputPorts => [Out("Image")];

        public override Task ExecuteAsync(INodeExecutionContext context, CancellationToken cancellationToken)
        {
            _ = context.GetInput<byte[]>("Image");
            context.SetOutput("Image", MakePng(width));
            return Task.CompletedTask;
        }
    }

    /// <summary>
    /// 执行即抛异常；<paramref name="partialWidth"/> 非空时先写出一张图。
    /// 输出端口命名为 Result（与输入 Image 不同名）：执行上下文的输入/输出共用
    /// 「节点Id+端口名」键空间，同名时输出端口会读到传播进来的输入值。
    /// </summary>
    private sealed class ThrowingNode(int? partialWidth) : NodeBase
    {
        public override IReadOnlyList<PortDescriptor> InputPorts => [In("Image")];
        public override IReadOnlyList<PortDescriptor> OutputPorts => [Out("Result")];

        public override Task ExecuteAsync(INodeExecutionContext context, CancellationToken cancellationToken)
        {
            if (partialWidth is { } w)
                context.SetOutput("Result", MakePng(w));
            throw new InvalidOperationException("boom");
        }
    }

    private sealed class BackgroundLoggingNode : NodeBase
    {
        public override IReadOnlyList<PortDescriptor> InputPorts => [];
        public override IReadOnlyList<PortDescriptor> OutputPorts => [];

        public override async Task ExecuteAsync(
            INodeExecutionContext context,
            CancellationToken cancellationToken)
        {
            await Task.Run(() =>
            {
                context.LogInfo("来自后台线程的节点日志");
                context.LogWarning("来自后台线程的节点告警");
                context.LogError("来自后台线程的节点错误");
            }, cancellationToken).ConfigureAwait(false);
        }
    }

    private sealed class PumpSynchronizationContext : SynchronizationContext
    {
        private readonly System.Collections.Concurrent.ConcurrentQueue<(SendOrPostCallback Callback, object? State)> _callbacks = [];

        public override void Post(SendOrPostCallback d, object? state) =>
            _callbacks.Enqueue((d, state));

        public bool TryRunOne()
        {
            if (!_callbacks.TryDequeue(out var callback))
                return false;

            var previous = Current;
            SetSynchronizationContext(this);
            try
            {
                callback.Callback(callback.State);
            }
            finally
            {
                SetSynchronizationContext(previous);
            }

            return true;
        }
    }
}
