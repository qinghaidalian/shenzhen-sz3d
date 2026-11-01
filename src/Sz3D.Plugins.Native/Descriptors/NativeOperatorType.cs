using Sz3D.Core.Infrastructure.Contracts;
using Sz3D.Plugins.Native.Interop;

namespace Sz3D.Plugins.Native.Descriptors;

/// <summary>校验后的 C++ 算子类型信息，同类型的所有节点实例共享。</summary>
internal sealed class NativeOperatorType
{
    /// <summary>创建类型信息。</summary>
    /// <param name="library">提供该算子的库。</param>
    /// <param name="pluginId">插件标识。</param>
    /// <param name="typeName">类型名。</param>
    /// <param name="displayName">显示名。</param>
    /// <param name="category">分类。</param>
    /// <param name="description">说明。</param>
    /// <param name="version">版本。</param>
    /// <param name="inputs">输入端口。</param>
    /// <param name="outputs">输出端口。</param>
    /// <param name="parameters">参数描述符。</param>
    public NativeOperatorType(
        INativeOperatorLibrary library,
        string pluginId,
        string typeName,
        string displayName,
        string category,
        string description,
        string version,
        IReadOnlyList<NativePort> inputs,
        IReadOnlyList<NativePort> outputs,
        IReadOnlyList<ParameterDescriptor> parameters)
    {
        ArgumentNullException.ThrowIfNull(library);
        Library = library;
        PluginId = pluginId;
        TypeName = typeName;
        DisplayName = displayName;
        Category = category;
        Description = description;
        Version = version;
        Inputs = inputs;
        Outputs = outputs;
        Parameters = parameters;
        InputPorts = [.. inputs.Select(p => new PortDescriptor(p.Name, p.ClrType, PortDirection.Input))];
        OutputPorts = [.. outputs.Select(p => new PortDescriptor(p.Name, p.ClrType, PortDirection.Output))];
    }

    /// <summary>提供该算子的库。</summary>
    public INativeOperatorLibrary Library { get; }

    /// <summary>插件标识。</summary>
    public string PluginId { get; }

    /// <summary>类型名（<c>sz3d_create</c> 的参数）。</summary>
    public string TypeName { get; }

    /// <summary>显示名。</summary>
    public string DisplayName { get; }

    /// <summary>分类。</summary>
    public string Category { get; }

    /// <summary>说明。</summary>
    public string Description { get; }

    /// <summary>版本。</summary>
    public string Version { get; }

    /// <summary>输入端口（ABI 顺序）。</summary>
    public IReadOnlyList<NativePort> Inputs { get; }

    /// <summary>输出端口（ABI 顺序）。</summary>
    public IReadOnlyList<NativePort> Outputs { get; }

    /// <summary>参数描述符（面板顺序），DefaultValue 均已规范化且非 null。</summary>
    public IReadOnlyList<ParameterDescriptor> Parameters { get; }

    /// <summary>NodeBase 输入端口定义。</summary>
    public IReadOnlyList<PortDescriptor> InputPorts { get; }

    /// <summary>NodeBase 输出端口定义。</summary>
    public IReadOnlyList<PortDescriptor> OutputPorts { get; }

    /// <summary>目录 TypeId：<c>{pluginId}:{typeName}</c>。</summary>
    public string TypeId => $"{PluginId}:{TypeName}";
}
