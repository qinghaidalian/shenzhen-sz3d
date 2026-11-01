namespace Sz3D.Plugins.Native.Descriptors;

/// <summary>描述符中的一个参数（D2.4）。</summary>
internal sealed class NativeParameterDescriptorDto
{
    /// <summary>参数名（持久化键）。</summary>
    public string? Name { get; set; }

    /// <summary>显示名。</summary>
    public string? DisplayName { get; set; }

    /// <summary>kind：int | double | bool | string | enum | filePath。</summary>
    public string? Kind { get; set; }

    /// <summary>默认值（字符串，格式按 D2.2）；缺省时由解析器推导。</summary>
    public string? Default { get; set; }

    /// <summary>最小值。</summary>
    public double? Min { get; set; }

    /// <summary>最大值。</summary>
    public double? Max { get; set; }

    /// <summary>步长。</summary>
    public double? Step { get; set; }

    /// <summary>单位。</summary>
    public string? Unit { get; set; }

    /// <summary>分组。</summary>
    public string? Group { get; set; }

    /// <summary>说明。</summary>
    public string? Description { get; set; }

    /// <summary>文件过滤器（仅 filePath）。</summary>
    public string? FileFilter { get; set; }

    /// <summary>枚举选项（仅 enum）。</summary>
    public List<string?>? Options { get; set; }
}
