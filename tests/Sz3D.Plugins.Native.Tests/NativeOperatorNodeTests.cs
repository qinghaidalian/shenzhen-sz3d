using OpenCvSharp;
using Sz3D.Core.Infrastructure.Models;
using Sz3D.Plugins.Native.Interop;
using Sz3D.Plugins.Native.Tests.Fakes;

namespace Sz3D.Plugins.Native.Tests;

/// <summary>NativeOperatorNode 的参数缓存、推送、执行、错误映射、输出写入与释放竞态（fake 库，D15）。</summary>
public sealed class NativeOperatorNodeTests : IDisposable
{
    private readonly FakeNativeLibrary _lib = new();

    public void Dispose() => _lib.Dispose();

    private NativeOperatorNode CreateBasic() => new(TestOperatorTypes.Create(_lib, TestOperatorTypes.Basic));

    private static FakeExecutionContext ContextWithCloud(PointCloud? cloud = null)
    {
        var ctx = new FakeExecutionContext();
        ctx.Store["PointCloud"] = cloud ?? new PointCloud { X = [1f], Y = [2f], Z = [3f] };
        return ctx;
    }

    // ── 参数缓存 ────────────────────────────────────────────

    [Fact]
    public void Parameters_StartFromNormalizedDefaults()
    {
        var node = CreateBasic();
        Assert.Equal("Basic", node.OwnerName);
        Assert.Equal(new[] { "A", "B", "C" }, node.Descriptors.Select(d => d.Name));
        Assert.Equal("1", node.GetValue("A"));
        Assert.Equal("0.5", node.GetValue("B"));
        Assert.Equal("X", node.GetValue("C"));
        Assert.Equal("", node.GetValue("Nope"));
    }

    [Fact]
    public void SetValue_Null_FailsAndKeepsCache()
    {
        var node = CreateBasic();
        var result = node.SetValue("A", null);
        Assert.False(result.IsSuccess);
        Assert.Equal("值不能为空", result.Error);
        Assert.Equal("1", node.GetValue("A"));
    }

    [Fact]
    public void SetValue_UnknownOrInvalid_FailsAndKeepsCache()
    {
        var node = CreateBasic();
        Assert.Equal("未知参数", node.SetValue("Nope", "1").Error);
        Assert.Equal("超出范围 [0, 10]", node.SetValue("A", "11").Error);
        Assert.Equal("不是有效的整数", node.SetValue("A", "abc").Error);
        Assert.Equal("1", node.GetValue("A"));
    }

    [Fact]
    public void SetValue_Valid_StoresNormalizedValue()
    {
        var node = CreateBasic();
        Assert.True(node.SetValue("A", " +3 ").IsSuccess);
        Assert.True(node.SetValue("C", "y").IsSuccess);
        Assert.Equal("3", node.GetValue("A"));
        Assert.Equal("Y", node.GetValue("C"));
        Assert.Equal(0, _lib.Count("set:"));   // SetValue 不调用原生
    }

    // ── 惰性创建与参数推送 ──────────────────────────────────

    [Fact]
    public async Task Create_IsLazy_AndHappensOnce()
    {
        var node = CreateBasic();
        Assert.Equal(0, _lib.Count("create:"));
        await node.ExecuteAsync(ContextWithCloud(), CancellationToken.None);
        await node.ExecuteAsync(ContextWithCloud(), CancellationToken.None);
        Assert.Equal(1, _lib.Count("create:Basic"));
    }

    [Fact]
    public async Task FirstRun_PushesAll_SecondRun_PushesOnlyChanged()
    {
        var node = CreateBasic();
        await node.ExecuteAsync(ContextWithCloud(), CancellationToken.None);
        Assert.Equal(new[] { "A=1", "B=0.5", "C=X" }, _lib.SetCalls);

        node.SetValue("B", "2.5");
        await node.ExecuteAsync(ContextWithCloud(), CancellationToken.None);
        Assert.Equal(new[] { "A=1", "B=0.5", "C=X", "B=2.5" }, _lib.SetCalls);

        await node.ExecuteAsync(ContextWithCloud(), CancellationToken.None);
        Assert.Equal(4, _lib.SetCalls.Count);
    }

