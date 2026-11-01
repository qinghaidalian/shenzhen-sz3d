namespace Sz3D.Core.Infrastructure.Contracts;

/// <summary>统一参数描述符——C# [NodeParameter] 与 C++ 自描述参数的共同形态。</summary>
/// <param name="Name">持久化键（NodeDto.Parameters 的 key），节点内唯一。</param>
/// <param name="DisplayName">面板标签；缺省等于 <paramref name="Name"/>。</param>
/// <param name="Kind">参数编辑类型。</param>
/// <param name="ValueTypeName">用于 warning 文案的类型名：C# 为 PropertyType.Name；原生为 "Int"/"Double"/...。</param>
/// <param name="DefaultValue">
/// 原生：解析器保证非 null（描述符给出或推导，均已规范化），只用作宿主缓存初值，宿主不依赖原生初值；C#：null。
/// </param>
/// <param name="Minimum">最小值（仅 Int / Double），null 表示未设置。</param>
/// <param name="Maximum">最大值（仅 Int / Double），null 表示未设置。</param>
/// <param name="Step">步长（仅 Int / Double），null 表示未设置。</param>
/// <param name="Unit">单位文本，显示在标签后。</param>
/// <param name="Options">可选项（仅 Enum）。</param>
/// <param name="Description">参数说明，显示为提示。</param>
/// <param name="Group">分组名，null 表示不分组。</param>
/// <param name="FileFilter">文件过滤器（仅 FilePath），WPF 过滤器语法。</param>
public sealed record ParameterDescriptor(
    string Name,
    string DisplayName,
    ParameterKind Kind,
    string ValueTypeName,
    string? DefaultValue = null,
    double? Minimum = null,
    double? Maximum = null,
    double? Step = null,
    string? Unit = null,
    IReadOnlyList<string>? Options = null,
    string? Description = null,
    string? Group = null,
    string? FileFilter = null);
