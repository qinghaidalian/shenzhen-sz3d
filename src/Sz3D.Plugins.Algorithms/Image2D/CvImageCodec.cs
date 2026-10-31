using OpenCvSharp;

namespace Sz3D.Plugins.Algorithms.Image2D;

/// <summary>
/// 基于 OpenCvSharp 的 2D 图像编解码辅助类。
/// 画布端口间的图像以「编码后的文件字节」（PNG/JPEG/BMP 等）传递，
/// 本类负责在编码字节与 <see cref="Mat"/> 之间转换，处理结果统一编码为 PNG（无损）。
/// </summary>
internal static class CvImageCodec
{
    /// <summary>把编码图像字节解码为 8 位 <see cref="Mat"/>（单通道灰度或三通道 BGR，Alpha 通道丢弃）。</summary>
    /// <param name="bytes">编码后的图像文件字节。</param>
    /// <returns>解码得到的图像，调用方负责释放；输入为空或无法解码时返回 <c>null</c>。</returns>
    public static Mat? Decode(byte[]? bytes)
    {
        if (bytes is null || bytes.Length == 0) return null;

        var mat = Cv2.ImDecode(bytes, ImreadModes.AnyColor);
        if (mat.Empty())
        {
            mat.Dispose();
            return null;
        }
        return mat;
    }

    /// <summary>把图像编码为 PNG 字节。</summary>
    /// <param name="image">待编码图像。</param>
    /// <returns>PNG 文件字节。</returns>
    /// <exception cref="InvalidOperationException">OpenCV 编码失败时抛出。</exception>
    public static byte[] EncodePng(Mat image)
    {
        ArgumentNullException.ThrowIfNull(image);
        if (!Cv2.ImEncode(".png", image, out var buffer))
            throw new InvalidOperationException("PNG 编码失败。");
        return buffer;
    }

    /// <summary>把源图像转换为单通道灰度图写入 <paramref name="destination"/>；输入已是单通道时直接复制。</summary>
    /// <param name="source">1、3 或 4 通道的源图像。</param>
    /// <param name="destination">接收结果的图像，由调用方分配并释放。</param>
    public static void ToGray(Mat source, Mat destination)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(destination);
        var channels = source.Channels();
        if (channels == 1)
        {
            source.CopyTo(destination);
            return;
        }

        Cv2.CvtColor(source, destination, channels == 4 ? ColorConversionCodes.BGRA2GRAY : ColorConversionCodes.BGR2GRAY);
    }

    /// <summary>把核尺寸规整为不小于 <paramref name="min"/> 的奇数。</summary>
    /// <param name="size">用户配置的核尺寸。</param>
    /// <param name="min">允许的最小核尺寸。</param>
    /// <returns>规整后的奇数核尺寸。</returns>
    public static int OddKernel(int size, int min)
    {
        var k = Math.Max(size, min);
        return k % 2 == 0 ? k + 1 : k;
    }
}
