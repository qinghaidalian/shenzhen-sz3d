using System.Diagnostics;
using OpenCvSharp;
using Sz3D.Core.Infrastructure.Models;
using Sz3D.Plugins.Native.Interop;
using Sz3D.Plugins.Native.Tests.Fakes;

namespace Sz3D.Plugins.Native.Tests.Integration;

/// <summary>真实的 Sz3D.Native.TestOperators.dll：回显往返、异常映射与进程存活、取消、多实例并发（D15、验收 14、15）。</summary>
[Trait("Category", "Integration")]
public sealed class TestOperatorsTests
{
    private const string Dll = NativeTestLibraries.TestOperatorsDll;

    private static byte[] BgrPng()
    {
        using var mat = new Mat(2, 3, MatType.CV_8UC3);
        for (var y = 0; y < 2; y++)
            for (var x = 0; x < 3; x++)
                mat.Set(y, x, new Vec3b((byte)(x * 40), (byte)(y * 90), (byte)(x + y * 3)));
        Cv2.ImEncode(".png", mat, out var png);
        return png;
    }

    private static byte[] Pixels(byte[] png)
    {
        using var mat = Cv2.ImDecode(png, ImreadModes.Unchanged);
        Assert.Equal(3, mat.Channels());
        mat.GetArray(out Vec3b[] data);
        return [.. data.SelectMany(v => new[] { v.Item0, v.Item1, v.Item2 })];
    }

    // ── Echo ────────────────────────────────────────────────

    [NativeFact(Dll)]
    public async Task Echo_RoundTripsAllPortTypes()
    {
        var node = NativeTestLibraries.CreateTestOperator("Echo");
        var cloud = new PointCloud
        {
            X = [1, 2], Y = [3, 4], Z = [5, 6],
            R = [10, 11], G = [20, 21], B = [30, 31],
            NX = [0, 1], NY = [1, 0], NZ = [0, 0],
        };
        var png = BgrPng();
        var ctx = new FakeExecutionContext();
        ctx.Store["PointCloud"] = cloud;
        ctx.Store["Image"] = png;
        ctx.Store["Double"] = 1.25;
        ctx.Store["Int"] = 42;
        ctx.Store["Bool"] = true;
        ctx.Store["String"] = "中文 ✓";

        await node.ExecuteAsync(ctx, CancellationToken.None);

        var outCloud = Assert.IsType<PointCloud>(ctx.Store["PointCloud"]);
        Assert.NotSame(cloud, outCloud);
        Assert.Equal(cloud.X, outCloud.X);
        Assert.Equal(cloud.Y, outCloud.Y);
        Assert.Equal(cloud.Z, outCloud.Z);
        Assert.Equal(cloud.R, outCloud.R);
        Assert.Equal(cloud.G, outCloud.G);
        Assert.Equal(cloud.B, outCloud.B);
        Assert.Equal(cloud.NX, outCloud.NX);
        Assert.Equal(cloud.NY, outCloud.NY);
        Assert.Equal(cloud.NZ, outCloud.NZ);
        Assert.Equal(Pixels(png), Pixels(Assert.IsType<byte[]>(ctx.Store["Image"])));
        Assert.Equal(1.25, Assert.IsType<double>(ctx.Store["Double"]));
        Assert.Equal(42, Assert.IsType<int>(ctx.Store["Int"]));
        Assert.True(Assert.IsType<bool>(ctx.Store["Bool"]));
        Assert.Equal("中文 ✓", ctx.Store["String"]);
        Assert.Equal("IntParam=7;DoubleParam=0.5;BoolParam=True;StringParam=hello;EnumParam=Beta;FileParam=", ctx.Store["ParamsDump"]);
    }

    [NativeFact(Dll)]
    public async Task Echo_ParamsDump_ReflectsAllSixKinds()
    {
        var node = NativeTestLibraries.CreateTestOperator("Echo");
        Assert.True(node.SetValue("IntParam", "-5").IsSuccess);
        Assert.True(node.SetValue("DoubleParam", "2.5").IsSuccess);
        Assert.True(node.SetValue("BoolParam", "false").IsSuccess);
        Assert.True(node.SetValue("StringParam", "你好").IsSuccess);
        Assert.True(node.SetValue("EnumParam", "gamma").IsSuccess);
        Assert.True(node.SetValue("FileParam", @"C:\数据\云.xyz").IsSuccess);
        var ctx = new FakeExecutionContext();

        await node.ExecuteAsync(ctx, CancellationToken.None);

        Assert.Equal(
            @"IntParam=-5;DoubleParam=2.5;BoolParam=False;StringParam=你好;EnumParam=Gamma;FileParam=C:\数据\云.xyz",
            ctx.Store["ParamsDump"]);
        // 没有输入的端口输出 NONE → null
        Assert.Null(ctx.Store["PointCloud"]);
        Assert.Null(ctx.Store["Int"]);

        Assert.True(node.SetValue("IntParam", "8").IsSuccess);   // 第二次执行只推送改动项，其余值保持
        await node.ExecuteAsync(ctx, CancellationToken.None);
        Assert.StartsWith("IntParam=8;DoubleParam=2.5;BoolParam=False;", (string)ctx.Store["ParamsDump"]!);
    }

