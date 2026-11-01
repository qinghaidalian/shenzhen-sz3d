using System.Runtime.InteropServices;

namespace Sz3D.Plugins.Native.Interop;

/// <summary><c>sz3d_image</c>（24 字节）。</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct NativeImage
{
    /// <summary>宽（像素）。</summary>
    public int Width;
    /// <summary>高（像素）。</summary>
    public int Height;
    /// <summary>行步长（字节），不小于 Width × 通道数。</summary>
    public int StrideBytes;
    /// <summary><see cref="NativeImageFormat"/> 的整数值。</summary>
    public int Format;
    /// <summary><c>const uint8_t* data</c>。</summary>
    public nint Data;
}
