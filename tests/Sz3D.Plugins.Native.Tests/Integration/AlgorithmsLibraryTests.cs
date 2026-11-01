using System.Diagnostics;
using System.Text;
using OpenCvSharp;
using Sz3D.Core.Infrastructure.Models;
using Sz3D.Plugins.Native.Interop;
using Sz3D.Plugins.Native.Tests.Fakes;
using Xunit.Abstractions;

namespace Sz3D.Plugins.Native.Tests.Integration;

/// <summary>端到端：加载真实的 Sz3D.Native.Algorithms.dll → 设参 → 执行 → 检查输出（D15、验收 8、9）。</summary>
[Trait("Category", "Integration")]
public sealed class AlgorithmsLibraryTests(ITestOutputHelper output)
{
    private const string Dll = NativeTestLibraries.AlgorithmsDll;

    private static async Task<FakeExecutionContext> RunAsync(NativeOperatorNode node, params (string Port, object? Value)[] inputs)
    {
        var ctx = new FakeExecutionContext();
        foreach (var (port, value) in inputs) ctx.Store[port] = value;
        await node.ExecuteAsync(ctx, CancellationToken.None);
        return ctx;
    }

    private static void Set(NativeOperatorNode node, string name, string value) =>
        Assert.True(node.SetValue(name, value).IsSuccess, $"{name}={value}");

    /// <summary>10×10×10 格点，间距 1，z 外层、x 内层。</summary>
    private static PointCloud Grid(bool withColor = false, bool withNormals = false)
    {
        var xs = new List<float>();
        var ys = new List<float>();
        var zs = new List<float>();
        for (var z = 0; z < 10; z++)
            for (var y = 0; y < 10; y++)
                for (var x = 0; x < 10; x++)
                {
                    xs.Add(x); ys.Add(y); zs.Add(z);
                }
        var n = xs.Count;
        return new PointCloud
        {
            X = [.. xs], Y = [.. ys], Z = [.. zs],
            R = withColor ? Enumerable.Repeat((byte)10, n).ToArray() : null,
            G = withColor ? Enumerable.Repeat((byte)20, n).ToArray() : null,
            B = withColor ? Enumerable.Repeat((byte)30, n).ToArray() : null,
            NX = withNormals ? new float[n] : null,
            NY = withNormals ? new float[n] : null,
            NZ = withNormals ? Enumerable.Repeat(2f, n).ToArray() : null,
        };
    }

    private static HashSet<(float, float, float)> Points(PointCloud cloud) =>
        [.. Enumerable.Range(0, cloud.Count).Select(i => (cloud.X[i], cloud.Y[i], cloud.Z[i]))];

    // ── 描述符 ──────────────────────────────────────────────

    [NativeFact(Dll)]
    public void Descriptor_HasFourOperators_InCppCategory()
    {
        var (types, diagnostics) = NativeTestLibraries.Algorithms;

        Assert.Equal(
            ["sz3d.native.algorithms:ImageThreshold", "sz3d.native.algorithms:PassThroughFilter",
             "sz3d.native.algorithms:VoxelDownsample", "sz3d.native.algorithms:XyzFileReader"],
            types.Select(t => t.TypeId).Order(StringComparer.Ordinal));
        Assert.All(types, t => Assert.Equal("C++ 算子", t.Category));
        Assert.Equal(
            ["图像二值化 (C++)", "直通滤波 (C++)", "体素降采样 (C++)", "读取 XYZ 点云 (C++)"],
            types.OrderBy(t => t.TypeId, StringComparer.Ordinal).Select(t => t.Name));
        Assert.Contains(diagnostics, d => d.Level == "info" && d.Message.Contains("C++ 算子库 sz3d.native.algorithms 1.0.0 已加载，算子数量=4"));
        Assert.DoesNotContain(diagnostics, d => d.Level == "error");
    }

    // ── VoxelDownsample ─────────────────────────────────────

