using OpenCvSharp;
using Sz3D.Core.Infrastructure;
using Sz3D.Core.Infrastructure.Contracts;

namespace Sz3D.Plugins.Cameras.Local2D;

/// <summary>模拟 2D 相机可生成的测试图案。</summary>
public enum Camera2DPattern
{
    /// <summary>水平渐变灰度图。</summary>
    Gradient = 0,

    /// <summary>黑白棋盘格。</summary>
    Checkerboard = 1,

    /// <summary>彩色同心圆靶标。</summary>
    Circles = 2,

    /// <summary>纯色填充（取 <see cref="Camera2DConnectNode.NoiseSeed"/> 派生的单色）。</summary>
    Solid = 3,
}

/// <summary>
/// 2D 相机连接节点——模拟 2D 相机采集。
/// <para>
/// 运行时合成一张可配置的测试图像（见 <see cref="Pattern"/>），以 PNG 编码字节从
/// <c>Image</c> 输出端口送出，供下游 2D 图像处理算子（灰度、滤波、边缘检测等）连线继续处理。
/// 本节点为纯数据流「模拟源」，不打开真实摄像头、不启动实时采集旁路——这样下游算子的处理
/// 结果才能稳定显示在 2D 视图，不被高频实时帧覆写。
/// </para>
/// </summary>
[NodeType(Category = "相机 SDK", Name = "2D 相机连接",
    Description = "模拟 2D 相机：生成可配置测试图像从 Image 端口输出，供下游图像算子处理")]
public sealed class Camera2DConnectNode : NodeBase
{
    /// <summary>生成图像宽度上限（像素），防止误填超大值耗尽内存。</summary>
    private const int MaxDimension = 8192;

    /// <summary>模拟输出图像宽度（像素）。</summary>
    [NodeParameter] public int Width { get; set; } = 640;

    /// <summary>模拟输出图像高度（像素）。</summary>
    [NodeParameter] public int Height { get; set; } = 480;

    /// <summary>模拟图案类型（渐变 / 棋盘格 / 同心圆 / 纯色）。</summary>
    [NodeParameter] public Camera2DPattern Pattern { get; set; } = Camera2DPattern.Gradient;

    /// <summary>棋盘格方块边长（像素），仅 <see cref="Camera2DPattern.Checkerboard"/> 生效。</summary>
    [NodeParameter] public int CheckerSize { get; set; } = 40;

    /// <summary>随机种子：驱动叠加噪声与纯色取色，便于复现。</summary>
    [NodeParameter] public int NoiseSeed { get; set; } = 0;

    /// <summary>叠加高斯噪声强度（0 = 无噪声；标准差，单位灰阶）。</summary>
    [NodeParameter] public double NoiseAmplitude { get; set; } = 0.0;

    public override IReadOnlyList<PortDescriptor> InputPorts => [];

    public override IReadOnlyList<PortDescriptor> OutputPorts =>
        [new("Image", typeof(byte[]), PortDirection.Output)];

    /// <summary>
    /// 参数校验：宽高须在 <c>[1, MaxDimension]</c> 内。
    /// 注意：当前执行引擎未调用 <see cref="Validate"/>，此方法仅用于契约与单元测试；
    /// 运行时校验由 <see cref="ExecuteAsync"/> 开头承担。
    /// </summary>
    public override ValidationResult Validate()
    {
        if (Width is < 1 or > MaxDimension || Height is < 1 or > MaxDimension)
            return ValidationResult.Fail($"图像尺寸非法（宽高需在 1~{MaxDimension} 之间）");
        return ValidationResult.Success;
    }

