using Sz3D.Plugins.Native.Interop;

namespace Sz3D.Plugins.Native.Descriptors;

/// <summary>校验后的端口信息。</summary>
/// <param name="Name">端口名。</param>
/// <param name="ValueType">ABI 值类型。</param>
/// <param name="ClrType">对应的 C# 端口类型（PointCloud / byte[] / double / int / bool / string）。</param>
/// <param name="Optional">输入是否可选；输出恒为 false。</param>
internal sealed record NativePort(string Name, NativeValueType ValueType, Type ClrType, bool Optional);
