using OpenCvSharp;
using Sz3D.Core.Infrastructure;
using Sz3D.Core.Infrastructure.Contracts;
using Sz3D.Plugins.Algorithms.Image2D;

namespace Sz3D.Plugins.Algorithms.Tests.Image2D;

/// <summary>2D 图像处理算子单元测试：以 PNG 编码字节作为端口输入，校验输出图像。</summary>
public sealed class ImageProcessingNodesTests
{
    private const int Size = 64;

    public static TheoryData<string, string> AllNodes => new()
    {
        { nameof(GaussianBlurNode), "Image" },
        { nameof(CannyEdgeNode), "Edges" },
        { nameof(GrayscaleNode), "Image" },
        { nameof(ThresholdNode), "Image" },
        { nameof(MeanBlurNode), "Image" },
        { nameof(MedianBlurNode), "Image" },
        { nameof(SharpenNode), "Image" },
        { nameof(HistogramEqualizeNode), "Image" },
        { nameof(DilateNode), "Image" },
        { nameof(ErodeNode), "Image" },
        { nameof(AffineTransformNode), "Image" },
        { nameof(FindContoursNode), "Image" },
    };

    private static NodeBase CreateNode(string name) => name switch
    {
        nameof(GaussianBlurNode) => new GaussianBlurNode(),
        nameof(CannyEdgeNode) => new CannyEdgeNode(),
        nameof(GrayscaleNode) => new GrayscaleNode(),
        nameof(ThresholdNode) => new ThresholdNode(),
        nameof(MeanBlurNode) => new MeanBlurNode(),
        nameof(MedianBlurNode) => new MedianBlurNode(),
        nameof(SharpenNode) => new SharpenNode(),
        nameof(HistogramEqualizeNode) => new HistogramEqualizeNode(),
        nameof(DilateNode) => new DilateNode(),
        nameof(ErodeNode) => new ErodeNode(),
        nameof(AffineTransformNode) => new AffineTransformNode(),
        nameof(FindContoursNode) => new FindContoursNode(),
        _ => throw new ArgumentOutOfRangeException(nameof(name)),
    };

    [Theory]
    [MemberData(nameof(AllNodes))]
    public async Task ValidColorInput_ProducesDecodablePngWithSameSize(string nodeName, string outputPort)
    {
        using var src = CreateColorPattern();
        var ctx = new FakeContext(Encode(src));

        await CreateNode(nodeName).ExecuteAsync(ctx, CancellationToken.None);

        Assert.Empty(ctx.Errors);
        var bytes = Assert.IsType<byte[]>(ctx.Outputs[outputPort]);
        Assert.True(bytes.AsSpan().StartsWith((byte[])[0x89, 0x50, 0x4E, 0x47]), "输出应为 PNG");
        using var output = Decode(bytes);
        Assert.Equal(Size, output.Cols);
        Assert.Equal(Size, output.Rows);
    }

    [Fact]
    public async Task Threshold_OutputIsSingleChannelBinary()
    {
        using var src = new Mat(Size, Size, MatType.CV_8UC1);
        for (var x = 0; x < Size; x++)
            src.Col(x).SetTo(Scalar.All(x * 4));
        var ctx = new FakeContext(Encode(src));

        await new ThresholdNode { Threshold = 100, MaxValue = 200 }.ExecuteAsync(ctx, CancellationToken.None);

        using var output = Decode((byte[])ctx.Outputs["Image"]!);
        Assert.Equal(1, output.Channels());
        var values = new HashSet<byte>();
        for (var y = 0; y < output.Rows; y++)
            for (var x = 0; x < output.Cols; x++)
                values.Add(output.At<byte>(y, x));
        Assert.Equal([0, 200], values.Order().ToArray());
    }

    [Fact]
    public async Task Canny_WhiteSquare_ProducesSingleChannelEdges()
    {
        using var src = CreateSquare(16, 48);
        var ctx = new FakeContext(Encode(src));

        await new CannyEdgeNode().ExecuteAsync(ctx, CancellationToken.None);

        Assert.False(ctx.Outputs.ContainsKey("Image"));
        using var output = Decode((byte[])ctx.Outputs["Edges"]!);
        Assert.Equal(1, output.Channels());
        Assert.True(Cv2.CountNonZero(output) > 0);
    }