    [Fact]
    public async Task PushRejected_KeepsCache_AndRetriesNextRun()
    {
        var node = CreateBasic();
        var reject = true;
        _lib.OnSetParam = (name, _) => name == "B" && reject
            ? new NativeCallResult(NativeStatus.InvalidParamValue, "B 太大")
            : NativeCallResult.Ok;

        var ex = await Assert.ThrowsAsync<NativeOperatorException>(() => node.ExecuteAsync(ContextWithCloud(), CancellationToken.None));
        Assert.Equal(NativeStatus.InvalidParamValue, ex.Status);
        Assert.Equal("[SZ3D_E_INVALID_PARAM_VALUE] 参数 B：B 太大", ex.Message);
        Assert.Equal("0.5", node.GetValue("B"));
        Assert.Equal(0, _lib.Count("execute"));

        reject = false;
        await node.ExecuteAsync(ContextWithCloud(), CancellationToken.None);
        Assert.Equal(new[] { "A=1", "B=0.5", "B=0.5", "C=X" }, _lib.SetCalls);   // A 已推送成功，不再重复
    }

    [Fact]
    public async Task CreateFailure_RetriesCreate_AndPushesAllAgain()
    {
        var node = CreateBasic();
        var fail = true;
        _lib.OnCreate = _ => fail ? new NativeCallResult(NativeStatus.UnknownType, "未知算子类型：Basic") : NativeCallResult.Ok;

        var ex = await Assert.ThrowsAsync<NativeOperatorException>(() => node.ExecuteAsync(ContextWithCloud(), CancellationToken.None));
        Assert.Equal(NativeStatus.UnknownType, ex.Status);
        Assert.Equal("[SZ3D_E_UNKNOWN_TYPE] 未知算子类型：Basic", ex.Message);
        Assert.Empty(_lib.SetCalls);

        fail = false;
        await node.ExecuteAsync(ContextWithCloud(), CancellationToken.None);
        Assert.Equal(2, _lib.Count("create:"));
        Assert.Equal(new[] { "A=1", "B=0.5", "C=X" }, _lib.SetCalls);
    }

    // ── 输入收集 ────────────────────────────────────────────

