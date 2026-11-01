namespace Sz3D.Plugins.Native.Descriptors;

/// <summary>解析并校验后的插件描述。</summary>
/// <param name="PluginId">插件标识。</param>
/// <param name="PluginName">插件显示名。</param>
/// <param name="Version">插件版本。</param>
/// <param name="Operators">通过校验的算子（可能为空：全部被逐个跳过）。</param>
internal sealed record NativePluginDescription(
    string PluginId,
    string PluginName,
    string Version,
    IReadOnlyList<NativeOperatorType> Operators);