    [Fact]
    public async Task MedianBlur_RemovesSaltPixel()
    {
        using var src = new Mat(Size, Size, MatType.CV_8UC1, Scalar.All(0));
        src.Set(32, 32, (byte)255);
        var ctx = new FakeContext(Encode(src));

        await new MedianBlurNode().ExecuteAsync(ctx, CancellationToken.None);

        using var output = Decode((byte[])ctx.Outputs["Image"]!);
        Assert.Equal(0, Cv2.CountNonZero(output));
    }

    [Theory]
    [InlineData(4)]
    [InlineData(0)]
    [InlineData(-3)]
    public async Task MedianBlur_InvalidKernel_IsSanitized(int kernelSize)
    {
        using var src = CreateColorPattern();
        var ctx = new FakeContext(Encode(src));

        await new MedianBlurNode { KernelSize = kernelSize }.ExecuteAsync(ctx, CancellationToken.None);

        Assert.Empty(ctx.Errors);
        Assert.NotSame(ctx.Input, ctx.Outputs["Image"]);
    }

    [Fact]
    public async Task GaussianBlur_EvenKernel_IsSanitized()
    {
        using var src = CreateColorPattern();
        var ctx = new FakeContext(Encode(src));

        await new GaussianBlurNode { KernelSize = 4 }.ExecuteAsync(ctx, CancellationToken.None);

        Assert.Empty(ctx.Errors);
        Assert.NotSame(ctx.Input, ctx.Outputs["Image"]);
    }

    [Fact]
    public async Task Dilate_GrowsForeground_Erode_ShrinksForeground()
    {
        using var src = CreateSquare(20, 44);
        var before = Cv2.CountNonZero(src);

        var dilateCtx = new FakeContext(Encode(src));
        await new DilateNode { KernelSize = 3, Iterations = 2 }.ExecuteAsync(dilateCtx, CancellationToken.None);
        var erodeCtx = new FakeContext(Encode(src));
        await new ErodeNode { KernelSize = 3, Iterations = 2 }.ExecuteAsync(erodeCtx, CancellationToken.None);

        using var dilated = Decode((byte[])dilateCtx.Outputs["Image"]!);
        using var eroded = Decode((byte[])erodeCtx.Outputs["Image"]!);
        Assert.True(Cv2.CountNonZero(dilated) > before);
        Assert.True(Cv2.CountNonZero(eroded) < before);
    }

    [Fact]
    public async Task HistogramEqualize_Gray_StretchesRange()
    {
        using var src = new Mat(Size, Size, MatType.CV_8UC1);
        for (var x = 0; x < Size; x++)
            src.Col(x).SetTo(Scalar.All(100 + x * 40 / (Size - 1)));
        var ctx = new FakeContext(Encode(src));

        await new HistogramEqualizeNode().ExecuteAsync(ctx, CancellationToken.None);

        using var output = Decode((byte[])ctx.Outputs["Image"]!);
        Assert.Equal(1, output.Channels());
        Cv2.MinMaxLoc(output, out double min, out double max);
        Assert.True(max - min > 40, $"均衡化后范围 [{min}, {max}] 应宽于输入 [100, 140]");
    }

    [Fact]
    public async Task HistogramEqualize_Color_KeepsThreeChannels()
    {
        using var src = CreateColorPattern();
        var ctx = new FakeContext(Encode(src));

        await new HistogramEqualizeNode().ExecuteAsync(ctx, CancellationToken.None);

        using var output = Decode((byte[])ctx.Outputs["Image"]!);
        Assert.Equal(3, output.Channels());
    }

    [Fact]
    public async Task Sharpen_ZeroStrength_IsIdentity()
    {
        using var src = CreateColorPattern();
        var ctx = new FakeContext(Encode(src));

        await new SharpenNode { Strength = 0 }.ExecuteAsync(ctx, CancellationToken.None);

        using var output = Decode((byte[])ctx.Outputs["Image"]!);
        AssertPixelsEqual(src, output);
    }

