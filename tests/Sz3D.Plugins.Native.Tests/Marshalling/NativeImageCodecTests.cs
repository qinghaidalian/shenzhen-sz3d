using OpenCvSharp;
using Sz3D.Plugins.Native.Interop;
using Sz3D.Plugins.Native.Marshalling;

namespace Sz3D.Plugins.Native.Tests.Marshalling;

/// <summary>图像端口编码字节 ↔ ABI 原始像素的转换（D4.1）。</summary>
public sealed class NativeImageCodecTests
{
    private static byte[] EncodePng(Mat mat)
    {
        Cv2.ImEncode(".png", mat, out var png);
        return png;
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(3, 2)]
    [InlineData(4, 3)]
    public void Decode_8BitImages_MapsFormatAndStride(int channels, int format)
    {
        using var source = new Mat(2, 3, MatType.CV_8UC(channels), Scalar.All(77));
        using var decoded = NativeImageCodec.Decode(EncodePng(source));

        var image = NativeImageCodec.ToNativeImage(decoded);

        Assert.Equal(3, image.Width);
        Assert.Equal(2, image.Height);
        Assert.Equal(format, image.Format);   // Gray8=1 / Bgr8=2 / Bgra8=3
        Assert.True(image.StrideBytes >= 3 * channels);
        Assert.Equal((int)decoded.Step(), image.StrideBytes);
        Assert.NotEqual(0, image.Data);
    }

    [Fact]
    public void Decode_16BitImage_Throws()
    {
        using var source = new Mat(2, 2, MatType.CV_16UC1, Scalar.All(1000));
        var ex = Assert.Throws<NativeOperatorException>(() => NativeImageCodec.Decode(EncodePng(source)));
        Assert.Equal(NativeStatus.InputTypeMismatch, ex.Status);
        Assert.Contains("C++ 算子仅支持 8 位 1/3/4 通道图像（实际：16U/1）", ex.Message);
    }

    [Fact]
    public void ToNativeImage_TwoChannels_Throws()
    {
        using var mat = new Mat(2, 2, MatType.CV_8UC2, Scalar.All(1));
        var ex = Assert.Throws<NativeOperatorException>(() => NativeImageCodec.ToNativeImage(mat));
        Assert.Contains("（实际：8U/2）", ex.Message);
    }

    [Fact]
    public void Decode_EmptyOrGarbage_Throws()
    {
        Assert.Equal(NativeStatus.InputTypeMismatch, Assert.Throws<NativeOperatorException>(() => NativeImageCodec.Decode([])).Status);
        Assert.Contains("无法解码", Assert.Throws<NativeOperatorException>(() => NativeImageCodec.Decode([1, 2, 3, 4, 5])).Message);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(4)]
    public void PngRoundTrip_PreservesPixels(int channels)
    {
        using var source = new Mat(4, 5, MatType.CV_8UC(channels));
        Cv2.Randu(source, Scalar.All(0), Scalar.All(256));
        using var decoded = NativeImageCodec.Decode(EncodePng(source));
        var image = NativeImageCodec.ToNativeImage(decoded);

        var png = NativeImageCodec.EncodePng(image);

        using var back = Cv2.ImDecode(png, ImreadModes.Unchanged);
        Assert.Equal(channels, back.Channels());
        using var diff = new Mat();
        Cv2.Absdiff(source, back, diff);
        Assert.Equal(0, Cv2.CountNonZero(diff.Reshape(1)));
    }
}
