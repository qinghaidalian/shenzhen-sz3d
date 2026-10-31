using OpenCvSharp;
using Sz3D.Core.Infrastructure;
using Sz3D.Core.Infrastructure.Contracts;

namespace Sz3D.Plugins.Algorithms.Image2D;

/// <summary>高斯滤波——以高斯核加权平滑图像；偶数核尺寸自动规整为奇数。</summary>
[NodeType(Category = "图像处理 2D", Name = "高斯滤波")]
public sealed class GaussianBlurNode : NodeBase
{
    [NodeParameter] public int KernelSize { get; set; } = 5;
    public override IReadOnlyList<PortDescriptor> InputPorts  => [new("Image", typeof(byte[]), PortDirection.Input)];
    public override IReadOnlyList<PortDescriptor> OutputPorts => [new("Image", typeof(byte[]), PortDirection.Output)];
    public override Task ExecuteAsync(INodeExecutionContext ctx, CancellationToken ct)
    {
        Image2DNodeRunner.Run(ctx, "高斯滤波", "Image", (src, dst) =>
        {
            var k = CvImageCodec.OddKernel(KernelSize, 1);
            Cv2.GaussianBlur(src, dst, new OpenCvSharp.Size(k, k), 0);
        }, ct);
        return Task.CompletedTask;
    }
}

/// <summary>Canny 边缘检测——输出单通道边缘图（彩色输入先转灰度）。</summary>
[NodeType(Category = "图像处理 2D", Name = "Canny 边缘检测")]
public sealed class CannyEdgeNode : NodeBase
{
    [NodeParameter] public double Threshold1 { get; set; } = 100;
    [NodeParameter] public double Threshold2 { get; set; } = 200;
    public override IReadOnlyList<PortDescriptor> InputPorts  => [new("Image", typeof(byte[]), PortDirection.Input)];
    public override IReadOnlyList<PortDescriptor> OutputPorts => [new("Edges", typeof(byte[]), PortDirection.Output)];
    public override Task ExecuteAsync(INodeExecutionContext ctx, CancellationToken ct)
    {
        Image2DNodeRunner.Run(ctx, "Canny 边缘检测", "Edges", (src, dst) =>
        {
            using var gray = new Mat();
            CvImageCodec.ToGray(src, gray);
            Cv2.Canny(gray, dst, Threshold1, Threshold2);
        }, ct);
        return Task.CompletedTask;
    }
}


// ───────────────────────────────────────────────────────────────────────────
// 以下为新增的 2D 图像处理算子（Phase 1），基于 OpenCvSharp 实现。
// 输入/输出均为编码图像字节，输出统一为 PNG；失败时记录错误并原样输出。
// ───────────────────────────────────────────────────────────────────────────

/// <summary>灰度转换——将彩色图像转换为单通道灰度图。</summary>
[NodeType(Category = "图像处理 2D", Name = "灰度转换")]
public sealed class GrayscaleNode : NodeBase
{
    public override IReadOnlyList<PortDescriptor> InputPorts  => [new("Image", typeof(byte[]), PortDirection.Input)];
    public override IReadOnlyList<PortDescriptor> OutputPorts => [new("Image", typeof(byte[]), PortDirection.Output)];
    public override Task ExecuteAsync(INodeExecutionContext ctx, CancellationToken ct)
    {
        var input = ctx.GetInput<byte[]>("Image");
        try
        {
            var source = ImageCodec.Decode(input);
            if (source is null)
            {
                ctx.LogError("灰度转换：输入图像为空或无法解码，已原样输出。");
                ctx.SetOutput("Image", input);
                return Task.CompletedTask;
            }

            var gray = ImageCodec.ToGray8(source);
            ctx.SetOutput("Image", ImageCodec.EncodePng(gray));
        }
        catch (Exception ex)
        {
            // 处理失败不中断流程：记录日志并回退为原图
            ctx.LogError($"灰度转换失败: {ex.Message}");
            ctx.SetOutput("Image", input);
        }
        return Task.CompletedTask;
    }
}

