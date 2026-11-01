using OpenCvSharp;
using Sz3D.Plugins.Native.Interop;

namespace Sz3D.Plugins.Native.Marshalling;

/// <summary>
/// 图像端口（编码的 PNG/JPG/BMP <c>byte[]</c>）与 ABI 原始像素（<see cref="NativeImage"/>）之间的转换（D4.1）。
/// 以后图像端口改为原始像素类型时，只需改这一处。
/// </summary>
internal static class NativeImageCodec
{
    /// <summary>把编码图像解码为 <see cref="Mat"/>（<see cref="ImreadModes.Unchanged"/>），并校验为 8 位 1/3/4 通道。</summary>
    /// <param name="encoded">编码图像字节。</param>
    /// <returns>解码后的 Mat，由调用方释放。</returns>
    /// <exception cref="NativeOperatorException">数据为空、无法解码或格式不受支持（状态 InputTypeMismatch）。</exception>
    public static Mat Decode(byte[] encoded)
    {
        ArgumentNullException.ThrowIfNull(encoded);
        if (encoded.Length == 0) throw new NativeOperatorException(NativeStatus.InputTypeMismatch, "图像数据为空");

        Mat mat;
        try
        {
            mat = Cv2.ImDecode(encoded, ImreadModes.Unchanged);
        }
        catch (OpenCVException ex)   // 转换为带状态码的异常，交给节点的失败路径记日志
        {
            throw new NativeOperatorException(NativeStatus.InputTypeMismatch, $"图像数据无法解码：{ex.Message}");
        }
        if (mat.Empty())
        {
            mat.Dispose();
            throw new NativeOperatorException(NativeStatus.InputTypeMismatch, "图像数据无法解码");
        }
        try
        {
            _ = ToNativeImage(mat);
        }
        catch (NativeOperatorException)
        {
            mat.Dispose();   // 只释放刚解码的 Mat，原异常（含文案）原样抛出，日志由节点失败路径记录
            throw;
        }
        return mat;
    }

    /// <summary>用 Mat 的像素缓冲构造 <see cref="NativeImage"/>（不拷贝）。只支持 8 位 1/3/4 通道。</summary>
    /// <param name="mat">像素来源；调用期间及原生执行期间须保持存活。</param>
    /// <returns>指向 Mat 像素的原生图像描述。</returns>
    /// <exception cref="NativeOperatorException">格式不受支持（状态 InputTypeMismatch）。</exception>
    public static NativeImage ToNativeImage(Mat mat)
    {
        ArgumentNullException.ThrowIfNull(mat);
        var depth = mat.Depth();
        var channels = mat.Channels();
        if (depth != MatType.CV_8U || channels is not (1 or 3 or 4))
        {
            throw new NativeOperatorException(
                NativeStatus.InputTypeMismatch,
                $"C++ 算子仅支持 8 位 1/3/4 通道图像（实际：{DepthName(depth)}/{channels}）");
        }
        var step = mat.Step();
        if (step > int.MaxValue || step * mat.Rows > int.MaxValue)
            throw new NativeOperatorException(NativeStatus.InputTypeMismatch, "图像尺寸过大");

        return new NativeImage
        {
            Width = mat.Cols,
            Height = mat.Rows,
            StrideBytes = (int)step,
            Format = (int)(channels switch { 1 => NativeImageFormat.Gray8, 3 => NativeImageFormat.Bgr8, _ => NativeImageFormat.Bgra8 }),
            Data = mat.Data,
        };
    }

    /// <summary>把（已由 <see cref="NativeOutputReader"/> 校验过的）原生像素包装为 Mat 并编码为 PNG。</summary>
    /// <param name="image">原生图像；指针在调用期间有效。</param>
    /// <returns>PNG 字节。</returns>
    public static byte[] EncodePng(in NativeImage image)
    {
        var type = (NativeImageFormat)image.Format switch
        {
            NativeImageFormat.Gray8 => MatType.CV_8UC1,
            NativeImageFormat.Bgr8 => MatType.CV_8UC3,
            _ => MatType.CV_8UC4,
        };
        using var mat = Mat.FromPixelData(image.Height, image.Width, type, image.Data, image.StrideBytes);
        Cv2.ImEncode(".png", mat, out var png);
        return png;
    }

    /// <summary>格式对应的通道数；未知格式返回 0。</summary>
    /// <param name="format">格式整数值。</param>
    /// <returns>通道数。</returns>
    public static int ChannelsOf(int format) => (NativeImageFormat)format switch
    {
        NativeImageFormat.Gray8 => 1,
        NativeImageFormat.Bgr8 => 3,
        NativeImageFormat.Bgra8 => 4,
        _ => 0,
    };

    private static string DepthName(int depth) => depth switch
    {
        MatType.CV_8U => "8U",
        MatType.CV_8S => "8S",
        MatType.CV_16U => "16U",
        MatType.CV_16S => "16S",
        MatType.CV_32S => "32S",
        MatType.CV_32F => "32F",
        MatType.CV_64F => "64F",
        _ => depth.ToString(System.Globalization.CultureInfo.InvariantCulture),
    };
}
