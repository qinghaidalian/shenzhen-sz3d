using System.Runtime.InteropServices;

namespace Sz3D.Plugins.Native.Interop;

/// <summary>读取原生 UTF-8 字符串的有界工具。</summary>
internal static unsafe class NativeStrings
{
    /// <summary>
    /// 用标量循环在至多 <paramref name="maxBytes"/> 字节内查找 NUL，再拷贝为托管字符串。
    /// 刻意不用 <c>new ReadOnlySpan&lt;byte&gt;(p, maxBytes).IndexOf(0)</c>：对并不真有那么长的内存构造 span，
    /// 向量化搜索可能越过 NUL 读到未映射页。
    /// </summary>
    /// <param name="p">字符串首地址，不能为 null。</param>
    /// <param name="maxBytes">允许的最大字节数（不含 NUL）。</param>
    /// <param name="value">成功时为拷贝出的字符串。</param>
    /// <returns>在上限内找到 NUL 时为 true。</returns>
    public static bool TryRead(byte* p, int maxBytes, out string value)
    {
        var length = 0;
        while (length < maxBytes && p[length] != 0) length++;
        if (length == maxBytes)
        {
            value = "";
            return false;
        }
        value = Marshal.PtrToStringUTF8((nint)p, length);
        return true;
    }
}
