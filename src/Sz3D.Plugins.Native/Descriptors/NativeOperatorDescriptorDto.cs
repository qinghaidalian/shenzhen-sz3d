namespace Sz3D.Plugins.Native.Descriptors;

/// <summary>描述符中的一个算子（D2.4）。</summary>
internal sealed class NativeOperatorDescriptorDto
{
    /// <summary>类型名（插件内唯一）。</summary>
    public string? TypeName { get; set; }

    /// <summary>显示名。</summary>
    public string? DisplayName { get; set; }

    /// <summary>分类。</summary>
    public string? Category { get; set; }

    /// <summary>说明。</summary>
    public string? Description { get; set; }

    /// <summary>算子版本。</summary>
    public string? Version { get; set; }

    /// <summary>输入端口（声明顺序即 ABI 输入顺序）。</summary>
    public List<NativePortDescriptorDto?>? Inputs { get; set; }

    /// <summary>输出端口（声明顺序即 <c>sz3d_get_output</c> 索引）。</summary>
    public List<NativePortDescriptorDto?>? Outputs { get; set; }

    /// <summary>参数（声明顺序即面板顺序）。</summary>
    public List<NativeParameterDescriptorDto?>? Parameters { get; set; }
}
