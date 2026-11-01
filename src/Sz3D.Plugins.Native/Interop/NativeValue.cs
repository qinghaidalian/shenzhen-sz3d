using System.Runtime.InteropServices;

namespace Sz3D.Plugins.Native.Interop;

/// <summary><c>sz3d_value</c>（88 字节）：类型标签 + 偏移 8 处的 union。</summary>
[StructLayout(LayoutKind.Explicit, Size = 88)]
internal struct NativeValue
{
    /// <summary><see cref="NativeValueType"/> 的整数值。</summary>
    [FieldOffset(0)] public int Type;
    /// <summary>保留，必须为 0。</summary>
    [FieldOffset(4)] public int Reserved;
    /// <summary>union：点云。</summary>
    [FieldOffset(8)] public NativePointCloud Cloud;
    /// <summary>union：图像。</summary>
    [FieldOffset(8)] public NativeImage Image;
    /// <summary>union：double。</summary>
    [FieldOffset(8)] public double F64;
    /// <summary>union：int64。</summary>
    [FieldOffset(8)] public long I64;
    /// <summary>union：bool（int32 0/1）。</summary>
    [FieldOffset(8)] public int Boolean;
    /// <summary>union：<c>const char*</c>（UTF-8，以 NUL 结尾）。</summary>
    [FieldOffset(8)] public nint Str;
}
