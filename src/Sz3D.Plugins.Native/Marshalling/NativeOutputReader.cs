using Sz3D.Core.Infrastructure.Models;
using Sz3D.Plugins.Native.Descriptors;
using Sz3D.Plugins.Native.Interop;

namespace Sz3D.Plugins.Native.Marshalling;

/// <summary>
/// 校验 <c>sz3d_get_output</c> 返回的值并拷贝为托管对象（D10.3“输出校验规则”）。
/// 所有检查都在任何指针读取、<c>Mat.FromPixelData</c>、<c>ImEncode</c>、<c>PtrToStringUTF8</c> 之前完成，乘法一律用 long。
/// 任一规则不满足时抛 <see cref="NativeOperatorException"/>（状态 Internal，消息 <c>C++ 算子输出 '{port}' 无效：{原因}</c>）。
/// </summary>
internal static unsafe class NativeOutputReader
{
    /// <summary>读取一个输出。</summary>
    /// <param name="port">声明的输出端口。</param>
    /// <param name="value">原生返回的值；其中的指针在调用期间有效。</param>
    /// <returns>托管值；NONE 返回 null。</returns>
    /// <exception cref="NativeOperatorException">输出不合法。</exception>
    public static object? Read(NativePort port, in NativeValue value)
    {
        ArgumentNullException.ThrowIfNull(port);
        if (value.Type == (int)NativeValueType.None) return null;
        if (value.Type != (int)port.ValueType)
            throw Invalid(port, $"类型 {TypeName(value.Type)} 与声明的 {port.ValueType} 不符");

        return port.ValueType switch
        {
            NativeValueType.PointCloud => ReadPointCloud(port, value.Cloud),
            NativeValueType.Image => ReadImage(port, value.Image),
            NativeValueType.Double => value.F64,
            NativeValueType.Int => value.I64 is >= int.MinValue and <= int.MaxValue
                ? (int)value.I64
                : throw Invalid(port, $"整数 {value.I64} 超出 Int32 范围"),
            NativeValueType.Bool => value.Boolean switch
            {
                0 => false,
                1 => true,
                _ => throw Invalid(port, $"布尔值 {value.Boolean} 非法"),
            },
            NativeValueType.String => ReadString(port, value.Str),
            _ => throw Invalid(port, $"类型 {TypeName(value.Type)} 与声明的 {port.ValueType} 不符"),
        };
    }

    private static PointCloud ReadPointCloud(NativePort port, in NativePointCloud c)
    {
        if (c.Count < 0 || c.Count > Array.MaxLength) throw Invalid(port, $"点数 {c.Count} 超出范围");
        // count == 0：直接构造空 X/Y/Z、可选组为 null 的点云，不读取任何指针
        if (c.Count == 0) return new PointCloud();

        if (c.X == 0 || c.Y == 0 || c.Z == 0) throw Invalid(port, "坐标指针为空");
        var color = Group(c.R, c.G, c.B);
        if (color is null) throw Invalid(port, "颜色数组不完整");
        var normals = Group(c.NX, c.NY, c.NZ);
        if (normals is null) throw Invalid(port, "法向数组不完整");

        var n = (int)c.Count;
        return new PointCloud
        {
            X = CopyFloats(c.X, n),
            Y = CopyFloats(c.Y, n),
            Z = CopyFloats(c.Z, n),
            R = color == true ? CopyBytes(c.R, n) : null,
            G = color == true ? CopyBytes(c.G, n) : null,
            B = color == true ? CopyBytes(c.B, n) : null,
            NX = normals == true ? CopyFloats(c.NX, n) : null,
            NY = normals == true ? CopyFloats(c.NY, n) : null,
            NZ = normals == true ? CopyFloats(c.NZ, n) : null,
        };
    }

    private static byte[] ReadImage(NativePort port, in NativeImage image)
    {
        if (image.Width <= 0 || image.Height <= 0) throw Invalid(port, $"宽高必须为正数（{image.Width}×{image.Height}）");
        var channels = NativeImageCodec.ChannelsOf(image.Format);
        if (channels == 0) throw Invalid(port, $"未知图像格式 {image.Format}");
        if (image.Data == 0) throw Invalid(port, "像素指针为空");
        if ((long)image.StrideBytes < (long)image.Width * channels)
            throw Invalid(port, $"步长 {image.StrideBytes} 小于 {image.Width}×{channels}");
        if ((long)image.StrideBytes * image.Height > int.MaxValue) throw Invalid(port, "图像尺寸过大");
        return NativeImageCodec.EncodePng(image);
    }

    private static string ReadString(NativePort port, nint str)
    {
        if (str == 0) throw Invalid(port, "字符串指针为空");
        return NativeStrings.TryRead((byte*)str, NativeAbiConstants.MaxStringBytes, out var text)
            ? text
            : throw Invalid(port, "字符串过长");
    }

    /// <summary>三个指针全非 0 → true，全 0 → false，部分非 0 → null。</summary>
    private static bool? Group(nint a, nint b, nint c)
    {
        var present = (a != 0 ? 1 : 0) + (b != 0 ? 1 : 0) + (c != 0 ? 1 : 0);
        return present switch { 0 => false, 3 => true, _ => null };
    }

    private static float[] CopyFloats(nint p, int n) => new ReadOnlySpan<float>((void*)p, n).ToArray();

    private static byte[] CopyBytes(nint p, int n) => new ReadOnlySpan<byte>((void*)p, n).ToArray();

    private static string TypeName(int type) =>
        Enum.IsDefined(typeof(NativeValueType), type) ? ((NativeValueType)type).ToString() : type.ToString(System.Globalization.CultureInfo.InvariantCulture);

    private static NativeOperatorException Invalid(NativePort port, string reason) =>
        new(NativeStatus.Internal, $"C++ 算子输出 '{port.Name}' 无效：{reason}");
}
