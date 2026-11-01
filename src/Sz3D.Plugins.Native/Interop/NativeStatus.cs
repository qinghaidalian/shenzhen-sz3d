namespace Sz3D.Plugins.Native.Interop;

/// <summary><c>sz3d_status</c>；成员值与 C 枚举一一对应。第三方 DLL 可能返回不在此列的自定义码。</summary>
internal enum NativeStatus
{
    /// <summary>SZ3D_OK。</summary>
    Ok = 0,
    /// <summary>SZ3D_E_INVALID_ARGUMENT。</summary>
    InvalidArgument = 1,
    /// <summary>SZ3D_E_UNKNOWN_TYPE。</summary>
    UnknownType = 2,
    /// <summary>SZ3D_E_UNKNOWN_PARAM。</summary>
    UnknownParam = 3,
    /// <summary>SZ3D_E_INVALID_PARAM_VALUE。</summary>
    InvalidParamValue = 4,
    /// <summary>SZ3D_E_MISSING_INPUT。</summary>
    MissingInput = 5,
    /// <summary>SZ3D_E_INPUT_TYPE_MISMATCH。</summary>
    InputTypeMismatch = 6,
    /// <summary>SZ3D_E_CANCELLED。</summary>
    Cancelled = 7,
    /// <summary>SZ3D_E_EXECUTION_FAILED。</summary>
    ExecutionFailed = 8,
    /// <summary>SZ3D_E_OUT_OF_MEMORY。</summary>
    OutOfMemory = 9,
    /// <summary>SZ3D_E_INTERNAL。</summary>
    Internal = 10,
}
