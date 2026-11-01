using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace Sz3D.Presentation.WPF.Views.Parameters;

/// <summary>
/// 运行期把属性面板参数列表（<c>ItemsSource</c> 绑定 <c>Parameters</c> 的 <see cref="ItemsControl"/>）
/// 的内联模板替换为统一的模板选择器。这样无需修改 MainWindow.xaml。
/// </summary>
public static class ParameterPanelTemplateBinder
{
    /// <summary>参数列表 <c>ItemsSource</c> 的绑定路径。</summary>
    private const string ParametersPath = "Parameters";

    /// <summary>在逻辑树中查找参数列表并改用 <paramref name="selector"/>。</summary>
    /// <param name="root">查找起点；为 <c>null</c> 时返回 <c>false</c>。</param>
    /// <param name="selector">要应用的模板选择器。</param>
    /// <returns>找到并替换时为 <c>true</c>；树中没有参数列表时为 <c>false</c>。</returns>
    public static bool Apply(DependencyObject? root, DataTemplateSelector selector)
    {
        ArgumentNullException.ThrowIfNull(selector);
        if (root is null) return false;

        var target = Find(root);
        if (target is null) return false;

        target.ClearValue(ItemsControl.ItemTemplateProperty);
        target.ItemTemplateSelector = selector;
        return true;
    }

    /// <summary>深度优先遍历逻辑树，返回第一个 ItemsSource 绑定路径为 Parameters 的 ItemsControl。</summary>
    private static ItemsControl? Find(DependencyObject node)
    {
        if (node is ItemsControl ic &&
            BindingOperations.GetBinding(ic, ItemsControl.ItemsSourceProperty)?.Path?.Path == ParametersPath)
            return ic;

        foreach (var child in LogicalTreeHelper.GetChildren(node).OfType<DependencyObject>())
        {
            var found = Find(child);
            if (found is not null) return found;
        }
        return null;
    }
}
