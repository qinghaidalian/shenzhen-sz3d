using System.IO;
using System.Runtime.InteropServices;
using Sz3D.Core.Infrastructure.Common;

namespace Sz3D.Plugins.Native.Interop;

/// <summary>
/// 通过 <see cref="NativeLibrary"/> 加载的真实 C++ 算子库，持有 8 个 <c>delegate* unmanaged</c> 导出函数指针。
/// 注册了至少一个算子的库在进程生命周期内不释放；未注册任何算子的库由调用方 <see cref="Free"/>（D3）。
/// </summary>
internal sealed unsafe class NativePluginLibrary : INativeOperatorLibrary
{
    private static readonly string[] ExportNames =
    [
        "sz3d_abi_version", "sz3d_describe", "sz3d_last_error", "sz3d_create",
        "sz3d_destroy", "sz3d_set_param", "sz3d_execute", "sz3d_get_output",
    ];

    private nint _handle;
    private readonly delegate* unmanaged<uint> _abiVersion;
    private readonly delegate* unmanaged<byte*> _describe;
    private readonly delegate* unmanaged<byte*> _lastError;
    private readonly delegate* unmanaged<byte*, nint*, int> _create;
    private readonly delegate* unmanaged<nint, void> _destroy;
    private readonly delegate* unmanaged<nint, byte*, byte*, int> _setParam;
    private readonly delegate* unmanaged<nint, NativeValue*, int, int*, int> _execute;
    private readonly delegate* unmanaged<nint, int, NativeValue*, int> _getOutput;

    private NativePluginLibrary(string path, nint handle, nint[] exports)
    {
        Path = path;
        _handle = handle;
        _abiVersion = (delegate* unmanaged<uint>)exports[0];
        _describe = (delegate* unmanaged<byte*>)exports[1];
        _lastError = (delegate* unmanaged<byte*>)exports[2];
        _create = (delegate* unmanaged<byte*, nint*, int>)exports[3];
        _destroy = (delegate* unmanaged<nint, void>)exports[4];
        _setParam = (delegate* unmanaged<nint, byte*, byte*, int>)exports[5];
        _execute = (delegate* unmanaged<nint, NativeValue*, int, int*, int>)exports[6];
        _getOutput = (delegate* unmanaged<nint, int, NativeValue*, int>)exports[7];
    }

    /// <summary>DLL 完整路径。</summary>
    public string Path { get; }

    /// <summary>加载时读取并拷贝的自描述 JSON。</summary>
    public string DescriptorJson { get; private set; } = "";

    /// <summary>加载 DLL、取 8 个导出、检查 ABI 版本并读取自描述（D10.1）。步骤 2–4 失败时释放库。</summary>
    /// <param name="path">DLL 路径。</param>
    /// <returns>成功时为库实例；失败时 Error 为完整的日志文案。</returns>
    public static Result<NativePluginLibrary> TryLoad(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        var fileName = System.IO.Path.GetFileName(path);

        nint h;
        try
        {
            h = NativeLibrary.Load(path);
        }
        catch (Exception ex)   // try 内只有 NativeLibrary.Load；失败即“未加载”，无需清理；原因随消息交给调用方记 error
        {
            return Result<NativePluginLibrary>.Fail($"C++ 算子库加载失败 {fileName}：{ex.Message}");
        }

        var exports = new nint[ExportNames.Length];
        for (var i = 0; i < ExportNames.Length; i++)
        {
            if (!NativeLibrary.TryGetExport(h, ExportNames[i], out exports[i]))
            {
                NativeLibrary.Free(h);
                return Result<NativePluginLibrary>.Fail($"{fileName} 不是有效的 Sz3D C++ 算子库：缺少导出 {ExportNames[i]}");
            }
        }

        var library = new NativePluginLibrary(path, h, exports);
        var version = library._abiVersion();
        if (version != NativeAbiConstants.AbiVersion)
        {
            library.Free();
            return Result<NativePluginLibrary>.Fail($"{fileName} ABI 版本 {version} 与宿主 {NativeAbiConstants.AbiVersion} 不兼容");
        }

        var p = library._describe();
        if (p is null)
        {
            var reason = library.LastError();
            library.Free();
            return Result<NativePluginLibrary>.Fail($"{fileName} 自描述失败：{reason}");
        }
        if (!NativeStrings.TryRead(p, NativeAbiConstants.MaxDescriptorBytes, out var json))
        {
            library.Free();
            return Result<NativePluginLibrary>.Fail($"{fileName} 自描述失败：描述符超过 1 MiB 或未以 NUL 结尾");
        }
        library.DescriptorJson = json;
        return Result<NativePluginLibrary>.Ok(library);
    }

