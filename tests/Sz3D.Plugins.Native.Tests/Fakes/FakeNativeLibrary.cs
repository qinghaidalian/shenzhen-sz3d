using System.Runtime.InteropServices;
using Sz3D.Plugins.Native.Interop;

namespace Sz3D.Plugins.Native.Tests.Fakes;

/// <summary>
/// 替代真实 DLL 的 <see cref="INativeOperatorLibrary"/>：记录调用序列，通过回调控制每个导出的结果，
/// 并跟踪 Execute 的最大并发数。<see cref="Alloc{T}"/> 分配的原生内存在 Dispose 时释放。
/// </summary>
internal sealed unsafe class FakeNativeLibrary : INativeOperatorLibrary, IDisposable
{
    private readonly Lock _sync = new();
    private readonly List<nint> _allocations = [];
    private readonly List<string> _calls = [];
    private long _next;
    private int _active;

    /// <summary>Create 回调：返回非 OK 时创建失败。</summary>
    public Func<string, NativeCallResult>? OnCreate { get; set; }

    /// <summary>SetParam 回调。</summary>
    public Func<string, string, NativeCallResult>? OnSetParam { get; set; }

    /// <summary>Execute 回调：参数为输入副本与取消标志地址。</summary>
    public Func<NativeValue[], nint, NativeCallResult>? OnExecute { get; set; }

    /// <summary>GetOutput 回调；缺省返回 NONE。</summary>
    public Func<int, NativeValue>? OnGetOutput { get; set; }

    /// <summary>最近一次 Execute 收到的输入副本。</summary>
    public NativeValue[]? LastInputs { get; private set; }

    /// <summary>Execute 的最大并发数。</summary>
    public int MaxConcurrency { get; private set; }

    /// <summary>调用序列："create:T"、"set:N=V"、"execute"、"get:i"、"destroy:h"。</summary>
    public IReadOnlyList<string> Calls
    {
        get { lock (_sync) return [.. _calls]; }
    }

    /// <summary>某类调用（按前缀）的次数。</summary>
    public int Count(string prefix) => Calls.Count(c => c.StartsWith(prefix, StringComparison.Ordinal));

    /// <summary>参数推送记录（"N=V"）。</summary>
    public IReadOnlyList<string> SetCalls => [.. Calls.Where(c => c.StartsWith("set:", StringComparison.Ordinal)).Select(c => c[4..])];

    /// <summary>把数组拷贝到原生内存并返回地址。</summary>
    public nint Alloc<T>(T[] data) where T : unmanaged
    {
        var bytes = (nuint)(data.Length * sizeof(T));
        var p = (nint)NativeMemory.Alloc(bytes == 0 ? 1 : bytes);
        data.AsSpan().CopyTo(new Span<T>((void*)p, data.Length));
        lock (_sync) _allocations.Add(p);
        return p;
    }

    /// <summary>以 NUL 结尾的 UTF-8 字符串。</summary>
    public nint AllocUtf8(string text) => Alloc([.. System.Text.Encoding.UTF8.GetBytes(text), (byte)0]);

    public NativeCallResult Create(string typeName, out NativeOperatorHandle? handle)
    {
        Record($"create:{typeName}");
        var result = OnCreate?.Invoke(typeName) ?? NativeCallResult.Ok;
        if (!result.IsOk)
        {
            handle = null;
            return result;
        }
        handle = new NativeOperatorHandle((nint)Interlocked.Increment(ref _next), this);
        return result;
    }

    public NativeCallResult SetParam(NativeOperatorHandle handle, string name, string value)
    {
        Record($"set:{name}={value}");
        return OnSetParam?.Invoke(name, value) ?? NativeCallResult.Ok;
    }

    public NativeCallResult Execute(NativeOperatorHandle handle, ReadOnlySpan<NativeValue> inputs, int* cancelFlag)
    {
        var active = Interlocked.Increment(ref _active);
        lock (_sync) MaxConcurrency = Math.Max(MaxConcurrency, active);
        try
        {
            Record("execute");
            var copy = inputs.ToArray();
            LastInputs = copy;
            return OnExecute?.Invoke(copy, (nint)cancelFlag) ?? NativeCallResult.Ok;
        }
        finally
        {
            Interlocked.Decrement(ref _active);
        }
    }

    public NativeCallResult GetOutput(NativeOperatorHandle handle, int index, out NativeValue value)
    {
        Record($"get:{index}");
        value = OnGetOutput?.Invoke(index) ?? default;
        return NativeCallResult.Ok;
    }

    public void Destroy(nint op) => Record($"destroy:{op}");

    public void Dispose()
    {
        lock (_sync)
        {
            foreach (var p in _allocations) NativeMemory.Free((void*)p);
            _allocations.Clear();
        }
    }

    private void Record(string call)
    {
        lock (_sync) _calls.Add(call);
    }
}