    [NativeFact(Dll)]
    public async Task Voxel_Centroid_Grid10_Leaf2_Gives125Centroids()
    {
        var node = NativeTestLibraries.CreateAlgorithm("VoxelDownsample");
        Set(node, "LeafSize", "2");

        var cloud = Assert.IsType<PointCloud>((await RunAsync(node, ("PointCloud", Grid()))).Store["PointCloud"]);

        Assert.Equal(125, cloud.Count);
        float[] centers = [0.5f, 2.5f, 4.5f, 6.5f, 8.5f];
        var expected = (from z in centers from y in centers from x in centers select (x, y, z)).ToHashSet();
        Assert.Equal(expected, Points(cloud));
        Assert.Null(cloud.R);
        Assert.Null(cloud.NX);
    }

    [NativeFact(Dll)]
    public async Task Voxel_First_Gives125OriginalPoints()
    {
        var node = NativeTestLibraries.CreateAlgorithm("VoxelDownsample");
        Set(node, "LeafSize", "2");
        Set(node, "Method", "First");

        var input = Grid();
        var cloud = Assert.IsType<PointCloud>((await RunAsync(node, ("PointCloud", input))).Store["PointCloud"]);

        Assert.Equal(125, cloud.Count);
        var points = Points(cloud);
        Assert.Equal(125, points.Count);
        Assert.Subset(Points(input), points);
        // 输入按 x 最快递增，每个体素的第一个点是三个坐标都为偶数的那个
        Assert.All(points, p => Assert.True(p.Item1 % 2 == 0 && p.Item2 % 2 == 0 && p.Item3 % 2 == 0));
    }

    [NativeFact(Dll)]
    public async Task Voxel_ColorKeptOnlyWithKeepColor_NormalsAlwaysKeptAndNormalized()
    {
        var keep = NativeTestLibraries.CreateAlgorithm("VoxelDownsample");
        Set(keep, "LeafSize", "2");
        var kept = Assert.IsType<PointCloud>((await RunAsync(keep, ("PointCloud", Grid(withColor: true, withNormals: true)))).Store["PointCloud"]);

        Assert.Equal(125, kept.Count);
        Assert.All(kept.R!, v => Assert.Equal(10, v));
        Assert.All(kept.G!, v => Assert.Equal(20, v));
        Assert.All(kept.B!, v => Assert.Equal(30, v));
        Assert.All(kept.NX!, v => Assert.Equal(0f, v));
        Assert.All(kept.NY!, v => Assert.Equal(0f, v));
        Assert.All(kept.NZ!, v => Assert.Equal(1f, v, 6));   // (0, 0, 2) 平均后重新归一化

        var drop = NativeTestLibraries.CreateAlgorithm("VoxelDownsample");
        Set(drop, "LeafSize", "2");
        Set(drop, "KeepColor", "False");
        var dropped = Assert.IsType<PointCloud>((await RunAsync(drop, ("PointCloud", Grid(withColor: true, withNormals: true)))).Store["PointCloud"]);

        Assert.Null(dropped.R);
        Assert.Null(dropped.G);
        Assert.Null(dropped.B);
        Assert.NotNull(dropped.NX);
        Assert.Equal(125, dropped.NZ!.Length);
    }

    // ── PassThroughFilter ───────────────────────────────────

    private static PointCloud Column() => new()
    {
        X = [0, 0, 0, 0, 0, 0],
        Y = [0, 0, 0, 0, 0, 0],
        Z = [-1, 0, 1, 2, 3, float.NaN],
    };

    [NativeFact(Dll)]
    public async Task PassThrough_BoundsAreInclusive_AndNegativeInverts()
    {
        var node = NativeTestLibraries.CreateAlgorithm("PassThroughFilter");
        Set(node, "Min", "0");
        Set(node, "Max", "2");
        var inside = Assert.IsType<PointCloud>((await RunAsync(node, ("PointCloud", Column()))).Store["PointCloud"]);
        Assert.Equal([0f, 1f, 2f], inside.Z);

        Set(node, "Negative", "True");
        var outside = Assert.IsType<PointCloud>((await RunAsync(node, ("PointCloud", Column()))).Store["PointCloud"]);
        Assert.Equal([-1f, 3f], outside.Z);   // 非有限点总是剔除
    }

