using System.Runtime.InteropServices;
using OpenCvSharp;
using Sz3D.Plugins.Native.Interop;

namespace Sz3D.Plugins.Native.Marshalling;

/// <summary>
/// 一次 <c>sz3d_execute</c> 的输入及其所依赖的托管资源：固定的数组（GCHandle）、解码出的 Mat、UTF-8 字符串缓冲。
/// Dispose 后 <see cref="Values"/> 中的指针全部失效。
/// </summary>
internal sealed class PinnedInputs : IDisposable
{
    private readonly List<GCHandle> _handles = [];
    private readonly List<Mat> _mats = [];
    private bool _disposed;

    /// <summary>创建指定输入数的容器，所有值初始为 NONE。</summary>
    /// <param name="count">输入个数。</param>
    public PinnedInputs(int count) => Values = new NativeValue[count];

    /// <summary>按描述符输入顺序排列的 ABI 值。</summary>
    public NativeValue[] Values { get; }

    /// <summary>固定一个数组并返回首元素地址；数组为 null 时返回 0。</summary>
    /// <param name="array">要固定的数组。</param>
    /// <returns>首元素地址或 0。</returns>
    public nint Pin(Array? array)
    {
        if (array is null) return 0;
        var handle = GCHandle.Alloc(array, GCHandleType.Pinned);
        _handles.Add(handle);
        return handle.AddrOfPinnedObject();
    }

    /// <summary>托管一个 Mat，使其像素缓冲在执行期间保持有效。</summary>
    /// <param name="mat">要托管的 Mat。</param>
    public void Own(Mat mat)
    {
        ArgumentNullException.ThrowIfNull(mat);
        _mats.Add(mat);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        foreach (var handle in _handles) handle.Free();
        _handles.Clear();
        foreach (var mat in _mats) mat.Dispose();
        _mats.Clear();
    }
}
