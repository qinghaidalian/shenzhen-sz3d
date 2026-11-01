namespace Sz3D.Plugins.Native.Interop;

/// <summary>把 <see cref="NativeStatus"/> 映射为 abi.h 中的 C 枚举名，用于日志与异常消息。</summary>
internal static class NativeStatusNames
{
    /// <summary>返回状态码对应的 C 枚举名；未知值返回 <c>SZ3D_STATUS_{n}</c>。</summary>
    /// <param name="status">状态码。</param>
    /// <returns>C 枚举名。</returns>
    public static string ToAbiName(NativeStatus status) => status switch
    {
        NativeStatus.Ok => "SZ3D_OK",
        NativeStatus.InvalidArgument => "SZ3D_E_INVALID_ARGUMENT",
        NativeStatus.UnknownType => "SZ3D_E_UNKNOWN_TYPE",
        NativeStatus.UnknownParam => "SZ3D_E_UNKNOWN_PARAM",
        NativeStatus.InvalidParamValue => "SZ3D_E_INVALID_PARAM_VALUE",
        NativeStatus.MissingInput => "SZ3D_E_MISSING_INPUT",
        NativeStatus.InputTypeMismatch => "SZ3D_E_INPUT_TYPE_MISMATCH",
        NativeStatus.Cancelled => "SZ3D_E_CANCELLED",
        NativeStatus.ExecutionFailed => "SZ3D_E_EXECUTION_FAILED",
        NativeStatus.OutOfMemory => "SZ3D_E_OUT_OF_MEMORY",
        NativeStatus.Internal => "SZ3D_E_INTERNAL",
        _ => $"SZ3D_STATUS_{(int)status}",   // 第三方 DLL 返回的自定义码
    };
}
