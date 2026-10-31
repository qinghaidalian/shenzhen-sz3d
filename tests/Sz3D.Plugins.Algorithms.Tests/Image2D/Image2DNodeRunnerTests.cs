using Sz3D.Core.Infrastructure;
using Sz3D.Core.Infrastructure.Contracts;
using Sz3D.Plugins.Algorithms.Image2D;

namespace Sz3D.Plugins.Algorithms.Tests.Image2D;

/// <summary>
/// <c>Image2DNodeRunner</c> 回归测试（经公共节点驱动）：上游无数据时上下文的
/// <c>GetInput</c> 抛异常，runner 应记录错误并以 null 回退，而不是把异常冒泡出去。
/// </summary>
public sealed class Image2DNodeRunnerTests
{
    [Fact]
    public async Task MissingInput_SingleOutputNode_LogsErrorAndFallsBackToNull()
    {
        var ctx = new MissingInputContext();

        await new MedianBlurNode().ExecuteAsync(ctx, CancellationToken.None);

        var error = Assert.Single(ctx.Errors);
        Assert.Contains("中值滤波", error);
        Assert.True(ctx.Outputs.ContainsKey("Image"));
        Assert.Null(ctx.Outputs["Image"]);
    }

    [Fact]
    public async Task MissingInput_MultiOutputNode_LogsErrorAndFallsBackToNull()
    {
        var ctx = new MissingInputContext();

        await new FindContoursNode().ExecuteAsync(ctx, CancellationToken.None);

        Assert.Single(ctx.Errors);
        Assert.Null(ctx.Outputs["Image"]);
        Assert.Null(ctx.Outputs["Contours"]);
        Assert.Equal(0, ctx.Outputs["Count"]);
    }

    [Fact]
    public async Task MissingInput_CancelledToken_StillThrows()
    {
        var ctx = new MissingInputContext();
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => new MedianBlurNode().ExecuteAsync(ctx, cts.Token));
    }

    /// <summary>模拟 UI 执行上下文在输入端口无数据时的行为：GetInput 一律抛异常。</summary>
    private sealed class MissingInputContext : INodeExecutionContext
    {
        public Dictionary<string, object?> Outputs { get; } = [];
        public List<string> Errors { get; } = [];
        public IProgress<NodeProgress> Progress { get; } = new Progress<NodeProgress>(_ => { });
        public ILiveFrameSink? LiveFrameSink => null;
        public ILivePointCloudSink? LivePointCloudSink => null;

        public T GetInput<T>(string portName) =>
            throw new InvalidOperationException($"输入端口 '{portName}' 没有数据。");

        public void SetOutput<T>(string portName, T value) => Outputs[portName] = value;
        public void LogInfo(string message) { }
        public void LogWarning(string message) { }
        public void LogError(string message) => Errors.Add(message);
    }
}