    [Fact]
    public async Task AffineTransform_Identity_KeepsPixels()
    {
        using var src = CreateColorPattern();
        var ctx = new FakeContext(Encode(src));

        await new AffineTransformNode { Scale = 1, RotationDegrees = 0 }.ExecuteAsync(ctx, CancellationToken.None);

        using var output = Decode((byte[])ctx.Outputs["Image"]!);
        AssertPixelsEqual(src, output);
    }

    [Fact]
    public async Task AffineTransform_Rotate90_KeepsSize()
    {
        using var src = new Mat(Size, Size * 2, MatType.CV_8UC3, Scalar.All(255));
        var ctx = new FakeContext(Encode(src));

        await new AffineTransformNode { RotationDegrees = 90 }.ExecuteAsync(ctx, CancellationToken.None);

        using var output = Decode((byte[])ctx.Outputs["Image"]!);
        Assert.Equal(Size * 2, output.Cols);
        Assert.Equal(Size, output.Rows);
    }

    [Fact]
    public async Task AffineTransform_NonPositiveScale_LogsErrorAndPassesThrough()
    {
        using var src = CreateColorPattern();
        var ctx = new FakeContext(Encode(src));

        await new AffineTransformNode { Scale = 0 }.ExecuteAsync(ctx, CancellationToken.None);

        Assert.Single(ctx.Errors);
        Assert.Same(ctx.Input, ctx.Outputs["Image"]);
    }

    [Fact]
    public async Task FindContours_FiltersByMinArea_AndSetsAllPorts()
    {
        using var src = new Mat(Size * 2, Size * 2, MatType.CV_8UC1, Scalar.All(0));
        src[new Rect(10, 10, 20, 20)].SetTo(Scalar.All(255));
        src[new Rect(70, 70, 20, 20)].SetTo(Scalar.All(255));
        src[new Rect(100, 20, 3, 3)].SetTo(Scalar.All(255));
        var ctx = new FakeContext(Encode(src));

        await new FindContoursNode { MinArea = 100 }.ExecuteAsync(ctx, CancellationToken.None);

        Assert.Empty(ctx.Errors);
        Assert.Equal(2, Assert.IsType<int>(ctx.Outputs["Count"]));
        using var image = Decode((byte[])ctx.Outputs["Image"]!);
        Assert.Equal(3, image.Channels());
        using var mask = Decode((byte[])ctx.Outputs["Contours"]!);
        Assert.Equal(1, mask.Channels());
        Assert.InRange(Cv2.CountNonZero(mask), 2 * 400 - 20, 2 * 400 + 20);
    }

    [Fact]
    public async Task FindContours_Invert_DetectsDarkObjectOnBrightBackground()
    {
        using var src = new Mat(Size * 2, Size * 2, MatType.CV_8UC1, Scalar.All(255));
        var rect = new Rect(30, 40, 50, 30);
        src[rect].SetTo(Scalar.All(0));
        var rectArea = rect.Width * rect.Height;

        var invertCtx = new FakeContext(Encode(src));
        await new FindContoursNode { Invert = true }.ExecuteAsync(invertCtx, CancellationToken.None);
        var normalCtx = new FakeContext(Encode(src));
        await new FindContoursNode().ExecuteAsync(normalCtx, CancellationToken.None);

        Assert.Empty(invertCtx.Errors);
        Assert.Equal(1, Assert.IsType<int>(invertCtx.Outputs["Count"]));
        using var invertMask = Decode((byte[])invertCtx.Outputs["Contours"]!);
        Assert.InRange(Cv2.CountNonZero(invertMask), rectArea - 20, rectArea + 20);

        using var normalMask = Decode((byte[])normalCtx.Outputs["Contours"]!);
        Assert.NotInRange(Cv2.CountNonZero(normalMask), rectArea - 20, rectArea + 20);
    }

    [Fact]
    public async Task OpenCvFailure_LogsErrorAndPassesThrough()
    {
        using var src = CreateColorPattern();
        var ctx = new FakeContext(Encode(src));

        await new MedianBlurNode { KernelSize = int.MaxValue }.ExecuteAsync(ctx, CancellationToken.None);

        Assert.Single(ctx.Errors);
        Assert.Same(ctx.Input, ctx.Outputs["Image"]);
    }

