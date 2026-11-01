namespace Sz3D.Presentation.WPF.ViewModels;

/// <summary>属性面板为一个参数选用的编辑器种类（驱动 DataTemplate 选择）。</summary>
public enum ParameterEditorKind
{
    /// <summary>文本框。</summary>
    Text,

    /// <summary>复选框。</summary>
    Bool,

    /// <summary>文本框 + 滑条（数值参数且最小、最大值均已设置）。</summary>
    NumericRange,

    /// <summary>下拉框。</summary>
    Enum,

    /// <summary>文本框 + 浏览按钮。</summary>
    FilePath,
}
