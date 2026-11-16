using Sz3D.Core.Infrastructure.Contracts;
using Sz3D.Plugins.Percipio.Nodes;

namespace Sz3D.Plugins.Percipio;

/// <summary>
/// Percipio camera plugin for RVS.
/// Provides 3D camera acquisition nodes for Percipio GM461-E1 and similar cameras.
/// </summary>
public sealed class PercipioPlugin : INodePlugin
{
    /// <summary>
    /// Unique plugin identifier.
    /// </summary>
    public string PluginId => "Sz3D.Plugins.Percipio";

    /// <summary>
    /// Display name for the plugin.
    /// </summary>
    public string PluginName => "Percipio Camera Plugin";

    /// <summary>
    /// Plugin version.
    /// </summary>
    public string Version => "1.0.0";

    /// <summary>
    /// List of node types provided by this plugin.
    /// </summary>
    public IReadOnlyList<NodeTypeDescriptor> NodeTypes =>
    [
        new NodeTypeDescriptor(
            TypeId: $"{PluginId}:PercipioCamera",
            Category: "相机 SDK",
            Name: "Percipio 3D 相机",
            Description: "图漾 3D 相机采集节点（GM461-E1 及类似型号）",
            Version: "1.0.0",
            IsPhase2: false,
            Factory: () => new PercipioCameraNode())
    ];
}
