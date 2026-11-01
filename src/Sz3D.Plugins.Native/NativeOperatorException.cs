using Sz3D.Plugins.Native.Interop;

namespace Sz3D.Plugins.Native;

/// <summary>C++ 算子调用失败（状态码非 OK 且非取消）时抛出的异常。</summary>
internal sealed class NativeOperatorException : Exception
{
    /// <summary>创建异常，消息格式为 <c>[{C 枚举名}] {message}</c>。</summary>
    /// <param name="status">原生状态码（可以是第三方自定义码）。</param>
    /// <param name="message">原因（通常来自 <c>sz3d_last_error</c>）。</param>
    public NativeOperatorException(NativeStatus status, string message)
        : base($"[{NativeStatusNames.ToAbiName(status)}] {message}")
    {
        Status = status;
        Reason = message;
    }

    /// <summary>原生状态码。</summary>
    public NativeStatus Status { get; }

    /// <summary>不带状态名前缀的原因文本。</summary>
    public string Reason { get; }
}