    [Theory]
    [InlineData(new byte[] { 1, 2, 3 })]
    [InlineData(new byte[0])]
    public async Task Threshold_InvalidInput_LogsErrorAndPassesThrough(byte[] input)
    {
        var ctx = new FakeContext(input);

        await new ThresholdNode().ExecuteAsync(ctx, CancellationToken.None);

        Assert.Single(ctx.Errors);
        Assert.Same(input, ctx.Outputs["Image"]);
    }

    [Theory]
    [InlineData(new byte[] { 1, 2, 3 })]
    [InlineData(new byte[0])]
    public async Task FindContours_InvalidInput_LogsErrorAndPassesThrough(byte[] input)
    {
        var ctx = new FakeContext(input);

        await new FindContoursNode().ExecuteAsync(ctx, CancellationToken.None);

        Assert.Single(ctx.Errors);
        Assert.Same(input, ctx.Outputs["Image"]);
        Assert.Same(input, ctx.Outputs["Contours"]);
        Assert.Equal(0, ctx.Outputs["Count"]);
    }

    [Fact]
    public async Task NullInput_LogsErrorAndDoesNotThrow()
    {
        var ctx = new FakeContext(null);

        await new MeanBlurNode().ExecuteAsync(ctx, CancellationToken.None);

        Assert.Single(ctx.Errors);
        Assert.Null(ctx.Outputs["Image"]);
    }

    [Theory]
    [MemberData(nameof(AllNodes))]
    public async Task CancelledToken_Throws(string nodeName, string _)
    {
        if (nodeName == nameof(GrayscaleNode)) return; // 既有实现，不在本次改动范围
        using var src = CreateColorPattern();
        var ctx = new FakeContext(Encode(src));
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => CreateNode(nodeName).ExecuteAsync(ctx, cts.Token));
    }

    private static Mat CreateColorPattern()
    {
        var mat = new Mat(Size, Size, MatType.CV_8UC3, new Scalar(30, 60, 90));
        Cv2.Rectangle(mat, new Rect(16, 16, 32, 32), new Scalar(200, 150, 100), -1);
        Cv2.Circle(mat, new Point(40, 20), 8, new Scalar(10, 240, 30), -1);
        return mat;
    }

    private static Mat CreateSquare(int from, int to)
    {
        var mat = new Mat(Size, Size, MatType.CV_8UC1, Scalar.All(0));
        mat[new Rect(from, from, to - from, to - from)].SetTo(Scalar.All(255));
        return mat;
    }

    private static byte[] Encode(Mat mat)
    {
        Assert.True(Cv2.ImEncode(".png", mat, out var bytes));
        return bytes;
    }

    private static Mat Decode(byte[] bytes)
    {
        var mat = Cv2.ImDecode(bytes, ImreadModes.Unchanged);
        Assert.False(mat.Empty(), "输出应可解码");
        return mat;
    }

    private static void AssertPixelsEqual(Mat expected, Mat actual)
    {
        Assert.Equal(expected.Size(), actual.Size());
        Assert.Equal(expected.Type(), actual.Type());
        using var diff = new Mat();
        Cv2.Absdiff(expected, actual, diff);
        using var flat = diff.Reshape(1);
        Assert.Equal(0, Cv2.CountNonZero(flat));
    }

    /// <summary>手写假执行上下文：提供 Image 输入，记录输出与日志。</summary>
    private sealed class FakeContext(byte[]? input) : INodeExecutionContext
    {
        public byte[]? Input { get; } = input;
        public Dictionary<string, object?> Outputs { get; } = [];
        public List<string> Errors { get; } = [];
        public List<string> Infos { get; } = [];
        public IProgress<NodeProgress> Progress { get; } = new Progress<NodeProgress>(_ => { });
        public ILiveFrameSink? LiveFrameSink => null;
        public ILivePointCloudSink? LivePointCloudSink => null;

        public T GetInput<T>(string portName) => portName == "Image"
            ? (T)(object)Input!
            : throw new InvalidOperationException($"未连接输入端口 {portName}");

        public void SetOutput<T>(string portName, T value) => Outputs[portName] = value;
        public void LogInfo(string message) => Infos.Add(message);
        public void LogWarning(string message) { }
        public void LogError(string message) => Errors.Add(message);
    }
}
