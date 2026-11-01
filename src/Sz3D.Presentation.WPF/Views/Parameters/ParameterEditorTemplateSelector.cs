using System.Windows;
using System.Windows.Controls;
using Sz3D.Presentation.WPF.ViewModels;

namespace Sz3D.Presentation.WPF.Views.Parameters;

/// <summary>按 <see cref="ParameterViewModel.EditorKind"/> 为属性面板参数选择编辑模板。</summary>
public sealed class ParameterEditorTemplateSelector : DataTemplateSelector
{
    /// <summary>文本框模板。</summary>
    public DataTemplate? TextTemplate { get; set; }

    /// <summary>复选框模板。</summary>
    public DataTemplate? BoolTemplate { get; set; }

    /// <summary>文本框 + 滑条模板。</summary>
    public DataTemplate? NumericRangeTemplate { get; set; }

    /// <summary>下拉框模板。</summary>
    public DataTemplate? EnumTemplate { get; set; }

    /// <summary>文本框 + 浏览按钮模板。</summary>
    public DataTemplate? FilePathTemplate { get; set; }

    /// <summary>返回与参数编辑器种类对应的模板。</summary>
    /// <param name="item">数据项；不是 <see cref="ParameterViewModel"/> 时返回 <c>null</c>。</param>
    /// <param name="container">承载数据项的容器元素。</param>
    /// <returns>对应的模板；无法匹配时为 <c>null</c>。</returns>
    public override DataTemplate? SelectTemplate(object? item, DependencyObject container) =>
        item is ParameterViewModel vm
            ? vm.EditorKind switch
            {
                ParameterEditorKind.Bool         => BoolTemplate,
                ParameterEditorKind.NumericRange => NumericRangeTemplate,
                ParameterEditorKind.Enum         => EnumTemplate,
                ParameterEditorKind.FilePath     => FilePathTemplate,
                _                                => TextTemplate,
            }
            : null;
}