    /// <summary>释放库句柄。只能用于没有注册任何算子的库（此时没有句柄或类型引用它）。</summary>
    public void Free()
    {
        var h = Interlocked.Exchange(ref _handle, 0);
        if (h != 0) NativeLibrary.Free(h);
    }

    /// <inheritdoc />
    public NativeCallResult Create(string typeName, out NativeOperatorHandle? handle)
    {
        ArgumentNullException.ThrowIfNull(typeName);
        handle = null;
        Span<byte> stack = stackalloc byte[Utf8Buffer.StackLimit];
        using var name = new Utf8Buffer(typeName, stack);
        nint op = 0;
        int status;
        fixed (byte* p = name)
        {
            status = _create(p, &op);
        }
        if (status != 0) return Failed(status);
        if (op == 0) return new NativeCallResult(NativeStatus.Internal, "sz3d_create 成功但返回了空句柄");
        handle = new NativeOperatorHandle(op, this);
        return NativeCallResult.Ok;
    }

    /// <inheritdoc />
    public NativeCallResult SetParam(NativeOperatorHandle handle, string name, string value)
    {
        ArgumentNullException.ThrowIfNull(handle);
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(value);
        Span<byte> nameStack = stackalloc byte[Utf8Buffer.StackLimit];
        Span<byte> valueStack = stackalloc byte[Utf8Buffer.StackLimit];
        using var nameBuffer = new Utf8Buffer(name, nameStack);
        using var valueBuffer = new Utf8Buffer(value, valueStack);
        int status;
        fixed (byte* n = nameBuffer)
        fixed (byte* v = valueBuffer)
        {
            status = _setParam(handle.DangerousGetHandle(), n, v);
        }
        return status == 0 ? NativeCallResult.Ok : Failed(status);
    }

    /// <inheritdoc />
    public NativeCallResult Execute(NativeOperatorHandle handle, ReadOnlySpan<NativeValue> inputs, int* cancelFlag)
    {
        ArgumentNullException.ThrowIfNull(handle);
        int status;
        fixed (NativeValue* p = inputs)   // 空 span 得到 NULL，ABI 允许 input_count == 0 时 inputs 为 NULL
        {
            status = _execute(handle.DangerousGetHandle(), p, inputs.Length, cancelFlag);
        }
        return status == 0 ? NativeCallResult.Ok : Failed(status);
    }

    /// <inheritdoc />
    public NativeCallResult GetOutput(NativeOperatorHandle handle, int index, out NativeValue value)
    {
        ArgumentNullException.ThrowIfNull(handle);
        NativeValue v = default;
        var status = _getOutput(handle.DangerousGetHandle(), index, &v);
        value = v;
        return status == 0 ? NativeCallResult.Ok : Failed(status);
    }

    /// <inheritdoc />
    public void Destroy(nint op) => _destroy(op);

    private NativeCallResult Failed(int status) => new((NativeStatus)status, LastError());

    private string LastError()
    {
        var p = _lastError();
        if (p is null) return "";
        return NativeStrings.TryRead(p, NativeAbiConstants.MaxStringBytes, out var text) ? text : "(错误信息过长)";
    }
}
