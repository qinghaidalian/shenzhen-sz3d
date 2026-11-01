using System.Runtime.InteropServices;
using Sz3D.Core.Infrastructure;
using Sz3D.Core.Infrastructure.Common;
using Sz3D.Core.Infrastructure.Contracts;
using Sz3D.Core.Infrastructure.Parameters;
using Sz3D.Plugins.Native.Descriptors;
using Sz3D.Plugins.Native.Interop;
using Sz3D.Plugins.Native.Marshalling;

namespace Sz3D.Plugins.Native;

/// <summary>
/// 画布上的一个 C++ 算子节点（D6、D9.3、D10.2）。
/// 参数只写托管缓存（_paramsGate），执行时在 _gate 内取快照推送给原生实例：首次全量，之后只推改动项。
/// 原生实例在首次执行时于线程池惰性创建。锁顺序固定为 _gate → _paramsGate；Dispose 不取锁、不阻塞。
/// </summary>
internal sealed class NativeOperatorNode : NodeBase, INodeParameterSource, IDisposable
{
    private readonly NativeOperatorType _type;
    private readonly Dictionary<string, string> _values = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _pushed = new(StringComparer.Ordinal);   // 仅在 _gate 内访问
    private readonly Dictionary<string, ParameterDescriptor> _descriptorsByName = new(StringComparer.Ordinal);
    private readonly Lock _gate = new();
    private readonly Lock _paramsGate = new();
    private NativeOperatorHandle? _handle;
    private int _disposed;

    /// <summary>为指定类型创建节点；参数缓存初始为各描述符（已规范化）的默认值。</summary>
    /// <param name="type">共享的算子类型信息。</param>
    public NativeOperatorNode(NativeOperatorType type)
    {
        ArgumentNullException.ThrowIfNull(type);
        _type = type;
        foreach (var d in type.Parameters)
        {
            _descriptorsByName[d.Name] = d;
            _values[d.Name] = d.DefaultValue ?? "";
        }
    }

    /// <inheritdoc />
    public override IReadOnlyList<PortDescriptor> InputPorts => _type.InputPorts;

    /// <inheritdoc />
    public override IReadOnlyList<PortDescriptor> OutputPorts => _type.OutputPorts;

    /// <inheritdoc />
    public string OwnerName => _type.TypeName;

    /// <inheritdoc />
    public IReadOnlyList<ParameterDescriptor> Descriptors => _type.Parameters;

    /// <inheritdoc />
    public string GetValue(string name)
    {
        lock (_paramsGate)
        {
            return _values.GetValueOrDefault(name, "");
        }
    }

    /// <inheritdoc />
    public Result SetValue(string name, string? value)
    {
        if (value is null) return Result.Fail("值不能为空");
        if (name is null || !_descriptorsByName.TryGetValue(name, out var descriptor)) return Result.Fail("未知参数");
        var normalized = ParameterValueCodec.Normalize(descriptor, value);
        if (!normalized.IsSuccess) return Result.Fail(normalized.Error);
        lock (_paramsGate)
        {
            _values[name] = normalized.Value!;
        }
        return Result.Ok();
    }

