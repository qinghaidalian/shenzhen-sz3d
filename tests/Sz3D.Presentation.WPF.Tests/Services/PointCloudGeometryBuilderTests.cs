using Sz3D.Presentation.WPF.Services;

namespace Sz3D.Presentation.WPF.Tests.Services;

public sealed class PointCloudGeometryBuilderTests
{
    [Fact]
    public void ComputeNormalization_EmptyCount_ReturnsIdentity()
    {
        var (minX, minY, minZ, scale) = PointCloudGeometryBuilder.ComputeNormalization(
            [], [], [], 0);

        Assert.Equal(0f, minX);
        Assert.Equal(0f, minY);
        Assert.Equal(0f, minZ);
        Assert.Equal(1f, scale);
    }

    [Fact]
    public void ComputeNormalization_UnitCube_ScalesSpanToNinetyPercent()
    {
        // X 跨度 2（最大跨度），归一化缩放应为 0.9 / 2 = 0.45。
        float[] xs = [-1f, 1f];
        float[] ys = [0f, 0.5f];
        float[] zs = [0f, 0.25f];

        var (minX, minY, minZ, scale) = PointCloudGeometryBuilder.ComputeNormalization(xs, ys, zs, 2);

        Assert.Equal(-1f, minX);
        Assert.Equal(0f, minY);
        Assert.Equal(0f, minZ);
        Assert.Equal(0.45f, scale, 5);
    }

    [Fact]
    public void ComputeNormalization_DegenerateSpan_UsesUnitSpan()
    {
        // 所有点重合 → span 退化为 1，scale = 0.9。
        float[] xs = [3f, 3f, 3f];

        var (_, _, _, scale) = PointCloudGeometryBuilder.ComputeNormalization(xs, xs, xs, 3);

        Assert.Equal(0.9f, scale, 5);
    }

    [Theory]
    [InlineData((byte)0, 0f)]
    [InlineData((byte)255, 1f)]
    public void ByteToFloat_MapsFullRange(byte input, float expected)
    {
        Assert.Equal(expected, PointCloudGeometryBuilder.ByteToFloat(input), 5);
    }

    [Fact]
    public void ByteToFloat_MidValue_IsProportional()
    {
        Assert.Equal(128f / 255f, PointCloudGeometryBuilder.ByteToFloat(128), 5);
    }
}