/// <summary>二值化——按阈值将灰度图转为黑白二值图。</summary>
[NodeType(Category = "图像处理 2D", Name = "二值化")]
public sealed class ThresholdNode : NodeBase
{
    [NodeParameter] public double Threshold { get; set; } = 128;
    [NodeParameter] public double MaxValue  { get; set; } = 255;
    public override IReadOnlyList<PortDescriptor> InputPorts  => [new("Image", typeof(byte[]), PortDirection.Input)];
    public override IReadOnlyList<PortDescriptor> OutputPorts => [new("Image", typeof(byte[]), PortDirection.Output)];
    public override Task ExecuteAsync(INodeExecutionContext ctx, CancellationToken ct)
    {
        Image2DNodeRunner.Run(ctx, "二值化", "Image", (src, dst) =>
        {
            using var gray = new Mat();
            CvImageCodec.ToGray(src, gray);
            Cv2.Threshold(gray, dst, Threshold, MaxValue, ThresholdTypes.Binary);
        }, ct);
        return Task.CompletedTask;
    }
}

/// <summary>均值滤波——使用归一化方框核做邻域平均，平滑噪声。</summary>
[NodeType(Category = "图像处理 2D", Name = "均值滤波")]
public sealed class MeanBlurNode : NodeBase
{
    [NodeParameter] public int KernelSize { get; set; } = 3;
    public override IReadOnlyList<PortDescriptor> InputPorts  => [new("Image", typeof(byte[]), PortDirection.Input)];
    public override IReadOnlyList<PortDescriptor> OutputPorts => [new("Image", typeof(byte[]), PortDirection.Output)];
    public override Task ExecuteAsync(INodeExecutionContext ctx, CancellationToken ct)
    {
        Image2DNodeRunner.Run(ctx, "均值滤波", "Image", (src, dst) =>
        {
            var k = Math.Max(KernelSize, 1);
            Cv2.Blur(src, dst, new OpenCvSharp.Size(k, k));
        }, ct);
        return Task.CompletedTask;
    }
}

/// <summary>中值滤波——取邻域中值，适合去除椒盐噪声。</summary>
[NodeType(Category = "图像处理 2D", Name = "中值滤波")]
public sealed class MedianBlurNode : NodeBase
{
    [NodeParameter] public int KernelSize { get; set; } = 3;
    public override IReadOnlyList<PortDescriptor> InputPorts  => [new("Image", typeof(byte[]), PortDirection.Input)];
    public override IReadOnlyList<PortDescriptor> OutputPorts => [new("Image", typeof(byte[]), PortDirection.Output)];
    public override Task ExecuteAsync(INodeExecutionContext ctx, CancellationToken ct)
    {
        Image2DNodeRunner.Run(ctx, "中值滤波", "Image",
            (src, dst) => Cv2.MedianBlur(src, dst, CvImageCodec.OddKernel(KernelSize, 3)), ct);
        return Task.CompletedTask;
    }
}

/// <summary>图像锐化——通过拉普拉斯/锐化核增强边缘细节。</summary>
[NodeType(Category = "图像处理 2D", Name = "图像锐化")]
public sealed class SharpenNode : NodeBase
{
    [NodeParameter] public double Strength { get; set; } = 1.0;
    public override IReadOnlyList<PortDescriptor> InputPorts  => [new("Image", typeof(byte[]), PortDirection.Input)];
    public override IReadOnlyList<PortDescriptor> OutputPorts => [new("Image", typeof(byte[]), PortDirection.Output)];
    public override Task ExecuteAsync(INodeExecutionContext ctx, CancellationToken ct)
    {
        Image2DNodeRunner.Run(ctx, "图像锐化", "Image", (src, dst) =>
        {
            // 原图 + s × 拉普拉斯：中心 1+4s，四邻域 -s；s=0 时为恒等核
            var s = (float)Math.Max(Strength, 0);
            using var kernel = Mat.FromArray(new float[,]
            {
                { 0,  -s,       0 },
                { -s, 1 + 4 * s, -s },
                { 0,  -s,       0 },
            });
            Cv2.Filter2D(src, dst, -1, kernel);
        }, ct);
        return Task.CompletedTask;
    }
}