    /// <inheritdoc />
    public override async Task ExecuteAsync(INodeExecutionContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        object?[] outputs;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var inputs = CollectInputs(context);
            // 不用 ConfigureAwait(false)：之后的 SetOutput 必须回到调用方上下文（UiContext 的 store 只能在 UI 线程访问）
            outputs = await Task.Run(() => RunNative(inputs, cancellationToken), cancellationToken);
        }
        catch (Exception)
        {
            /* 只清理同名输入残留；日志由 NodeEditorViewModel 的失败路径统一记录 */
            foreach (var port in _type.Outputs) context.SetOutput<object?>(port.Name, null);
            throw;
        }
        // 每个声明的输出都写入（NONE → null），覆盖同名输入键
        for (var i = 0; i < _type.Outputs.Count; i++)
            context.SetOutput<object?>(_type.Outputs[i].Name, outputs[i]);
    }

    /// <summary>非阻塞释放：执行中的调用持有句柄引用，真正的 sz3d_destroy 推迟到最后一次 DangerousRelease。</summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        Interlocked.Exchange(ref _handle, null)?.Dispose();
    }

    private object?[] CollectInputs(INodeExecutionContext context)
    {
        var inputs = new object?[_type.Inputs.Count];
        for (var i = 0; i < inputs.Length; i++)
        {
            var port = _type.Inputs[i];
            object? value;
            try
            {
                value = context.GetInput<object>(port.Name);
            }
            catch (InvalidOperationException)   // UiContext 对未连线 / 无数据的端口抛此异常，视为 NONE；必需端口随后报错
            {
                value = null;
            }
            if (value is null)
            {
                if (!port.Optional) throw new InvalidOperationException($"输入端口 '{port.Name}' 没有数据。");
            }
            else if (!port.ClrType.IsInstanceOfType(value))
            {
                throw new InvalidOperationException($"输入端口 '{port.Name}' 类型应为 {port.ClrType.Name}，实际为 {value.GetType().Name}");
            }
            inputs[i] = value;
        }
        return inputs;
    }

    private object?[] RunNative(object?[] inputs, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
            var handle = Volatile.Read(ref _handle);
            if (handle is null)
            {
                var created = _type.Library.Create(_type.TypeName, out var newHandle);   // 句柄尚未对外可见，无需 AddRef
                if (!created.IsOk || newHandle is null) throw new NativeOperatorException(created.Status, created.Error);
                handle = newHandle;
                _pushed.Clear();
                Interlocked.Exchange(ref _handle, handle);   // 全栅栏：下一行对 _disposed 的读不会被重排到写之前
                if (Volatile.Read(ref _disposed) != 0)       // Dispose 发生在 Create 期间
                {
                    Interlocked.Exchange(ref _handle, null)?.Dispose();
                    throw new ObjectDisposedException(GetType().FullName);
                }
            }

            var added = false;
            try
            {
                handle.DangerousAddRef(ref added);   // 句柄已被 Dispose 时抛 ObjectDisposedException，未触碰原生指针
                PushParameters(handle);
                using var pinned = NativeInputMarshaller.Marshal(_type.Inputs, inputs);
                return Execute(handle, pinned, cancellationToken);
            }
            finally
            {
                if (added) handle.DangerousRelease();
            }
        }
    }

    /// <summary>快照参数缓存，只推送与 _pushed 不同（或未推送过）的项；成功一项记一项。</summary>
    private void PushParameters(NativeOperatorHandle handle)
    {
        Dictionary<string, string> snapshot;
        lock (_paramsGate)
        {
            snapshot = new Dictionary<string, string>(_values, StringComparer.Ordinal);
        }
        foreach (var descriptor in _type.Parameters)
        {
            var value = snapshot[descriptor.Name];
            if (_pushed.TryGetValue(descriptor.Name, out var pushed) && pushed == value) continue;
            var result = _type.Library.SetParam(handle, descriptor.Name, value);
            if (!result.IsOk)
                throw new NativeOperatorException(NativeStatus.InvalidParamValue, $"参数 {descriptor.Name}：{result.Error}");
            _pushed[descriptor.Name] = value;
        }
    }

    private unsafe object?[] Execute(NativeOperatorHandle handle, PinnedInputs pinned, CancellationToken cancellationToken)
    {
        // NativeMemory.AllocZeroed 至少 8 字节对齐，满足 SDK 侧 std::atomic_ref<int32_t> 的对齐要求
        var flag = (int*)NativeMemory.AllocZeroed(sizeof(int));
        var registration = default(CancellationTokenRegistration);
        try
        {
            registration = cancellationToken.Register(static state => Volatile.Write(ref *(int*)(nint)state!, 1), (nint)flag);
            var result = _type.Library.Execute(handle, pinned.Values, flag);
            if (result.Status == NativeStatus.Cancelled) throw new OperationCanceledException(cancellationToken);
            if (!result.IsOk) throw new NativeOperatorException(result.Status, result.Error);

            var outputs = new object?[_type.Outputs.Count];
            for (var i = 0; i < outputs.Length; i++)
            {
                var got = _type.Library.GetOutput(handle, i, out var value);
                if (!got.IsOk) throw new NativeOperatorException(got.Status, got.Error);
                outputs[i] = NativeOutputReader.Read(_type.Outputs[i], value);
            }
            return outputs;
        }
        finally
        {
            registration.Dispose();   // 等待正在执行的回调结束后才释放标志
            NativeMemory.Free(flag);
        }
    }
}