    // ── Throw ───────────────────────────────────────────────

    [NativeFact(Dll)]
    public Task Throw_StdException_IsExecutionFailedBoom() =>
        AssertThrowAsync("StdException", NativeStatus.ExecutionFailed, "[SZ3D_E_EXECUTION_FAILED] boom");

    [NativeFact(Dll)]
    public Task Throw_Sz3dError_KeepsCustomCode() =>
        AssertThrowAsync("Sz3dError", (NativeStatus)1000, "[SZ3D_STATUS_1000] 自定义错误码 1000");

    [NativeFact(Dll)]
    public Task Throw_Unknown_IsInternal() =>
        AssertThrowAsync("Unknown", NativeStatus.Internal, "[SZ3D_E_INTERNAL] 未知 C++ 异常");

    [NativeFact(Dll)]
    public Task Throw_BadAlloc_IsOutOfMemory() =>
        AssertThrowAsync("BadAlloc", NativeStatus.OutOfMemory, "[SZ3D_E_OUT_OF_MEMORY] 内存不足");

    private static async Task AssertThrowAsync(string mode, NativeStatus status, string message)
    {
        var node = NativeTestLibraries.CreateTestOperator("Throw");
        Assert.True(node.SetValue("Mode", mode).IsSuccess);
        var ctx = new FakeExecutionContext();

        var ex = await Assert.ThrowsAsync<NativeOperatorException>(() => node.ExecuteAsync(ctx, CancellationToken.None));

        Assert.Equal(status, ex.Status);
        Assert.Equal(message, ex.Message);
        Assert.Null(ctx.Store["Done"]);

        // 进程存活：同一实例可再次执行（再次失败），其他算子照常工作
        await Assert.ThrowsAsync<NativeOperatorException>(() => node.ExecuteAsync(ctx, CancellationToken.None));
        var echoCtx = new FakeExecutionContext();
        echoCtx.Store["Int"] = 3;
        await NativeTestLibraries.CreateTestOperator("Echo").ExecuteAsync(echoCtx, CancellationToken.None);
        Assert.Equal(3, echoCtx.Store["Int"]);
    }

    // ── WaitForCancel ───────────────────────────────────────

    [NativeFact(Dll)]
    public async Task WaitForCancel_ThrowsOperationCanceled_Within2sOfCancel()
    {
        var node = NativeTestLibraries.CreateTestOperator("WaitForCancel");   // TimeoutMs 默认 10000
        using var cts = new CancellationTokenSource();
        var ctx = new FakeExecutionContext();

        var run = node.ExecuteAsync(ctx, cts.Token);
        await Task.Delay(300);   // 让原生循环真正开始
        Assert.False(run.IsCompleted);
        var sw = Stopwatch.StartNew();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(2), $"取消后 {sw.Elapsed.TotalMilliseconds:F0} ms 才返回");
        Assert.Null(ctx.Store["Completed"]);
    }

    // ── 并发 ────────────────────────────────────────────────

    [NativeFact(Dll)]
    public async Task TwoInstances_OnTwoThreads_RunConcurrentlyWithCorrectResults()
    {
        async Task RunManyAsync(NativeOperatorNode node, int seed)
        {
            for (var i = 0; i < 50; i++)
            {
                var value = seed * 1000 + i;
                var ctx = new FakeExecutionContext();
                ctx.Store["Int"] = value;
                ctx.Store["String"] = $"s{value}";
                ctx.Store["PointCloud"] = new PointCloud { X = [value], Y = [seed], Z = [i] };
                Assert.True(node.SetValue("IntParam", (seed + i).ToString(System.Globalization.CultureInfo.InvariantCulture)).IsSuccess);
                await node.ExecuteAsync(ctx, CancellationToken.None);
                Assert.Equal(value, ctx.Store["Int"]);
                Assert.Equal($"s{value}", ctx.Store["String"]);
                Assert.Equal([(float)value], Assert.IsType<PointCloud>(ctx.Store["PointCloud"]).X);
                Assert.StartsWith($"IntParam={seed + i};", (string)ctx.Store["ParamsDump"]!);
            }
        }

        var a = NativeTestLibraries.CreateTestOperator("Echo");
        var b = NativeTestLibraries.CreateTestOperator("Echo");
        var t1 = Task.Run(() => RunManyAsync(a, 1));
        var t2 = Task.Run(() => RunManyAsync(b, 2));

        await Task.WhenAll(t1, t2).WaitAsync(TimeSpan.FromSeconds(30));
    }
}