    [NativeFact(Dll)]
    public async Task PassThrough_MinGreaterThanMax_Fails()
    {
        var node = NativeTestLibraries.CreateAlgorithm("PassThroughFilter");
        Set(node, "Min", "5");
        Set(node, "Max", "1");
        var ctx = new FakeExecutionContext();
        ctx.Store["PointCloud"] = Column();

        var ex = await Assert.ThrowsAsync<NativeOperatorException>(() => node.ExecuteAsync(ctx, CancellationToken.None));

        Assert.Equal(NativeStatus.InvalidParamValue, ex.Status);
        Assert.Equal("[SZ3D_E_INVALID_PARAM_VALUE] Min 不能大于 Max", ex.Message);
        Assert.Null(ctx.Store["PointCloud"]);
    }

    // ── ImageThreshold ──────────────────────────────────────

    private static readonly byte[] Levels = [0, 100, 128, 129, 200, 255];

    private static byte[] EncodeGray()
    {
        using var mat = new Mat(1, Levels.Length, MatType.CV_8UC1);
        for (var i = 0; i < Levels.Length; i++) mat.Set(0, i, Levels[i]);
        Cv2.ImEncode(".png", mat, out var png);
        return png;
    }

    private static byte[] EncodeBgr()
    {
        // B = G = R = v 时 (29v + 150v + 77v + 128) >> 8 == v
        using var mat = new Mat(1, Levels.Length, MatType.CV_8UC3);
        for (var i = 0; i < Levels.Length; i++) mat.Set(0, i, new Vec3b(Levels[i], Levels[i], Levels[i]));
        Cv2.ImEncode(".png", mat, out var png);
        return png;
    }

    private static byte[] DecodeSingleChannel(object? png)
    {
        using var mat = Cv2.ImDecode(Assert.IsType<byte[]>(png), ImreadModes.Unchanged);
        Assert.Equal(1, mat.Channels());
        Assert.Equal(MatType.CV_8U, mat.Depth());
        return [.. Enumerable.Range(0, mat.Cols).Select(i => mat.At<byte>(0, i))];
    }

    [NativeFact(Dll)]
    public Task Threshold_GrayInput_ProducesSingleChannelBinary_AndInvertSwaps() => AssertThresholdAsync(bgr: false);

    [NativeFact(Dll)]
    public Task Threshold_BgrInput_ProducesSingleChannelBinary_AndInvertSwaps() => AssertThresholdAsync(bgr: true);

    private static async Task AssertThresholdAsync(bool bgr)
    {
        var node = NativeTestLibraries.CreateAlgorithm("ImageThreshold");
        Set(node, "MaxValue", "200");   // 默认 Threshold = 128，严格大于

        var pixels = DecodeSingleChannel((await RunAsync(node, ("Image", bgr ? EncodeBgr() : EncodeGray()))).Store["Image"]);
        Assert.Equal([0, 0, 0, 200, 200, 200], pixels);
        Assert.All(pixels, p => Assert.Contains(p, new byte[] { 0, 200 }));

        Set(node, "Invert", "True");
        var inverted = DecodeSingleChannel((await RunAsync(node, ("Image", bgr ? EncodeBgr() : EncodeGray()))).Store["Image"]);
        Assert.Equal([200, 200, 200, 0, 0, 0], inverted);
    }

    // ── XyzFileReader ───────────────────────────────────────

