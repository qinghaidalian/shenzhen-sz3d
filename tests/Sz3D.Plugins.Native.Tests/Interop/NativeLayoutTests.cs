using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Sz3D.Plugins.Native.Interop;

namespace Sz3D.Plugins.Native.Tests.Interop;

/// <summary>托管结构体布局必须与 abi.h 的 static_assert 一致（80 / 24 / 88 字节，union 偏移 8）。</summary>
public sealed class NativeLayoutTests
{
    [Fact]
    public void Sizes_MatchAbi()
    {
        Assert.Equal(88, Unsafe.SizeOf<NativeValue>());
        Assert.Equal(80, Unsafe.SizeOf<NativePointCloud>());
        Assert.Equal(24, Unsafe.SizeOf<NativeImage>());
        Assert.Equal(88, Marshal.SizeOf<NativeValue>());
        Assert.Equal(80, Marshal.SizeOf<NativePointCloud>());
        Assert.Equal(24, Marshal.SizeOf<NativeImage>());
    }

    [Theory]
    [InlineData(nameof(NativeValue.Type), 0)]
    [InlineData(nameof(NativeValue.Reserved), 4)]
    [InlineData(nameof(NativeValue.Cloud), 8)]
    [InlineData(nameof(NativeValue.Image), 8)]
    [InlineData(nameof(NativeValue.F64), 8)]
    [InlineData(nameof(NativeValue.I64), 8)]
    [InlineData(nameof(NativeValue.Boolean), 8)]
    [InlineData(nameof(NativeValue.Str), 8)]
    public void NativeValue_FieldOffsets(string field, int offset) =>
        Assert.Equal(offset, (int)Marshal.OffsetOf<NativeValue>(field));

    [Theory]
    [InlineData(nameof(NativePointCloud.Count), 0)]
    [InlineData(nameof(NativePointCloud.X), 8)]
    [InlineData(nameof(NativePointCloud.Y), 16)]
    [InlineData(nameof(NativePointCloud.Z), 24)]
    [InlineData(nameof(NativePointCloud.R), 32)]
    [InlineData(nameof(NativePointCloud.G), 40)]
    [InlineData(nameof(NativePointCloud.B), 48)]
    [InlineData(nameof(NativePointCloud.NX), 56)]
    [InlineData(nameof(NativePointCloud.NY), 64)]
    [InlineData(nameof(NativePointCloud.NZ), 72)]
    public void NativePointCloud_FieldOffsets(string field, int offset) =>
        Assert.Equal(offset, (int)Marshal.OffsetOf<NativePointCloud>(field));

    [Theory]
    [InlineData(nameof(NativeImage.Width), 0)]
    [InlineData(nameof(NativeImage.Height), 4)]
    [InlineData(nameof(NativeImage.StrideBytes), 8)]
    [InlineData(nameof(NativeImage.Format), 12)]
    [InlineData(nameof(NativeImage.Data), 16)]
    public void NativeImage_FieldOffsets(string field, int offset) =>
        Assert.Equal(offset, (int)Marshal.OffsetOf<NativeImage>(field));
}
