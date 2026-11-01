using System.Text;
using Sz3D.Core.Infrastructure.Models;
using Sz3D.Plugins.Native.Descriptors;
using Sz3D.Plugins.Native.Interop;

namespace Sz3D.Plugins.Native.Marshalling;

/// <summary>
/// 把已收集的托管输入转换为 ABI 输入（D4）。点云零拷贝（固定数组），图像解码为 Mat 后传像素指针，
/// 字符串转为以 NUL 结尾的 UTF-8 并固定。
/// </summary>
internal static class NativeInputMarshaller
{
    /// <summary>
    /// 构建输入。先校验所有点云（可选组按组判定、数组长度一致），全部通过后才固定任何数组（D4.2）。
    /// </summary>
    /// <param name="ports">输入端口（ABI 顺序）。</param>
    /// <param name="inputs">与端口一一对应的托管值；null 表示 NONE。运行时类型已由节点校验。</param>
    /// <returns>持有全部固定资源的输入容器，由调用方释放。</returns>
    /// <exception cref="NativeOperatorException">点云或图像输入不合法（状态 InputTypeMismatch）。</exception>
    public static PinnedInputs Marshal(IReadOnlyList<NativePort> ports, IReadOnlyList<object?> inputs)
    {
        ArgumentNullException.ThrowIfNull(ports);
        ArgumentNullException.ThrowIfNull(inputs);
        if (ports.Count != inputs.Count) throw new ArgumentException("输入个数与端口个数不一致", nameof(inputs));

        foreach (var input in inputs)
        {
            if (input is PointCloud cloud) Validate(cloud);
        }

        var pinned = new PinnedInputs(ports.Count);
        try
        {
            for (var i = 0; i < ports.Count; i++)
                pinned.Values[i] = ToNative(inputs[i], pinned);
            return pinned;
        }
        catch
        {
            pinned.Dispose();   // 只释放已固定的资源，原异常原样抛出，日志由节点失败路径记录
            throw;
        }
    }

    private static void Validate(PointCloud cloud)
    {
        var hasColor = GroupState(cloud.R, cloud.G, cloud.B);
        if (hasColor is null)
            throw new NativeOperatorException(NativeStatus.InputTypeMismatch, "点云颜色数组不完整（R/G/B 必须同时提供）");
        var hasNormals = GroupState(cloud.NX, cloud.NY, cloud.NZ);
        if (hasNormals is null)
            throw new NativeOperatorException(NativeStatus.InputTypeMismatch, "点云法向数组不完整（NX/NY/NZ 必须同时提供）");

        var n = cloud.X.Length;
        var consistent = cloud.Y.Length == n && cloud.Z.Length == n
            && (hasColor == false || (cloud.R!.Length == n && cloud.G!.Length == n && cloud.B!.Length == n))
            && (hasNormals == false || (cloud.NX!.Length == n && cloud.NY!.Length == n && cloud.NZ!.Length == n));
        if (!consistent) throw new NativeOperatorException(NativeStatus.InputTypeMismatch, "点云数组长度不一致");
    }

    /// <summary>三者全非 null → true，全 null → false，部分非 null → null（不完整）。</summary>
    private static bool? GroupState(Array? a, Array? b, Array? c)
    {
        var present = (a is not null ? 1 : 0) + (b is not null ? 1 : 0) + (c is not null ? 1 : 0);
        return present switch { 0 => false, 3 => true, _ => null };
    }

    private static NativeValue ToNative(object? value, PinnedInputs pinned)
    {
        var v = new NativeValue();
        switch (value)
        {
            case null:
                v.Type = (int)NativeValueType.None;
                break;
            case PointCloud cloud:
                v.Type = (int)NativeValueType.PointCloud;
                v.Cloud.Count = cloud.X.Length;
                v.Cloud.X = pinned.Pin(cloud.X);
                v.Cloud.Y = pinned.Pin(cloud.Y);
                v.Cloud.Z = pinned.Pin(cloud.Z);
                if (cloud.R is not null)
                {
                    v.Cloud.R = pinned.Pin(cloud.R);
                    v.Cloud.G = pinned.Pin(cloud.G);
                    v.Cloud.B = pinned.Pin(cloud.B);
                }
                if (cloud.NX is not null)
                {
                    v.Cloud.NX = pinned.Pin(cloud.NX);
                    v.Cloud.NY = pinned.Pin(cloud.NY);
                    v.Cloud.NZ = pinned.Pin(cloud.NZ);
                }
                break;
            case byte[] encoded:
                var mat = NativeImageCodec.Decode(encoded);
                pinned.Own(mat);
                v.Type = (int)NativeValueType.Image;
                v.Image = NativeImageCodec.ToNativeImage(mat);
                break;
            case double d:
                v.Type = (int)NativeValueType.Double;
                v.F64 = d;
                break;
            case int i:
                v.Type = (int)NativeValueType.Int;
                v.I64 = i;
                break;
            case bool b:
                v.Type = (int)NativeValueType.Bool;
                v.Boolean = b ? 1 : 0;
                break;
            case string s:
                var bytes = new byte[Encoding.UTF8.GetByteCount(s) + 1];   // 末尾保留的 0 即 NUL
                Encoding.UTF8.GetBytes(s, bytes);
                v.Type = (int)NativeValueType.String;
                v.Str = pinned.Pin(bytes);
                break;
            default:
                throw new NativeOperatorException(NativeStatus.InputTypeMismatch, $"不支持的输入类型 {value.GetType().Name}");
        }
        return v;
    }
}
