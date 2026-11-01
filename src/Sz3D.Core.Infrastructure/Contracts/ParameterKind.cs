namespace Sz3D.Core.Infrastructure.Contracts;

/// <summary>参数编辑类型，决定属性面板使用的编辑器与值校验规则。</summary>
public enum ParameterKind
{
    /// <summary>任意文本。</summary>
    String,
    /// <summary>64 位有符号整数。</summary>
    Int,
    /// <summary>有限双精度浮点数。</summary>
    Double,
    /// <summary>布尔值（True / False）。</summary>
    Bool,
    /// <summary>从固定选项中选一项。</summary>
    Enum,
    /// <summary>文件路径（文本，面板提供浏览按钮）。</summary>
    FilePath,
}