    public override Task ExecuteAsync(INodeExecutionContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (Width is < 1 or > MaxDimension || Height is < 1 or > MaxDimension)
        {
            context.LogError($"图像尺寸非法（宽高需在 1~{MaxDimension} 之间）");
            return Task.CompletedTask;
        }

        // 数据流输出：合成一帧模拟图像并以 PNG 字节送往 Image 端口（下游算子据此连线处理）。
        // 注意：此节点为「模拟相机」，只往数据流产出一帧，绝不启动实时摄像头采集旁路——
        // 否则后台采集循环会以 ~15fps 持续覆写共享的 ImageOutput，把下游算子的处理结果顶掉。
        try
        {
            var png = GenerateFrame();
            context.SetOutput("Image", png);
            context.LogInfo($"已生成模拟图像 {Width}x{Height}（{Pattern}），{png.Length} 字节");
        }
        catch (Exception ex)
        {
            context.LogError($"模拟图像生成失败: {ex.Message}");
            return Task.CompletedTask;
        }

        return Task.CompletedTask;
    }

    /// <summary>按当前参数合成一帧模拟图像并编码为 PNG 字节。</summary>
    private byte[] GenerateFrame()
    {
        using var mat = new Mat(Height, Width, MatType.CV_8UC3, Scalar.All(0));

        switch (Pattern)
        {
            case Camera2DPattern.Gradient:
                DrawGradient(mat);
                break;
            case Camera2DPattern.Checkerboard:
                DrawCheckerboard(mat);
                break;
            case Camera2DPattern.Circles:
                DrawCircles(mat);
                break;
            case Camera2DPattern.Solid:
                DrawSolid(mat);
                break;
        }

        if (NoiseAmplitude > 0)
            AddNoise(mat);

        Cv2.ImEncode(".png", mat, out var buffer);
        return buffer;
    }

    /// <summary>水平方向 0→255 的灰度渐变（三通道同值）。</summary>
    private void DrawGradient(Mat mat)
    {
        for (var x = 0; x < Width; x++)
        {
            var v = (byte)(Width <= 1 ? 0 : 255.0 * x / (Width - 1));
            Cv2.Line(mat, new Point(x, 0), new Point(x, Height - 1), Scalar.All(v));
        }
    }

    /// <summary>黑白棋盘格，方块边长由 <see cref="CheckerSize"/> 决定（至少 1）。</summary>
    private void DrawCheckerboard(Mat mat)
    {
        var size = Math.Max(1, CheckerSize);
        for (var y = 0; y < Height; y++)
        {
            for (var x = 0; x < Width; x++)
            {
                var on = ((x / size) + (y / size)) % 2 == 0;
                if (on)
                    mat.Set(y, x, new Vec3b(255, 255, 255));
            }
        }
    }

    /// <summary>以画面中心为圆心绘制一组彩色同心圆靶标。</summary>
    private void DrawCircles(Mat mat)
    {
        var center = new Point(Width / 2, Height / 2);
        var maxRadius = (int)(Math.Min(Width, Height) * 0.48);
        var step = Math.Max(8, maxRadius / 12);
        Scalar[] palette =
        [
            new(200, 80, 60), new(60, 180, 90), new(70, 120, 220), new(40, 200, 220),
        ];
        var idx = 0;
        for (var r = maxRadius; r > 0; r -= step, idx++)
            Cv2.Circle(mat, center, r, palette[idx % palette.Length], thickness: -1);
    }

    /// <summary>纯色填充，颜色由 <see cref="NoiseSeed"/> 派生（可复现）。</summary>
    private void DrawSolid(Mat mat)
    {
        var rng = new Random(NoiseSeed);
        var color = new Scalar(rng.Next(256), rng.Next(256), rng.Next(256));
        mat.SetTo(color);
    }

    /// <summary>叠加零均值高斯噪声，标准差为 <see cref="NoiseAmplitude"/>（灰阶），种子可复现。</summary>
    private void AddNoise(Mat mat)
    {
        using var noise = new Mat(mat.Size(), MatType.CV_8UC3);
        var rng = new OpenCvSharp.RNG((ulong)(uint)NoiseSeed);
        rng.Fill(noise, DistributionType.Normal, Scalar.All(0), Scalar.All(NoiseAmplitude));
        Cv2.Add(mat, noise, mat);
    }
}