    [Fact]
    public async Task MissingRequiredInput_Throws_AndClearsAllOutputs()
    {
        var node = CreateBasic();
        var ctx = new FakeExecutionContext();
        ctx.Store["Count"] = 99;

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => node.ExecuteAsync(ctx, CancellationToken.None));
        Assert.Equal("输入端口 'PointCloud' 没有数据。", ex.Message);
        Assert.True(ctx.Store.ContainsKey("PointCloud"));
        Assert.Null(ctx.Store["PointCloud"]);
        Assert.Null(ctx.Store["Count"]);
        Assert.Equal(0, _lib.Count("create:"));
    }

    [Fact]
    public async Task WrongInputType_Throws()
    {
        var node = CreateBasic();
        var ctx = new FakeExecutionContext();
        ctx.Store["PointCloud"] = "not a cloud";

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => node.ExecuteAsync(ctx, CancellationToken.None));
        Assert.Equal("输入端口 'PointCloud' 类型应为 PointCloud，实际为 String", ex.Message);
        Assert.Null(ctx.Store["PointCloud"]);
    }

    [Fact]
    public async Task OptionalInputMissing_IsNone_PresentStringIsUtf8()
    {
        var node = CreateBasic();
        string? received = null;
        _lib.OnExecute = (inputs, _) =>
        {
            Assert.Equal((int)NativeValueType.PointCloud, inputs[0].Type);
            if (inputs[1].Type == (int)NativeValueType.String)
                received = System.Runtime.InteropServices.Marshal.PtrToStringUTF8(inputs[1].Str);
            else
                Assert.Equal((int)NativeValueType.None, inputs[1].Type);
            return NativeCallResult.Ok;
        };

        await node.ExecuteAsync(ContextWithCloud(), CancellationToken.None);
        Assert.Null(received);

        var ctx = ContextWithCloud();
        ctx.Store["Text"] = "中文 abc";
        await node.ExecuteAsync(ctx, CancellationToken.None);
        Assert.Equal("中文 abc", received);
    }

    // ── 状态码映射 ──────────────────────────────────────────

    [Theory]
    [InlineData(0, "SZ3D_OK")]
    [InlineData(1, "SZ3D_E_INVALID_ARGUMENT")]
    [InlineData(2, "SZ3D_E_UNKNOWN_TYPE")]
    [InlineData(3, "SZ3D_E_UNKNOWN_PARAM")]
    [InlineData(4, "SZ3D_E_INVALID_PARAM_VALUE")]
    [InlineData(5, "SZ3D_E_MISSING_INPUT")]
    [InlineData(6, "SZ3D_E_INPUT_TYPE_MISMATCH")]
    [InlineData(7, "SZ3D_E_CANCELLED")]
    [InlineData(8, "SZ3D_E_EXECUTION_FAILED")]
    [InlineData(9, "SZ3D_E_OUT_OF_MEMORY")]
    [InlineData(10, "SZ3D_E_INTERNAL")]
    [InlineData(1000, "SZ3D_STATUS_1000")]
    public void ToAbiName_MapsEveryStatus(int status, string expected) =>
        Assert.Equal(expected, NativeStatusNames.ToAbiName((NativeStatus)status));

    [Fact]
    public async Task ExecuteFailed_ThrowsNativeException_AndClearsAllOutputs()
    {
        var node = CreateBasic();
        _lib.OnExecute = (_, _) => new NativeCallResult(NativeStatus.ExecutionFailed, "boom");
        var ctx = ContextWithCloud();
        ctx.Store["Count"] = 5;

        var ex = await Assert.ThrowsAsync<NativeOperatorException>(() => node.ExecuteAsync(ctx, CancellationToken.None));
        Assert.Equal("[SZ3D_E_EXECUTION_FAILED] boom", ex.Message);
        Assert.Null(ctx.Store["PointCloud"]);
        Assert.Null(ctx.Store["Count"]);
        Assert.Equal(0, _lib.Count("get:"));
    }

    [Fact]
    public async Task CustomStatus_UsesNumericName()
    {
        var node = CreateBasic();
        _lib.OnExecute = (_, _) => new NativeCallResult((NativeStatus)1000, "自定义错误码 1000");
        var ex = await Assert.ThrowsAsync<NativeOperatorException>(() => node.ExecuteAsync(ContextWithCloud(), CancellationToken.None));
        Assert.Equal((NativeStatus)1000, ex.Status);
        Assert.Equal("[SZ3D_STATUS_1000] 自定义错误码 1000", ex.Message);
    }

    [Fact]
    public async Task CancelledStatus_ThrowsOperationCanceled()
    {
        var node = CreateBasic();
        _lib.OnExecute = (_, _) => new NativeCallResult(NativeStatus.Cancelled, "已取消");
        var ctx = ContextWithCloud();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => node.ExecuteAsync(ctx, CancellationToken.None));
        Assert.Null(ctx.Store["PointCloud"]);
    }

    [Fact]
    public async Task CancellationToken_SetsNativeFlag()
    {
        var node = CreateBasic();
        using var cts = new CancellationTokenSource();
        using var entered = new ManualResetEventSlim();
        _lib.OnExecute = (_, flag) =>
        {
            entered.Set();
            var deadline = DateTime.UtcNow.AddSeconds(5);
            while (Volatile.Read(ref FlagRef(flag)) == 0)
            {
                if (DateTime.UtcNow > deadline) return new NativeCallResult(NativeStatus.Internal, "未收到取消");
                Thread.Sleep(5);
            }
            return new NativeCallResult(NativeStatus.Cancelled, "已取消");
        };

        var run = node.ExecuteAsync(ContextWithCloud(), cts.Token);
        Assert.True(entered.Wait(TimeSpan.FromSeconds(5)));
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
    }

    private static unsafe ref int FlagRef(nint flag) => ref *(int*)flag;

    // ── 输出写入 ────────────────────────────────────────────

    [Fact]
    public async Task NoneOutput_OverwritesSameNameInputKeyWithNull()
    {
        var node = CreateBasic();
        var ctx = ContextWithCloud();
        await node.ExecuteAsync(ctx, CancellationToken.None);   // fake 的 GetOutput 缺省返回 NONE
        Assert.True(ctx.Store.ContainsKey("PointCloud"));
        Assert.Null(ctx.Store["PointCloud"]);
        Assert.True(ctx.Store.ContainsKey("Count"));
        Assert.Null(ctx.Store["Count"]);
    }

    [Fact]
    public async Task ValidOutputs_AreCopiedToManagedObjects()
    {
        var node = new NativeOperatorNode(TestOperatorTypes.Create(_lib, TestOperatorTypes.AllOutputs));
        var pixels = _lib.Alloc(new byte[] { 0, 0, 255, /* 红 */ 0, 255, 0, /* 绿 */ 255, 0, 0, /* 蓝 */ 9, 9, 9 });
        var x = _lib.Alloc(new[] { 1f, 2f });
        var y = _lib.Alloc(new[] { 3f, 4f });
        var z = _lib.Alloc(new[] { 5f, 6f });
        var r = _lib.Alloc(new byte[] { 10, 20 });
        var text = _lib.AllocUtf8("你好");
        _lib.OnGetOutput = i => i switch
        {
            0 => new NativeValue { Type = (int)NativeValueType.Image, Image = new NativeImage { Width = 2, Height = 2, StrideBytes = 6, Format = (int)NativeImageFormat.Bgr8, Data = pixels } },
            1 => new NativeValue { Type = (int)NativeValueType.PointCloud, Cloud = new NativePointCloud { Count = 2, X = x, Y = y, Z = z, R = r, G = r, B = r } },
            2 => new NativeValue { Type = (int)NativeValueType.String, Str = text },
            3 => new NativeValue { Type = (int)NativeValueType.Bool, Boolean = 1 },
            4 => new NativeValue { Type = (int)NativeValueType.Int, I64 = -7 },
            _ => new NativeValue { Type = (int)NativeValueType.Double, F64 = double.NaN },
        };
        var ctx = new FakeExecutionContext();

        await node.ExecuteAsync(ctx, CancellationToken.None);

        using (var mat = Cv2.ImDecode((byte[])ctx.Store["Img"]!, ImreadModes.Unchanged))
        {
            Assert.Equal(2, mat.Cols);
            Assert.Equal(3, mat.Channels());
            Assert.Equal(new Vec3b(0, 0, 255), mat.At<Vec3b>(0, 0));
            Assert.Equal(new Vec3b(9, 9, 9), mat.At<Vec3b>(1, 1));
        }
        var cloud = (PointCloud)ctx.Store["Cloud"]!;
        Assert.Equal(new[] { 1f, 2f }, cloud.X);
        Assert.Equal(new[] { 5f, 6f }, cloud.Z);
        Assert.Equal(new byte[] { 10, 20 }, cloud.R!);
        Assert.Null(cloud.NX);
        Assert.Equal("你好", ctx.Store["Text"]);
        Assert.Equal(true, ctx.Store["Flag"]);
        Assert.Equal(-7, ctx.Store["Num"]);
        Assert.True(double.IsNaN((double)ctx.Store["Value"]!));
    }

    [Fact]
    public async Task ZeroCountCloudOutput_IsEmpty_WithoutReadingPointers()
    {
        var node = new NativeOperatorNode(TestOperatorTypes.Create(_lib, TestOperatorTypes.AllOutputs));
        // count == 0 时即使指针不完整（只有 r）也不检查、不读取
        _lib.OnGetOutput = i => i == 1
            ? new NativeValue { Type = (int)NativeValueType.PointCloud, Cloud = new NativePointCloud { Count = 0, R = 12345 } }
            : default;
        var ctx = new FakeExecutionContext();

        await node.ExecuteAsync(ctx, CancellationToken.None);

        var cloud = (PointCloud)ctx.Store["Cloud"]!;
        Assert.Equal(0, cloud.Count);
        Assert.Empty(cloud.X);
        Assert.Empty(cloud.Y);
        Assert.Empty(cloud.Z);
        Assert.Null(cloud.R);
        Assert.Null(cloud.G);
        Assert.Null(cloud.B);
        Assert.Null(cloud.NX);
        Assert.Null(cloud.NY);
        Assert.Null(cloud.NZ);
    }

    [Theory]
    [InlineData("width0", "Img", "宽高必须为正数（0×2）")]
    [InlineData("format99", "Img", "未知图像格式 99")]
    [InlineData("strideSmall", "Img", "步长 5 小于 2×3")]
    [InlineData("dataNull", "Img", "像素指针为空")]
    [InlineData("cloudXNull", "Cloud", "坐标指针为空")]
    [InlineData("cloudOnlyR", "Cloud", "颜色数组不完整")]
    [InlineData("cloudOnlyNX", "Cloud", "法向数组不完整")]
    [InlineData("strNull", "Text", "字符串指针为空")]
    [InlineData("bool2", "Flag", "布尔值 2 非法")]
    [InlineData("intOverflow", "Num", "整数 3000000000 超出 Int32 范围")]
    [InlineData("typeMismatch", "Num", "类型 Double 与声明的 Int 不符")]
    public async Task InvalidOutput_ThrowsInternal_AndClearsAllOutputs(string scenario, string port, string reason)
    {
        var node = new NativeOperatorNode(TestOperatorTypes.Create(_lib, TestOperatorTypes.AllOutputs));
        var pixels = _lib.Alloc(new byte[12]);
        var floats = _lib.Alloc(new[] { 1f });
        var bytes = _lib.Alloc(new byte[] { 1 });
        var image = new NativeImage { Width = 2, Height = 2, StrideBytes = 6, Format = (int)NativeImageFormat.Bgr8, Data = pixels };
        var cloud = new NativePointCloud { Count = 1, X = floats, Y = floats, Z = floats };
        NativeValue bad = scenario switch
        {
            "width0" => Img(image with { Width = 0 }),
            "format99" => Img(image with { Format = 99 }),
            "strideSmall" => Img(image with { StrideBytes = 5 }),
            "dataNull" => Img(image with { Data = 0 }),
            "cloudXNull" => Cloud(cloud with { X = 0 }),
            "cloudOnlyR" => Cloud(cloud with { R = bytes }),
            "cloudOnlyNX" => Cloud(cloud with { NX = floats }),
            "strNull" => new NativeValue { Type = (int)NativeValueType.String, Str = 0 },
            "bool2" => new NativeValue { Type = (int)NativeValueType.Bool, Boolean = 2 },
            "intOverflow" => new NativeValue { Type = (int)NativeValueType.Int, I64 = 3_000_000_000 },
            _ => new NativeValue { Type = (int)NativeValueType.Double, F64 = 1 },
        };
        var index = node.OutputPorts.Select(p => p.Name).ToList().IndexOf(port);
        _lib.OnGetOutput = i => i == index ? bad : default;
        var ctx = new FakeExecutionContext();
        foreach (var p in node.OutputPorts) ctx.Store[p.Name] = "stale";

        var ex = await Assert.ThrowsAsync<NativeOperatorException>(() => node.ExecuteAsync(ctx, CancellationToken.None));

        Assert.Equal(NativeStatus.Internal, ex.Status);
        Assert.Equal($"C++ 算子输出 '{port}' 无效：{reason}", ex.Reason);
        Assert.StartsWith($"[SZ3D_E_INTERNAL] C++ 算子输出 '{port}' 无效：", ex.Message);
        foreach (var p in node.OutputPorts) Assert.Null(ctx.Store[p.Name]);

        static NativeValue Img(NativeImage i) => new() { Type = (int)NativeValueType.Image, Image = i };
        static NativeValue Cloud(NativePointCloud c) => new() { Type = (int)NativeValueType.PointCloud, Cloud = c };
    }

    // ── 输入点云可选组 ──────────────────────────────────────

    [Fact]
    public async Task InputCloud_OnlyR_ThrowsBeforeExecute()
    {
        var node = CreateBasic();
        var ctx = ContextWithCloud(new PointCloud { X = [1f], Y = [1f], Z = [1f], R = [1] });
        var ex = await Assert.ThrowsAsync<NativeOperatorException>(() => node.ExecuteAsync(ctx, CancellationToken.None));
        Assert.Equal(NativeStatus.InputTypeMismatch, ex.Status);
        Assert.Contains("点云颜色数组不完整", ex.Message);
        Assert.Equal(0, _lib.Count("execute"));
    }

    [Fact]
    public async Task InputCloud_OnlyNX_ThrowsBeforeExecute()
    {
        var node = CreateBasic();
        var ctx = ContextWithCloud(new PointCloud { X = [1f], Y = [1f], Z = [1f], NX = [1f] });
        var ex = await Assert.ThrowsAsync<NativeOperatorException>(() => node.ExecuteAsync(ctx, CancellationToken.None));
        Assert.Equal(NativeStatus.InputTypeMismatch, ex.Status);
        Assert.Contains("点云法向数组不完整", ex.Message);
        Assert.Equal(0, _lib.Count("execute"));
    }

    [Fact]
    public async Task InputCloud_LengthMismatch_ThrowsBeforeExecute()
    {
        var node = CreateBasic();
        var ctx = ContextWithCloud(new PointCloud { X = [1f, 2f], Y = [1f], Z = [1f, 2f] });
        var ex = await Assert.ThrowsAsync<NativeOperatorException>(() => node.ExecuteAsync(ctx, CancellationToken.None));
        Assert.Contains("点云数组长度不一致", ex.Message);
        Assert.Equal(0, _lib.Count("execute"));
    }

    [Fact]
    public async Task InputCloud_FullColor_PassesAllPointers_NoColor_PassesNone()
    {
        var node = CreateBasic();
        await node.ExecuteAsync(ContextWithCloud(new PointCloud { X = [1f], Y = [2f], Z = [3f], R = [1], G = [2], B = [3] }), CancellationToken.None);
        var withColor = _lib.LastInputs![0].Cloud;
        Assert.Equal(1, withColor.Count);
        Assert.NotEqual(0, withColor.R);
        Assert.NotEqual(0, withColor.G);
        Assert.NotEqual(0, withColor.B);
        Assert.Equal(0, withColor.NX);

        await node.ExecuteAsync(ContextWithCloud(), CancellationToken.None);
        var noColor = _lib.LastInputs![0].Cloud;
        Assert.Equal(0, noColor.R);
        Assert.Equal(0, noColor.G);
        Assert.Equal(0, noColor.B);
        Assert.NotEqual(0, noColor.X);
    }

    // ── 释放与并发 ──────────────────────────────────────────

    [Fact]
    public async Task DisposeDuringExecute_DoesNotBlock_DestroyAfterExecute()
    {
        var node = CreateBasic();
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        _lib.OnExecute = (_, _) =>
        {
            entered.Set();
            release.Wait(TimeSpan.FromSeconds(10));
            return NativeCallResult.Ok;
        };

        var run = node.ExecuteAsync(ContextWithCloud(), CancellationToken.None);
        Assert.True(entered.Wait(TimeSpan.FromSeconds(5)));
        var disposeTask = Task.Run(node.Dispose);
        await disposeTask.WaitAsync(TimeSpan.FromSeconds(2));   // Dispose 不应阻塞：超时会抛 TimeoutException
        Assert.Equal(0, _lib.Count("destroy:"));

        release.Set();
        await run;
        Assert.Equal(1, _lib.Count("destroy:"));
        Assert.StartsWith("destroy:", _lib.Calls[^1]);
    }

    [Fact]
    public async Task DisposeInSetParam_DestroyAfterLastGetOutput_ExactlyOnce()
    {
        var node = CreateBasic();
        _lib.OnSetParam = (name, _) =>
        {
            if (name == "A") node.Dispose();
            return NativeCallResult.Ok;
        };

        await node.ExecuteAsync(ContextWithCloud(), CancellationToken.None);

        var calls = _lib.Calls;
        Assert.Equal(1, _lib.Count("destroy:"));
        var destroyAt = calls.ToList().FindIndex(c => c.StartsWith("destroy:", StringComparison.Ordinal));
        var lastGet = calls.ToList().FindLastIndex(c => c.StartsWith("get:", StringComparison.Ordinal));
        Assert.True(lastGet >= 0 && destroyAt > lastGet);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => node.ExecuteAsync(ContextWithCloud(), CancellationToken.None));
        Assert.Equal(1, _lib.Count("destroy:"));
    }

    [Fact]
    public async Task DisposeInCreate_ThrowsObjectDisposed_DestroysNewHandleOnce()
    {
        var node = CreateBasic();
        _lib.OnCreate = _ =>
        {
            node.Dispose();
            return NativeCallResult.Ok;
        };

        await Assert.ThrowsAsync<ObjectDisposedException>(() => node.ExecuteAsync(ContextWithCloud(), CancellationToken.None));
        Assert.Equal(1, _lib.Count("destroy:"));
        Assert.Equal(0, _lib.Count("set:"));
        Assert.Equal(0, _lib.Count("execute"));
    }

    [Fact]
    public async Task ExecuteAfterDispose_ThrowsObjectDisposed_AndClearsOutputs()
    {
        var node = CreateBasic();
        await node.ExecuteAsync(ContextWithCloud(), CancellationToken.None);
        node.Dispose();
        node.Dispose();
        Assert.Equal(1, _lib.Count("destroy:"));

        var ctx = ContextWithCloud();
        await Assert.ThrowsAsync<ObjectDisposedException>(() => node.ExecuteAsync(ctx, CancellationToken.None));
        Assert.Null(ctx.Store["PointCloud"]);
        Assert.Equal(1, _lib.Count("execute"));
    }

    [Fact]
    public async Task ConcurrentExecutions_OnSameInstance_AreSerialized()
    {
        var node = CreateBasic();
        _lib.OnExecute = (_, _) =>
        {
            Thread.Sleep(50);
            return NativeCallResult.Ok;
        };

        await Task.WhenAll(
            node.ExecuteAsync(ContextWithCloud(), CancellationToken.None),
            node.ExecuteAsync(ContextWithCloud(), CancellationToken.None),
            node.ExecuteAsync(ContextWithCloud(), CancellationToken.None));

        Assert.Equal(3, _lib.Count("execute"));
        Assert.Equal(1, _lib.MaxConcurrency);
        Assert.Equal(1, _lib.Count("create:"));
    }
}
