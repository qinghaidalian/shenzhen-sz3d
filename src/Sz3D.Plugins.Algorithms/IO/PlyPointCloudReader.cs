using System.Globalization;
using System.IO;
using System.Text;
using Sz3D.Core.Infrastructure.Models;

namespace Sz3D.Plugins.Algorithms.IO;

/// <summary>
/// PLY 点云解析器：支持 ASCII 与 binary_little_endian 两种编码，读取顶点坐标及可选颜色/法向量。
/// </summary>
/// <remarks>
/// 解析分两阶段：先按 ASCII 读取并逐字节消费文件头（精确定位 <c>end_header\n</c> 之后的负载起点），
/// 再按头中声明的 property 顺序与类型逐顶点读取负载，正确跳过不关心的字段以避免偏移错位。
/// </remarks>
public static class PlyPointCloudReader
{
    /// <summary>PLY property 的数据类型。</summary>
    private enum PlyType
    {
        Int8,
        UInt8,
        Int16,
        UInt16,
        Int32,
        UInt32,
        Float32,
        Float64,
    }

    /// <summary>property 在顶点中的语义角色。</summary>
    private enum PlyRole
    {
        Ignore,
        X,
        Y,
        Z,
        Red,
        Green,
        Blue,
        Nx,
        Ny,
        Nz,
    }

    /// <summary>头中声明的单个 property（类型 + 语义角色）。</summary>
    private readonly record struct PlyProperty(PlyType Type, PlyRole Role)
    {
        /// <summary>该类型在二进制负载中占用的字节宽度。</summary>
        public int ByteWidth => Type switch
        {
            PlyType.Int8 or PlyType.UInt8 => 1,
            PlyType.Int16 or PlyType.UInt16 => 2,
            PlyType.Int32 or PlyType.UInt32 or PlyType.Float32 => 4,
            PlyType.Float64 => 8,
            _ => throw new InvalidDataException($"未知的 PLY 属性类型: {Type}"),
        };
    }

    /// <summary>PLY 负载编码格式。</summary>
    private enum PlyFormat
    {
        Ascii,
        BinaryLittleEndian,
    }

    /// <summary>头解析结果。</summary>
    private sealed record PlyHeader(
        PlyFormat Format,
        int VertexCount,
        IReadOnlyList<PlyProperty> Properties,
        long PayloadOffset);

    /// <summary>从磁盘路径读取 PLY 文件并解析为点云。</summary>
    /// <param name="path">PLY 文件路径。</param>
    /// <returns>解析得到的 <see cref="PointCloud"/>。</returns>
    public static PointCloud Read(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        using var stream = File.OpenRead(path);
        return Read(stream);
    }

    /// <summary>从流读取 PLY 数据并解析为点云。</summary>
    /// <param name="stream">包含完整 PLY 内容的可读流。</param>
    /// <returns>解析得到的 <see cref="PointCloud"/>。</returns>
    public static PointCloud Read(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);

        var header = ParseHeader(stream);

        // 校验必须含 x/y/z 坐标。
        var hasX = header.Properties.Any(p => p.Role == PlyRole.X);
        var hasY = header.Properties.Any(p => p.Role == PlyRole.Y);
        var hasZ = header.Properties.Any(p => p.Role == PlyRole.Z);
        if (!hasX || !hasY || !hasZ)
            throw new InvalidDataException("PLY 文件缺少 x/y/z 坐标属性，无法解析点云。");

