namespace Sz3D.Plugins.Native.Interop;

/// <summary>一次原生调用的结果；失败时 <see cref="Error"/> 为同一线程紧接着读取的 <c>sz3d_last_error</c>。</summary>
/// <param name="Status">状态码。</param>
/// <param name="Error">错误文本；成功时为空串。</param>
internal readonly record struct NativeCallResult(NativeStatus Status, string Error)
{
    /// <summary>成功结果。</summary>
    public static NativeCallResult Ok { get; } = new(NativeStatus.Ok, "");

    /// <summary>是否成功。</summary>
    public bool IsOk => Status == NativeStatus.Ok;
}