/// <summary>直方图均衡化——拉伸灰度分布以增强对比度；彩色图仅均衡 YCrCb 亮度通道。</summary>
[NodeType(Category = "图像处理 2D", Name = "直方图均衡化")]
public sealed class HistogramEqualizeNode : NodeBase
{
    public override IReadOnlyList<PortDescriptor> InputPorts  => [new("Image", typeof(byte[]), PortDirection.Input)];
    public override IReadOnlyList<PortDescriptor> OutputPorts => [new("Image", typeof(byte[]), PortDirection.Output)];
    public override Task ExecuteAsync(INodeExecutionContext ctx, CancellationToken ct)
    {
        Image2DNodeRunner.Run(ctx, "直方图均衡化", "Image", (src, dst) =>
        {
            if (src.Channels() == 1)
            {
                Cv2.EqualizeHist(src, dst);
                return;
            }

            using var ycrcb = new Mat();
            Cv2.CvtColor(src, ycrcb, ColorConversionCodes.BGR2YCrCb);
            var planes = Cv2.Split(ycrcb);
            try
            {
                Cv2.EqualizeHist(planes[0], planes[0]);
                using var merged = new Mat();
                Cv2.Merge(planes, merged);
                Cv2.CvtColor(merged, dst, ColorConversionCodes.YCrCb2BGR);
            }
            finally
            {
                foreach (var plane in planes) plane.Dispose();
            }
        }, ct);
        return Task.CompletedTask;
    }
}

/// <summary>形态学膨胀——扩张前景区域，填补细小空洞。</summary>
[NodeType(Category = "图像处理 2D", Name = "形态学膨胀")]
public sealed class DilateNode : NodeBase
{
    [NodeParameter] public int KernelSize { get; set; } = 3;
    [NodeParameter] public int Iterations { get; set; } = 1;
    public override IReadOnlyList<PortDescriptor> InputPorts  => [new("Image", typeof(byte[]), PortDirection.Input)];
    public override IReadOnlyList<PortDescriptor> OutputPorts => [new("Image", typeof(byte[]), PortDirection.Output)];
    public override Task ExecuteAsync(INodeExecutionContext ctx, CancellationToken ct)
    {
        Image2DNodeRunner.Run(ctx, "形态学膨胀", "Image", (src, dst) =>
        {
            var k = Math.Max(KernelSize, 1);
            using var kernel = Cv2.GetStructuringElement(MorphShapes.Rect, new OpenCvSharp.Size(k, k));
            Cv2.Dilate(src, dst, kernel, null, Math.Max(Iterations, 1));
        }, ct);
        return Task.CompletedTask;
    }
}

/// <summary>形态学腐蚀——收缩前景区域，去除细小噪点。</summary>
[NodeType(Category = "图像处理 2D", Name = "形态学腐蚀")]
public sealed class ErodeNode : NodeBase
{
    [NodeParameter] public int KernelSize { get; set; } = 3;
    [NodeParameter] public int Iterations { get; set; } = 1;
    public override IReadOnlyList<PortDescriptor> InputPorts  => [new("Image", typeof(byte[]), PortDirection.Input)];
    public override IReadOnlyList<PortDescriptor> OutputPorts => [new("Image", typeof(byte[]), PortDirection.Output)];
    public override Task ExecuteAsync(INodeExecutionContext ctx, CancellationToken ct)
    {
        Image2DNodeRunner.Run(ctx, "形态学腐蚀", "Image", (src, dst) =>
        {
            var k = Math.Max(KernelSize, 1);
            using var kernel = Cv2.GetStructuringElement(MorphShapes.Rect, new OpenCvSharp.Size(k, k));
            Cv2.Erode(src, dst, kernel, null, Math.Max(Iterations, 1));
        }, ct);
        return Task.CompletedTask;
    }
}