        return header.Format switch
        {
            PlyFormat.BinaryLittleEndian => ReadBinaryLittleEndian(stream, header),
            PlyFormat.Ascii => ReadAscii(stream, header),
            _ => throw new NotSupportedException($"暂不支持的 PLY 格式: {header.Format}"),
        };
    }

    /// <summary>
    /// 逐字节读取 ASCII 文件头：按 <c>\n</c> 分行（去除可选的末尾 <c>\r</c>），
    /// 累计已消费字节数以精确定位 <c>end_header\n</c> 之后的负载起点。
    /// </summary>
    private static PlyHeader ParseHeader(Stream stream)
    {
        var format = (PlyFormat?)null;
        var vertexCount = -1;
        var properties = new List<PlyProperty>();
        var firstLine = true;
        var vertexElementSeen = false;
        // 非 vertex 的 element 出现后，后续 property 不再计入顶点布局。
        var ignoreFollowingProperties = false;

        long consumed = 0;
        var lineBytes = new List<byte>(64);

        while (true)
        {
            var b = stream.ReadByte();
            if (b == -1)
                throw new InvalidDataException("PLY 文件在读到 end_header 之前已结束，文件头不完整或缺少 end_header。");

            consumed++;

            if (b != '\n')
            {
                lineBytes.Add((byte)b);
                continue;
            }

            // 一行结束：去除末尾可选 \r，再按 ASCII 解码。
            var count = lineBytes.Count;
            if (count > 0 && lineBytes[count - 1] == '\r')
                count--;
            var line = Encoding.ASCII.GetString(lineBytes.ToArray(), 0, count).Trim();
            lineBytes.Clear();

            if (firstLine)
            {
                firstLine = false;
                if (line != "ply")
                    throw new InvalidDataException("不是有效的 PLY 文件：首行不是 'ply'。");
                continue;
            }

            if (line.Length == 0 || line.StartsWith("comment", StringComparison.Ordinal))
                continue;

            if (line.StartsWith("format", StringComparison.Ordinal))
            {
                format = ParseFormat(line);
                continue;
            }

            if (line.StartsWith("element", StringComparison.Ordinal))
            {
                var parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                // element <name> <count>
                if (parts.Length >= 3 && parts[1].Equals("vertex", StringComparison.Ordinal))
                {
                    if (!int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out vertexCount) || vertexCount < 0)
                        throw new InvalidDataException($"PLY 顶点数无效: {line}");
                    vertexElementSeen = true;
                    ignoreFollowingProperties = false;
                }
                else
                {
                    // 其它 element（如 face）：其后的 property 不属于顶点，忽略。
                    ignoreFollowingProperties = true;
                }
                continue;
            }

            if (line.StartsWith("property", StringComparison.Ordinal))
            {
                if (!ignoreFollowingProperties && vertexElementSeen)
                    properties.Add(ParseProperty(line));
                continue;
            }

            if (line == "end_header")
                break;

            // 其它未知头行忽略。
        }

        if (format is null)
            throw new InvalidDataException("PLY 文件头缺少 format 声明。");
        if (vertexCount < 0)
            throw new InvalidDataException("PLY 文件头缺少 element vertex 声明。");

        return new PlyHeader(format.Value, vertexCount, properties, consumed);
    }

    /// <summary>解析 format 行，返回支持的编码；big_endian 抛异常。</summary>
    private static PlyFormat ParseFormat(string line)
    {
        var parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2)
            throw new InvalidDataException($"PLY format 行格式错误: {line}");

        return parts[1] switch
        {
            "ascii" => PlyFormat.Ascii,
            "binary_little_endian" => PlyFormat.BinaryLittleEndian,
            "binary_big_endian" => throw new NotSupportedException("暂不支持 binary_big_endian 格式的 PLY 文件。"),
            _ => throw new NotSupportedException($"暂不支持的 PLY format: {parts[1]}"),
        };
    }

    /// <summary>解析 property 行为类型与语义角色。</summary>
    private static PlyProperty ParseProperty(string line)
    {
        var parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        // 仅支持标量 property: property <type> <name>（不支持 face 等 list 属性）。
        if (parts.Length >= 2 && parts[1].Equals("list", StringComparison.Ordinal))
            throw new NotSupportedException("暂不支持 list 类型的 PLY 属性。");

        if (parts.Length < 3)
            throw new InvalidDataException($"PLY property 行格式错误: {line}");

        var type = ParseType(parts[1]);
        var role = ParseRole(parts[2]);
        return new PlyProperty(type, role);
    }

    private static PlyType ParseType(string token) => token switch
    {
        "char" or "int8" => PlyType.Int8,
        "uchar" or "uint8" => PlyType.UInt8,
        "short" or "int16" => PlyType.Int16,
        "ushort" or "uint16" => PlyType.UInt16,
        "int" or "int32" => PlyType.Int32,
        "uint" or "uint32" => PlyType.UInt32,
        "float" or "float32" => PlyType.Float32,
        "double" or "float64" => PlyType.Float64,
        _ => throw new NotSupportedException($"暂不支持的 PLY 属性类型: {token}"),
    };

    private static PlyRole ParseRole(string name) => name switch
    {
        "x" => PlyRole.X,
        "y" => PlyRole.Y,
        "z" => PlyRole.Z,
        "red" or "r" => PlyRole.Red,
        "green" or "g" => PlyRole.Green,
        "blue" or "b" => PlyRole.Blue,
        "nx" => PlyRole.Nx,
        "ny" => PlyRole.Ny,
        "nz" => PlyRole.Nz,
        _ => PlyRole.Ignore,
    };

    /// <summary>
    /// 按 property 顺序逐顶点读取 binary_little_endian 负载。
    /// 坐标/法向量按声明类型读取并转 float，颜色按声明类型转 byte，不关心字段按字节宽度精确跳过以避免错位。
    /// </summary>
    private static PointCloud ReadBinaryLittleEndian(Stream stream, PlyHeader header)
    {
        var n = header.VertexCount;
        var props = header.Properties;

        // 校验负载字节数是否与顶点数×每点字节一致。
        var bytesPerVertex = props.Sum(p => p.ByteWidth);
        var expectedPayload = (long)bytesPerVertex * n;
        if (stream.CanSeek)
        {
            var actualPayload = stream.Length - header.PayloadOffset;
            if (actualPayload != expectedPayload)
                throw new InvalidDataException(
                    $"PLY 二进制负载字节数不符：期望 {expectedPayload} 字节（{n} 顶点 × {bytesPerVertex} 字节），实际 {actualPayload} 字节。");
        }

        var hasColor = props.Any(p => p.Role is PlyRole.Red or PlyRole.Green or PlyRole.Blue);
        var hasNormal = props.Any(p => p.Role is PlyRole.Nx or PlyRole.Ny or PlyRole.Nz);

        // 预分配数组，避免逐点增长拷贝（500 万点 ~75MB）。
        var xs = new float[n];
        var ys = new float[n];
        var zs = new float[n];
        var rs = hasColor ? new byte[n] : null;
        var gs = hasColor ? new byte[n] : null;
        var bs = hasColor ? new byte[n] : null;
        var nxs = hasNormal ? new float[n] : null;
        var nys = hasNormal ? new float[n] : null;
        var nzs = hasNormal ? new float[n] : null;

        using var reader = new BinaryReader(stream, Encoding.ASCII, leaveOpen: true);

        for (var i = 0; i < n; i++)
        {
            foreach (var p in props)
            {
                switch (p.Role)
                {
                    case PlyRole.X: xs[i] = ReadAsFloat(reader, p.Type); break;
                    case PlyRole.Y: ys[i] = ReadAsFloat(reader, p.Type); break;
                    case PlyRole.Z: zs[i] = ReadAsFloat(reader, p.Type); break;
                    case PlyRole.Red: rs![i] = ReadAsByte(reader, p.Type); break;
                    case PlyRole.Green: gs![i] = ReadAsByte(reader, p.Type); break;
                    case PlyRole.Blue: bs![i] = ReadAsByte(reader, p.Type); break;
                    case PlyRole.Nx: nxs![i] = ReadAsFloat(reader, p.Type); break;
                    case PlyRole.Ny: nys![i] = ReadAsFloat(reader, p.Type); break;
                    case PlyRole.Nz: nzs![i] = ReadAsFloat(reader, p.Type); break;
                    default:
                        // 不关心的 property：按字节宽度跳过。
                        SkipBytes(reader, p.ByteWidth);
                        break;
                }
            }
        }

        return new PointCloud
        {
            X = xs,
            Y = ys,
            Z = zs,
            R = rs,
            G = gs,
            B = bs,
            NX = nxs,
            NY = nys,
            NZ = nzs,
        };
    }

    /// <summary>按声明类型从小端二进制读取一个数值并转为 float。</summary>
    private static float ReadAsFloat(BinaryReader reader, PlyType type) => type switch
    {
        PlyType.Int8 => reader.ReadSByte(),
        PlyType.UInt8 => reader.ReadByte(),
        PlyType.Int16 => reader.ReadInt16(),
        PlyType.UInt16 => reader.ReadUInt16(),
        PlyType.Int32 => reader.ReadInt32(),
        PlyType.UInt32 => reader.ReadUInt32(),
        PlyType.Float32 => reader.ReadSingle(),
        PlyType.Float64 => (float)reader.ReadDouble(),
        _ => throw new InvalidDataException($"未知的 PLY 属性类型: {type}"),
    };

    /// <summary>按声明类型读取一个数值并转为 byte（用于颜色分量）。</summary>
    private static byte ReadAsByte(BinaryReader reader, PlyType type) => type switch
    {
        PlyType.Int8 => (byte)reader.ReadSByte(),
        PlyType.UInt8 => reader.ReadByte(),
        PlyType.Int16 => (byte)reader.ReadInt16(),
        PlyType.UInt16 => (byte)reader.ReadUInt16(),
        PlyType.Int32 => (byte)reader.ReadInt32(),
        PlyType.UInt32 => (byte)reader.ReadUInt32(),
        // 浮点颜色（0..1）归一化到 0..255。
        PlyType.Float32 => (byte)Math.Clamp(reader.ReadSingle() * 255f, 0f, 255f),
        PlyType.Float64 => (byte)Math.Clamp(reader.ReadDouble() * 255d, 0d, 255d),
        _ => throw new InvalidDataException($"未知的 PLY 属性类型: {type}"),
    };

    /// <summary>精确跳过指定字节数。</summary>
    private static void SkipBytes(BinaryReader reader, int width)
    {
        if (reader.BaseStream.CanSeek)
        {
            reader.BaseStream.Seek(width, SeekOrigin.Current);
            return;
        }

        var skipped = reader.Read(new byte[width], 0, width);
        if (skipped != width)
            throw new InvalidDataException("PLY 二进制负载提前结束，无法跳过属性字节。");
    }

    /// <summary>
    /// 从负载起点逐行读取 ASCII 顶点：每行按空白分割，按 property 声明顺序逐 token 解析，
    /// 忽略不关心字段的 token 以保持对齐。
    /// </summary>
    private static PointCloud ReadAscii(Stream stream, PlyHeader header)
    {
        var n = header.VertexCount;
        var props = header.Properties;

        var hasColor = props.Any(p => p.Role is PlyRole.Red or PlyRole.Green or PlyRole.Blue);
        var hasNormal = props.Any(p => p.Role is PlyRole.Nx or PlyRole.Ny or PlyRole.Nz);

        var xs = new float[n];
        var ys = new float[n];
        var zs = new float[n];
        var rs = hasColor ? new byte[n] : null;
        var gs = hasColor ? new byte[n] : null;
        var bs = hasColor ? new byte[n] : null;
        var nxs = hasNormal ? new float[n] : null;
        var nys = hasNormal ? new float[n] : null;
        var nzs = hasNormal ? new float[n] : null;

        using var sr = new StreamReader(stream, Encoding.ASCII, detectEncodingFromByteOrderMarks: false, bufferSize: 1 << 16, leaveOpen: true);

        var i = 0;
        string? line;
        while (i < n && (line = sr.ReadLine()) is not null)
        {
            var trimmed = line.Trim();
            if (trimmed.Length == 0)
                continue;

            var tokens = trimmed.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (tokens.Length < props.Count)
                throw new InvalidDataException($"PLY ASCII 顶点第 {i} 行字段数不足：期望 {props.Count}，实际 {tokens.Length}。");

            for (var j = 0; j < props.Count; j++)
            {
                var p = props[j];
                var token = tokens[j];
                switch (p.Role)
                {
                    case PlyRole.X: xs[i] = ParseFloat(token); break;
                    case PlyRole.Y: ys[i] = ParseFloat(token); break;
                    case PlyRole.Z: zs[i] = ParseFloat(token); break;
                    case PlyRole.Red: rs![i] = ParseByte(token); break;
                    case PlyRole.Green: gs![i] = ParseByte(token); break;
                    case PlyRole.Blue: bs![i] = ParseByte(token); break;
                    case PlyRole.Nx: nxs![i] = ParseFloat(token); break;
                    case PlyRole.Ny: nys![i] = ParseFloat(token); break;
                    case PlyRole.Nz: nzs![i] = ParseFloat(token); break;
                    default: break; // 忽略字段。
                }
            }

            i++;
        }

        if (i != n)
            throw new InvalidDataException($"PLY ASCII 顶点数不符：期望 {n}，实际读到 {i}。");

        return new PointCloud
        {
            X = xs,
            Y = ys,
            Z = zs,
            R = rs,
            G = gs,
            B = bs,
            NX = nxs,
            NY = nys,
            NZ = nzs,
        };
    }

    private static float ParseFloat(string token) =>
        float.Parse(token, NumberStyles.Float, CultureInfo.InvariantCulture);

    private static byte ParseByte(string token)
    {
        // 颜色可能以整数或浮点书写，统一走数值解析再钳到 byte。
        if (byte.TryParse(token, NumberStyles.Integer, CultureInfo.InvariantCulture, out var b))
            return b;
        var f = float.Parse(token, NumberStyles.Float, CultureInfo.InvariantCulture);
        return (byte)Math.Clamp(f <= 1f ? f * 255f : f, 0f, 255f);
    }
}