    [NativeFact(Dll)]
    public async Task Xyz_ReadsFileUnderChineseDirectory_WithHeaderCommentsAndScale()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"Sz3D 点云测试_{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        try
        {
            var file = Path.Combine(dir, "中文点云.xyz");
            File.WriteAllText(file, "x y z 表头\n# 注释\n1 2 3\n\n4,5,6\n7\t8\t9\n无效行\n  // 不是注释前缀但解析失败\n", new UTF8Encoding(false));
            var node = NativeTestLibraries.CreateAlgorithm("XyzFileReader");
            Set(node, "FilePath", file);
            Set(node, "SkipHeaderLines", "1");
            Set(node, "Scale", "2");

            var cloud = Assert.IsType<PointCloud>((await RunAsync(node)).Store["PointCloud"]);

            Assert.Equal([2f, 8f, 14f], cloud.X);
            Assert.Equal([4f, 10f, 16f], cloud.Y);
            Assert.Equal([6f, 12f, 18f], cloud.Z);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [NativeFact(Dll)]
    public async Task Xyz_MissingFile_Fails()
    {
        var missing = Path.Combine(Path.GetTempPath(), $"不存在_{Guid.NewGuid():N}.xyz");
        var node = NativeTestLibraries.CreateAlgorithm("XyzFileReader");
        Set(node, "FilePath", missing);

        var ex = await Assert.ThrowsAsync<NativeOperatorException>(() => node.ExecuteAsync(new FakeExecutionContext(), CancellationToken.None));

        Assert.Equal(NativeStatus.ExecutionFailed, ex.Status);
        Assert.Equal($"[SZ3D_E_EXECUTION_FAILED] 点云文件不存在：{missing}", ex.Message);
    }

    // ── 性能记录（NFR-1：只记录，不断言） ──────────────────

    [NativeFact(Dll)]
    public async Task ThreeMillionPoints_LogsBridgeOverhead()
    {
        const int n = 3_000_000;
        var random = new Random(42);
        var cloud = new PointCloud
        {
            X = [.. Enumerable.Range(0, n).Select(_ => (float)(random.NextDouble() * 1000))],
            Y = [.. Enumerable.Range(0, n).Select(_ => (float)(random.NextDouble() * 1000))],
            Z = [.. Enumerable.Range(0, n).Select(_ => (float)(random.NextDouble() * 1000))],
        };

        var voxel = NativeTestLibraries.CreateAlgorithm("VoxelDownsample");
        Set(voxel, "LeafSize", "50");   // 20³ 个体素：让算法本身的哈希表开销保持很小
        await RunAsync(voxel, ("PointCloud", cloud));   // 预热：惰性创建实例、首次推送参数
        var sw = Stopwatch.StartNew();
        var voxelOut = Assert.IsType<PointCloud>((await RunAsync(voxel, ("PointCloud", cloud))).Store["PointCloud"]);
        var voxelMs = sw.Elapsed.TotalMilliseconds;

        // 直通滤波保留全部点：算法本身只是一次线性扫描，耗时近似为桥接开销（固定输入 + 一次输出拷贝）
        var pass = NativeTestLibraries.CreateAlgorithm("PassThroughFilter");
        Set(pass, "Min", "-1000000");
        Set(pass, "Max", "1000000");
        await RunAsync(pass, ("PointCloud", cloud));
        sw.Restart();
        var passOut = Assert.IsType<PointCloud>((await RunAsync(pass, ("PointCloud", cloud))).Store["PointCloud"]);
        var passMs = sw.Elapsed.TotalMilliseconds;

#if DEBUG
        const string config = "Debug（原生未优化，数值偏大）";
#else
        const string config = "Release";
#endif
        output.WriteLine($"构建配置：{config}");
        output.WriteLine($"VoxelDownsample(LeafSize=50) 300 万点 → {voxelOut.Count} 点，总耗时 {voxelMs:F1} ms（含算法）");
        output.WriteLine($"PassThroughFilter(全保留) 300 万点 → {passOut.Count} 点，总耗时 {passMs:F1} ms（桥接开销的上限：含逐点扫描与输出拷贝，目标 ≤ 50 ms）");
    }
}
