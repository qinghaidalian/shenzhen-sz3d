using System.Globalization;
using System.Text;
using Sz3D.Plugins.Algorithms.IO;

namespace Sz3D.Plugins.Algorithms.Tests.IO;

/// <summary>PlyPointCloudReader 的单元测试：头解析、小端逐点、ASCII、字段对齐与坏输入。</summary>
public sealed class PlyPointCloudReaderTests
{
    /// <summary>把头文本与二进制负载拼成一个 MemoryStream。</summary>
    private static MemoryStream BuildStream(string header, byte[] payload)
    {
        var headerBytes = Encoding.ASCII.GetBytes(header);
        var ms = new MemoryStream(headerBytes.Length + payload.Length);
        ms.Write(headerBytes, 0, headerBytes.Length);
        ms.Write(payload, 0, payload.Length);
        ms.Position = 0;
        return ms;
    }

    /// <summary>小端写入 float。</summary>
    private static void WriteFloat(BinaryWriter w, float v) => w.Write(v);

    [Fact]
    public void BinaryLittleEndian_WithRgb_ParsesHeaderAndPointsAndColors()
    {
        const string header =
            "ply\n" +
            "format binary_little_endian 1.0\n" +
            "element vertex 3\n" +
            "property float x\n" +
            "property float y\n" +
            "property float z\n" +
            "property uchar red\n" +
            "property uchar green\n" +
            "property uchar blue\n" +
            "end_header\n";

        var (xsIn, ysIn, zsIn) = (new[] { 1.5f, -2.25f, 0f }, new[] { 10f, 20f, 30f }, new[] { -0.5f, 0.5f, 100f });
        var (rsIn, gsIn, bsIn) = (new byte[] { 10, 20, 30 }, new byte[] { 40, 50, 60 }, new byte[] { 70, 80, 90 });

        using var payloadMs = new MemoryStream();
        using (var w = new BinaryWriter(payloadMs, Encoding.ASCII, leaveOpen: true))
        {
            for (var i = 0; i < 3; i++)
            {
                WriteFloat(w, xsIn[i]); WriteFloat(w, ysIn[i]); WriteFloat(w, zsIn[i]);
                w.Write(rsIn[i]); w.Write(gsIn[i]); w.Write(bsIn[i]);
            }
        }

        using var stream = BuildStream(header, payloadMs.ToArray());
        var cloud = PlyPointCloudReader.Read(stream);

        Assert.Equal(3, cloud.Count);
        Assert.Equal(3, cloud.X.Length);
        Assert.Equal(3, cloud.Y.Length);
        Assert.Equal(3, cloud.Z.Length);
        for (var i = 0; i < 3; i++)
        {
            Assert.Equal(xsIn[i], cloud.X[i], 5);
            Assert.Equal(ysIn[i], cloud.Y[i], 5);
            Assert.Equal(zsIn[i], cloud.Z[i], 5);
        }

        Assert.NotNull(cloud.R);
        Assert.NotNull(cloud.G);
        Assert.NotNull(cloud.B);
        Assert.Equal(3, cloud.R!.Length);
        Assert.Equal(rsIn, cloud.R);
        Assert.Equal(gsIn, cloud.G);
        Assert.Equal(bsIn, cloud.B);
    }

    [Fact]
    public void Ascii_SmallSample_ParsesCoordinates()
    {
        const string content =
            "ply\n" +
            "format ascii 1.0\n" +
            "element vertex 2\n" +
            "property float x\n" +
            "property float y\n" +
            "property float z\n" +
            "end_header\n" +
            "1.0 2.0 3.0\n" +
            "-4.5 5.5 -6.5\n";

        using var stream = new MemoryStream(Encoding.ASCII.GetBytes(content));
        var cloud = PlyPointCloudReader.Read(stream);

        Assert.Equal(2, cloud.Count);
        Assert.Equal(1.0f, cloud.X[0], 5);
        Assert.Equal(2.0f, cloud.Y[0], 5);
        Assert.Equal(3.0f, cloud.Z[0], 5);
        Assert.Equal(-4.5f, cloud.X[1], 5);
        Assert.Equal(5.5f, cloud.Y[1], 5);
        Assert.Equal(-6.5f, cloud.Z[1], 5);
        Assert.Null(cloud.R);
        Assert.Null(cloud.G);
        Assert.Null(cloud.B);
    }

