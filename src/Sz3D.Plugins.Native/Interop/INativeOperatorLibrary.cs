namespace Sz3D.Plugins.Native.Interop;

/// <summary>
/// 一个已加载的 C++ 算子库（对 8 个 <c>sz3d_*</c> 导出的封装）。存在此接口是为了在单元测试中用 fake 替代真实 DLL。
/// 除 <see cref="Destroy"/> 外，所有方法都在调用线程上紧接着失败调用读取 <c>sz3d_last_error</c>。
/// 对同一实例的调用由调用方串行化（D6）。
/// </summary>
internal unsafe interface INativeOperatorLibrary
{
    /// <summary>调用 <c>sz3d_create</c>。</summary>
    /// <param name="typeName">算子类型名。</param>
    /// <param name="handle">成功时为新实例的句柄，失败时为 null。</param>
    /// <returns>调用结果。</returns>
    NativeCallResult Create(string typeName, out NativeOperatorHandle? handle);

    /// <summary>调用 <c>sz3d_set_param</c>。调用方须已对 <paramref name="handle"/> 执行 DangerousAddRef。</summary>
    /// <param name="handle">算子实例。</param>
    /// <param name="name">参数名。</param>
    /// <param name="value">规范化后的参数值。</param>
    /// <returns>调用结果。</returns>
    NativeCallResult SetParam(NativeOperatorHandle handle, string name, string value);

    /// <summary>调用 <c>sz3d_execute</c>。调用方须已对 <paramref name="handle"/> 执行 DangerousAddRef。</summary>
    /// <param name="handle">算子实例。</param>
    /// <param name="inputs">按描述符输入顺序排列的输入值；为空时向原生传 NULL。</param>
    /// <param name="cancelFlag">宿主写、DLL 只读的取消标志，可为 null。</param>
    /// <returns>调用结果。</returns>
    NativeCallResult Execute(NativeOperatorHandle handle, ReadOnlySpan<NativeValue> inputs, int* cancelFlag);

    /// <summary>调用 <c>sz3d_get_output</c>。返回的指针在该实例下一次执行或销毁前有效。</summary>
    /// <param name="handle">算子实例。</param>
    /// <param name="index">输出索引（描述符 outputs 顺序）。</param>
    /// <param name="value">输出值。</param>
    /// <returns>调用结果。</returns>
    NativeCallResult GetOutput(NativeOperatorHandle handle, int index, out NativeValue value);

    /// <summary>调用 <c>sz3d_destroy</c>；只由 <see cref="NativeOperatorHandle"/> 在释放时调用，恰好一次。</summary>
    /// <param name="op">原生实例指针。</param>
    void Destroy(nint op);
}
