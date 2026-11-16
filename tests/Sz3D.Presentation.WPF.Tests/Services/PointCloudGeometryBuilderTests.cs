using HelixToolkit.SharpDX;
using HelixToolkit.Wpf.SharpDX;
using Sz3D.Core.Infrastructure.Models;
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
    public void Update_SkipsNonFiniteFirstPointAndKeepsValidGeometry()
    {
        var geometry = new PointGeometry3D();
        var model = new PointGeometryModel3D();
        var builder = new PointCloudGeometryBuilder();
        var cloud = new PointCloud
        {
            X = [float.NaN, 2f],
            Y = [float.NaN, 3f],
            Z = [float.NaN, 4f]
        };

        builder.Update(geometry, model, cloud, useFixedScale: false);

        Assert.NotNull(geometry.Positions);
        Assert.Single(geometry.Positions!);
        Assert.True(float.IsFinite(geometry.Positions![0].X));
        Assert.True(float.IsFinite(geometry.Positions![0].Y));
        Assert.True(float.IsFinite(geometry.Positions![0].Z));
    }

    [Fact]
    public void Update_AllNonFinitePoints_ClearsGeometryAndLogsWarning()
    {
        var geometry = new PointGeometry3D();
        var model = new PointGeometryModel3D();
        var logs = new List<(string Level, string Message)>();
        var builder = new PointCloudGeometryBuilder((level, message) => logs.Add((level, message)));
        var cloud = new PointCloud
        {
            X = [float.NaN, float.PositiveInfinity],
            Y = [1f, 2f],
            Z = [3f, 4f]
        };

        builder.Update(geometry, model, cloud, useFixedScale: false);

        Assert.NotNull(geometry.Positions);
        Assert.Empty(geometry.Positions!);
        Assert.Contains(logs, entry => entry.Level == "warning" && entry.Message.Contains("有限", StringComparison.Ordinal));
    }

}
