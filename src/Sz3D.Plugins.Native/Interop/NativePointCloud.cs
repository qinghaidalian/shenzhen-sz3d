using System.Runtime.InteropServices;

namespace Sz3D.Plugins.Native.Interop;

/// <summary><c>sz3d_point_cloud</c>（80 字节，SOA）。可选组 R/G/B、NX/NY/NZ 三者同时为 0 或同时非 0。</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct NativePointCloud
{
    /// <summary>点数。</summary>
    public long Count;
    /// <summary><c>const float* x</c>。</summary>
    public nint X;
    /// <summary><c>const float* y</c>。</summary>
    public nint Y;
    /// <summary><c>const float* z</c>。</summary>
    public nint Z;
    /// <summary><c>const uint8_t* r</c>（可选）。</summary>
    public nint R;
    /// <summary><c>const uint8_t* g</c>（可选）。</summary>
    public nint G;
    /// <summary><c>const uint8_t* b</c>（可选）。</summary>
    public nint B;
    /// <summary><c>const float* nx</c>（可选）。</summary>
    public nint NX;
    /// <summary><c>const float* ny</c>（可选）。</summary>
    public nint NY;
    /// <summary><c>const float* nz</c>（可选）。</summary>
    public nint NZ;
}
