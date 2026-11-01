using System.Runtime.InteropServices;

namespace Sz3D.Plugins.Native.Interop;

/// <summary>
/// 原生算子实例句柄。最后一次 <c>DangerousRelease</c>（或未被引用时的 Dispose / 终结）调用 <c>sz3d_destroy</c>，恰好一次。
/// 宿主从不卸载已注册算子的库，因此终结时函数指针始终有效（D3）。
/// </summary>
internal sealed class NativeOperatorHandle : SafeHandle
{
    private readonly INativeOperatorLibrary _owner;

    /// <summary>包装一个由 <c>sz3d_create</c> 返回的实例指针。</summary>
    /// <param name="op">非 0 的实例指针。</param>
    /// <param name="owner">创建该实例的库，负责 destroy。</param>
    public NativeOperatorHandle(nint op, INativeOperatorLibrary owner)
        : base(0, ownsHandle: true)
    {
        ArgumentNullException.ThrowIfNull(owner);
        _owner = owner;
        SetHandle(op);
    }

    /// <inheritdoc />
    public override bool IsInvalid => handle == 0;

    /// <inheritdoc />
    protected override bool ReleaseHandle()
    {
        _owner.Destroy(handle);
        return true;
    }
}
