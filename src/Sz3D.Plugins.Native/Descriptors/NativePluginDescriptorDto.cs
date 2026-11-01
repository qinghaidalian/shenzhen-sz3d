using System.Text.Json;

namespace Sz3D.Plugins.Native.Descriptors;

/// <summary>自描述 JSON 根对象（D2.4）。算子保留为原始元素，逐个反序列化，以便坏算子只跳过自己。</summary>
internal sealed class NativePluginDescriptorDto
{
    /// <summary>ABI 版本，必须为 1。</summary>
    public int? AbiVersion { get; set; }

    /// <summary>插件标识（小写点分）。</summary>
    public string? PluginId { get; set; }

    /// <summary>插件显示名。</summary>
    public string? PluginName { get; set; }

    /// <summary>插件版本。</summary>
    public string? Version { get; set; }

    /// <summary>算子数组（原始 JSON 元素）。</summary>
    public List<JsonElement>? Operators { get; set; }
}
