using Sz3D.Core.Infrastructure.Contracts;
using Sz3D.Plugins.Algorithms.IO;
using Sz3D.Core.Infrastructure.Models;

namespace Sz3D.Plugins.Algorithms.Tests.IO;

/// <summary>集成测试：解析真实 500 万点资产文件 assets/text-pointcloud.ply。</summary>
[Trait("Category", "Integration")]
public sealed class PlyPointCloudReaderIntegrationTests
{
    /// <summary>从测试运行目录向上回溯定位仓库根下的 assets/text-pointcloud.ply。</summary>
    private static string? LocateAssetFile()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "assets", "text-pointcloud.ply");
            if (File.Exists(candidate))
                return candidate;
            dir = dir.Parent;
        }
        return null;
    }

    [Fact]
    public void ParsesRealAssetFile_WhenPresent()
    {
        var path = LocateAssetFile();
        if (path is null)
            return; // 资产文件不存在则跳过（不失败）。

        var cloud = PlyPointCloudReader.Read(path);

        Assert.Equal(5_000_000, cloud.Count);
        Assert.Equal(5_000_000, cloud.X.Length);
        Assert.Equal(5_000_000, cloud.Y.Length);
        Assert.Equal(5_000_000, cloud.Z.Length);

        Assert.NotNull(cloud.R);
        Assert.NotNull(cloud.G);
        Assert.NotNull(cloud.B);
        Assert.Equal(5_000_000, cloud.R!.Length);
        Assert.Equal(5_000_000, cloud.G!.Length);
        Assert.Equal(5_000_000, cloud.B!.Length);

        // 值域校验（含合理容差）。
        var (minX, maxX) = MinMax(cloud.X);
        var (minY, maxY) = MinMax(cloud.Y);
        var (minZ, maxZ) = MinMax(cloud.Z);

        Assert.True(minX >= -2.0f && maxX <= 2.0f, $"X 值域异常: [{minX}, {maxX}]");
        Assert.True(minY >= -1.2f && maxY <= 1.2f, $"Y 值域异常: [{minY}, {maxY}]");
        Assert.True(minZ >= -0.1f && maxZ <= 0.1f, $"Z 值域异常: [{minZ}, {maxZ}]");
    }

    [Fact]
    public async Task LoadPointCloudNode_LoadsRealPly_SetsOutput()
    {
        var path = LocateAssetFile();
        if (path is null)
            return; // 资产文件不存在则跳过（不失败）。

        var ctx = new FakeContext();
        var node = new LoadPointCloudNode { FilePath = path };

        await node.ExecuteAsync(ctx, CancellationToken.None);

        Assert.True(ctx.Outputs.TryGetValue("PointCloud", out var value));
        var cloud = Assert.IsType<PointCloud>(value);
        Assert.Equal(5_000_000, cloud.Count);
    }

    private static (float Min, float Max) MinMax(float[] values)
    {
        var min = float.MaxValue;
        var max = float.MinValue;
        foreach (var v in values)
        {
            if (v < min) min = v;
            if (v > max) max = v;
        }
        return (min, max);
    }

    /// <summary>手写假执行上下文：记录输出与日志，GetInput 不支持。</summary>
    private sealed class FakeContext : INodeExecutionContext
    {
        public Dictionary<string, object?> Outputs { get; } = [];

        public IProgress<NodeProgress> Progress { get; } = new Progress<NodeProgress>(_ => { });
        public ILiveFrameSink? LiveFrameSink => null;
        public ILivePointCloudSink? LivePointCloudSink => null;

        public T GetInput<T>(string portName) => throw new NotSupportedException();
        public void SetOutput<T>(string portName, T value) => Outputs[portName] = value;
        public void LogInfo(string message) { }
        public void LogWarning(string message) { }
        public void LogError(string message) { }
    }
}