    [Fact]
    public void BinaryLittleEndian_ExtraAlphaProperty_NoFieldMisalignment()
    {
        // 布局 x/y/z(float) + alpha(uchar)：alpha 应被正确跳过 1 字节。
        const string header =
            "ply\n" +
            "format binary_little_endian 1.0\n" +
            "element vertex 2\n" +
            "property float x\n" +
            "property float y\n" +
            "property float z\n" +
            "property uchar alpha\n" +
            "end_header\n";

        using var payloadMs = new MemoryStream();
        using (var w = new BinaryWriter(payloadMs, Encoding.ASCII, leaveOpen: true))
        {
            WriteFloat(w, 7f); WriteFloat(w, 8f); WriteFloat(w, 9f); w.Write((byte)255);
            WriteFloat(w, -1f); WriteFloat(w, -2f); WriteFloat(w, -3f); w.Write((byte)128);
        }

        using var stream = BuildStream(header, payloadMs.ToArray());
        var cloud = PlyPointCloudReader.Read(stream);

        Assert.Equal(2, cloud.Count);
        Assert.Equal(7f, cloud.X[0], 5);
        Assert.Equal(9f, cloud.Z[0], 5);
        Assert.Equal(-1f, cloud.X[1], 5);
        Assert.Equal(-3f, cloud.Z[1], 5);
        Assert.Null(cloud.R); // alpha 不算颜色
    }

    [Fact]
    public void BinaryLittleEndian_NormalsAndColors_ReadInDeclaredOrder()
    {
        // 布局 x/y/z/nx/ny/nz(float) + red/green/blue(uchar)。
        const string header =
            "ply\n" +
            "format binary_little_endian 1.0\n" +
            "element vertex 1\n" +
            "property float x\n" +
            "property float y\n" +
            "property float z\n" +
            "property float nx\n" +
            "property float ny\n" +
            "property float nz\n" +
            "property uchar red\n" +
            "property uchar green\n" +
            "property uchar blue\n" +
            "end_header\n";

        using var payloadMs = new MemoryStream();
        using (var w = new BinaryWriter(payloadMs, Encoding.ASCII, leaveOpen: true))
        {
            WriteFloat(w, 1f); WriteFloat(w, 2f); WriteFloat(w, 3f);
            WriteFloat(w, 0.1f); WriteFloat(w, 0.2f); WriteFloat(w, 0.3f);
            w.Write((byte)11); w.Write((byte)22); w.Write((byte)33);
        }

        using var stream = BuildStream(header, payloadMs.ToArray());
        var cloud = PlyPointCloudReader.Read(stream);

        Assert.Equal(1, cloud.Count);
        Assert.Equal(1f, cloud.X[0], 5);
        Assert.Equal(3f, cloud.Z[0], 5);
        Assert.NotNull(cloud.NX);
        Assert.Equal(0.1f, cloud.NX![0], 5);
        Assert.Equal(0.2f, cloud.NY![0], 5);
        Assert.Equal(0.3f, cloud.NZ![0], 5);
        Assert.Equal((byte)11, cloud.R![0]);
        Assert.Equal((byte)22, cloud.G![0]);
        Assert.Equal((byte)33, cloud.B![0]);
    }

    [Fact]
    public void BigEndianFormat_Throws()
    {
        const string header =
            "ply\n" +
            "format binary_big_endian 1.0\n" +
            "element vertex 1\n" +
            "property float x\n" +
            "property float y\n" +
            "property float z\n" +
            "end_header\n";

        using var stream = BuildStream(header, new byte[12]);
        Assert.Throws<NotSupportedException>(() => PlyPointCloudReader.Read(stream));
    }

    [Fact]
    public void MissingXyz_Throws()
    {
        const string header =
            "ply\n" +
            "format binary_little_endian 1.0\n" +
            "element vertex 1\n" +
            "property uchar red\n" +
            "property uchar green\n" +
            "property uchar blue\n" +
            "end_header\n";

        using var stream = BuildStream(header, new byte[] { 1, 2, 3 });
        Assert.Throws<InvalidDataException>(() => PlyPointCloudReader.Read(stream));
    }

    [Fact]
    public void MissingEndHeader_Throws()
    {
        const string content =
            "ply\n" +
            "format ascii 1.0\n" +
            "element vertex 1\n" +
            "property float x\n" +
            "property float y\n" +
            "property float z\n"; // 无 end_header

        using var stream = new MemoryStream(Encoding.ASCII.GetBytes(content));
        Assert.Throws<InvalidDataException>(() => PlyPointCloudReader.Read(stream));
    }

    [Fact]
    public void BinaryPayloadByteCountMismatch_Throws()
    {
        // 声明 3 顶点（每点 12 字节 = 36 字节），但只给 24 字节负载。
        const string header =
            "ply\n" +
            "format binary_little_endian 1.0\n" +
            "element vertex 3\n" +
            "property float x\n" +
            "property float y\n" +
            "property float z\n" +
            "end_header\n";

        using var stream = BuildStream(header, new byte[24]);
        Assert.Throws<InvalidDataException>(() => PlyPointCloudReader.Read(stream));
    }
}
