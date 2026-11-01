using System.Buffers;
using System.Runtime.InteropServices;
using System.Text;

namespace Sz3D.Plugins.Native.Interop;

/// <summary>
/// 以 NUL 结尾的 UTF-8 临时缓冲，用于向原生传入参数字符串。调用方用 <c>stackalloc byte[StackLimit]</c> 提供栈空间；
/// 编码后（含 NUL）不超过该空间时直接使用，否则从 <see cref="ArrayPool{T}"/> 租用，Dispose 时归还。
/// 用法：<c>fixed (byte* p = buffer)</c>。
/// </summary>
internal ref struct Utf8Buffer
{
    /// <summary>建议的栈缓冲大小（字节）。</summary>
    public const int StackLimit = 512;

    private byte[]? _rented;
    private readonly Span<byte> _bytes;

    /// <summary>把 <paramref name="value"/> 编码为 UTF-8 并补 NUL。</summary>
    /// <param name="value">要编码的字符串。</param>
    /// <param name="stackBuffer">调用方提供的栈缓冲。</param>
    public Utf8Buffer(string value, Span<byte> stackBuffer)
    {
        ArgumentNullException.ThrowIfNull(value);
        var length = Encoding.UTF8.GetByteCount(value) + 1;
        if (length <= stackBuffer.Length)
        {
            _rented = null;
            _bytes = stackBuffer[..length];
        }
        else
        {
            _rented = ArrayPool<byte>.Shared.Rent(length);
            _bytes = _rented.AsSpan(0, length);
        }
        var written = Encoding.UTF8.GetBytes(value, _bytes);
        _bytes[written] = 0;
    }

    /// <summary>供 <c>fixed</c> 语句取首字节地址。</summary>
    /// <returns>首字节引用。</returns>
    public readonly ref byte GetPinnableReference() => ref MemoryMarshal.GetReference(_bytes);

    /// <summary>归还租用的数组（如有）。</summary>
    public void Dispose()
    {
        if (_rented is null) return;
        ArrayPool<byte>.Shared.Return(_rented);
        _rented = null;
    }
}
