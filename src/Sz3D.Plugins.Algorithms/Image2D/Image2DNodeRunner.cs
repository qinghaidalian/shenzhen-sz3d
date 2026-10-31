using OpenCvSharp;
using Sz3D.Core.Infrastructure.Contracts;

namespace Sz3D.Plugins.Algorithms.Image2D;

/// <summary>
/// 2D 图像算子的通用执行流程：
/// 读取 <c>Image</c> 输入 → 解码 → 处理 → PNG 编码输出。
/// 输入缺失/为空/无法解码或处理失败时记录错误并执行回退输出（缺失时以 null 回退），不中断图执行；
/// <see cref="OperationCanceledException"/> 照常向上抛出。
/// 源图像与结果图像均由本类分配并在所有路径上释放，处理函数无需关心其生命周期。
/// </summary>
internal static class Image2DNodeRunner
{
    /// <summary>执行一次单输入单输出的图像处理，失败时把输入原样写到输出端口。</summary>
    /// <param name="context">节点执行上下文。</param>
    /// <param name="nodeName">节点中文名，用于日志。</param>
    /// <param name="outputPort">输出端口名。</param>
    /// <param name="process">处理函数：读取源图像，把结果写入由本方法分配并释放的目标图像。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    public static void Run(
        INodeExecutionContext context,
        string nodeName,
        string outputPort,
        Action<Mat, Mat> process,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(process);

        Run(context, nodeName, source =>
        {
            using var result = new Mat();
            process(source, result);
            context.SetOutput(outputPort, CvImageCodec.EncodePng(result));
        }, input => context.SetOutput(outputPort, input), cancellationToken);
    }

    /// <summary>执行一次图像处理，由调用方自行写出（可能多个）输出端口。</summary>
    /// <param name="context">节点执行上下文。</param>
    /// <param name="nodeName">节点中文名，用于日志。</param>
    /// <param name="process">处理函数：接收解码后的源图像（由本方法释放）并写出输出端口。</param>
    /// <param name="fallback">回退输出：输入无效或处理失败时以原始输入字节调用。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    public static void Run(
        INodeExecutionContext context,
        string nodeName,
        Action<Mat> process,
        Action<byte[]?> fallback,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(process);
        ArgumentNullException.ThrowIfNull(fallback);
        cancellationToken.ThrowIfCancellationRequested();

        // 读取输入放在 try 内：上游无数据时上下文会抛异常，统一走记错 + fallback(null) 路径。
        byte[]? input = null;
        try
        {
            input = context.GetInput<byte[]>("Image");
            using var source = CvImageCodec.Decode(input);
            if (source is null)
            {
                context.LogError($"{nodeName}：输入图像为空或无法解码，已原样输出。");
                fallback(input);
                return;
            }

            process(source);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            context.LogError($"{nodeName}失败: {ex.Message}");
            fallback(input);
        }
    }
}