/// <summary>仿射变换——绕图像中心做缩放与旋转，输出尺寸与输入相同，空白区域填黑。</summary>
[NodeType(Category = "图像处理 2D", Name = "仿射变换")]
public sealed class AffineTransformNode : NodeBase
{
    [NodeParameter] public double Scale { get; set; } = 1.0;
    [NodeParameter] public double RotationDegrees { get; set; } = 0.0;
    public override IReadOnlyList<PortDescriptor> InputPorts  => [new("Image", typeof(byte[]), PortDirection.Input)];
    public override IReadOnlyList<PortDescriptor> OutputPorts => [new("Image", typeof(byte[]), PortDirection.Output)];
    public override Task ExecuteAsync(INodeExecutionContext ctx, CancellationToken ct)
    {
        if (Scale <= 0)
        {
            ct.ThrowIfCancellationRequested();
            var input = ctx.GetInput<byte[]>("Image");
            ctx.LogError($"仿射变换：缩放系数必须大于 0（当前 {Scale}），已原样输出。");
            ctx.SetOutput("Image", input);
            return Task.CompletedTask;
        }

        Image2DNodeRunner.Run(ctx, "仿射变换", "Image", (src, dst) =>
        {
            var center = new Point2f(src.Cols / 2f, src.Rows / 2f);
            using var matrix = Cv2.GetRotationMatrix2D(center, RotationDegrees, Scale);
            Cv2.WarpAffine(src, dst, matrix, src.Size(), InterpolationFlags.Linear, BorderTypes.Constant, Scalar.All(0));
        }, ct);
        return Task.CompletedTask;
    }
}

/// <summary>
/// 轮廓检测——Otsu 二值化后查找外轮廓，按最小面积过滤。
/// 默认以亮像素为前景（适合亮目标暗背景）；暗目标亮背景时启用 <see cref="Invert"/> 以暗像素为前景。
/// 输出：<c>Image</c> 为绘制了轮廓的 BGR 图；<c>Contours</c> 为轮廓填充掩膜（单通道）；<c>Count</c> 为轮廓数量。
/// </summary>
[NodeType(Category = "图像处理 2D", Name = "轮廓检测")]
public sealed class FindContoursNode : NodeBase
{
    [NodeParameter] public double MinArea { get; set; } = 100;

    /// <summary>反色：暗目标亮背景时启用，以暗像素为前景（Otsu 反向二值化）。</summary>
    [NodeParameter] public bool Invert { get; set; } = false;

    public override IReadOnlyList<PortDescriptor> InputPorts  => [new("Image", typeof(byte[]), PortDirection.Input)];
    public override IReadOnlyList<PortDescriptor> OutputPorts =>
    [
        new("Image",    typeof(byte[]), PortDirection.Output),
        new("Contours", typeof(byte[]), PortDirection.Output),
        new("Count",    typeof(int),    PortDirection.Output),
    ];
    public override Task ExecuteAsync(INodeExecutionContext ctx, CancellationToken ct)
    {
        Image2DNodeRunner.Run(ctx, "轮廓检测", source =>
        {
            using var gray = new Mat();
            CvImageCodec.ToGray(source, gray);
            using var binary = new Mat();
            var polarity = Invert ? ThresholdTypes.BinaryInv : ThresholdTypes.Binary;
            Cv2.Threshold(gray, binary, 0, 255, polarity | ThresholdTypes.Otsu);
            Cv2.FindContours(binary, out var contours, out _, RetrievalModes.External, ContourApproximationModes.ApproxSimple);
            var kept = contours.Where(c => Cv2.ContourArea(c) >= MinArea).ToArray();

            using var overlay = new Mat();
            if (source.Channels() == 1)
                Cv2.CvtColor(source, overlay, ColorConversionCodes.GRAY2BGR);
            else
                source.CopyTo(overlay);
            Cv2.DrawContours(overlay, kept, -1, new Scalar(0, 255, 0), 2);

            using var mask = new Mat(source.Size(), MatType.CV_8UC1, Scalar.All(0));
            Cv2.DrawContours(mask, kept, -1, Scalar.All(255), -1);

            ctx.SetOutput("Image", CvImageCodec.EncodePng(overlay));
            ctx.SetOutput("Contours", CvImageCodec.EncodePng(mask));
            ctx.SetOutput("Count", kept.Length);
            ctx.LogInfo($"轮廓检测：找到 {kept.Length} 个轮廓");
        }, input => SetFallback(ctx, input), ct);
        return Task.CompletedTask;
    }

    private static void SetFallback(INodeExecutionContext ctx, byte[]? input)
    {
        ctx.SetOutput("Image", input);
        ctx.SetOutput("Contours", input);
        ctx.SetOutput("Count", 0);
    }
}
