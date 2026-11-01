using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using Sz3D.Core.Infrastructure.Contracts;
using Sz3D.Presentation.WPF.Tests.Fakes;
using Sz3D.Presentation.WPF.ViewModels;
using Sz3D.Presentation.WPF.Views.Parameters;

namespace Sz3D.Presentation.WPF.Tests.Views;

/// <summary>参数编辑模板：选择器映射、分组标题可见性、滑条模板实例化不写回、面板模板替换。</summary>
public sealed class ParameterEditorTemplateSelectorTests
{
    private static ParameterViewModel Vm(FakeParameterSource source) => new(source, source.Descriptors[0]);

    private static ParameterDescriptor D(ParameterKind kind, double? min = null, double? max = null, string? group = null) =>
        new("P", "P", kind, kind.ToString(), "1", min, max, Options: kind == ParameterKind.Enum ? ["1", "2"] : null, Group: group);

    [Fact]
    public void Selector_ReturnsTemplatePerEditorKind_AndNullForOtherItems()
    {
        StaTestHelper.Run(() =>
        {
            var dict = StaTestHelper.LoadParameterEditors();
            var selector = (ParameterEditorTemplateSelector)dict["ParameterEditorSelector"];
            var host = new ContentPresenter();

            (ParameterDescriptor Descriptor, string Key)[] cases =
            [
                (D(ParameterKind.String), "TextEditorTemplate"),
                (D(ParameterKind.Int), "TextEditorTemplate"),
                (D(ParameterKind.Bool), "BoolEditorTemplate"),
                (D(ParameterKind.Double, 0, 10), "NumericRangeEditorTemplate"),
                (D(ParameterKind.Enum), "EnumEditorTemplate"),
                (D(ParameterKind.FilePath), "FilePathEditorTemplate"),
            ];
            foreach (var (descriptor, key) in cases)
            {
                var template = selector.SelectTemplate(Vm(new FakeParameterSource("O", descriptor)), host);
                Assert.NotNull(template);
                Assert.Same(dict[key], template);
            }

            Assert.Null(selector.SelectTemplate("not a parameter", host));
            Assert.Null(selector.SelectTemplate(null, host));
        });
    }

    [Theory]
    [InlineData(false, Visibility.Collapsed)]
    [InlineData(true, Visibility.Visible)]
    public void GroupHeader_VisibilityFollowsShowGroupHeader(bool show, Visibility expected)
    {
        StaTestHelper.Run(() =>
        {
            var dict = StaTestHelper.LoadParameterEditors();
            var vm = Vm(new FakeParameterSource("O", D(ParameterKind.String, group: show ? "G" : null)));
            vm.ShowGroupHeader = show;

            var root = Instantiate(vm, (DataTemplate)dict["TextEditorTemplate"]);
            var header = FindVisual<TextBlock>(root)
                .Single(t => BindingOperations.GetBinding(t, TextBlock.TextProperty)?.Path.Path == "Group");

            Assert.Equal(expected, header.Visibility);
        });
    }

    [Fact]
    public void NumericRangeTemplate_Instantiation_DoesNotWriteBack()
    {
        StaTestHelper.Run(() =>
        {
            var dict = StaTestHelper.LoadParameterEditors();
            var source = new FakeParameterSource("O",
                new ParameterDescriptor("P", "P", ParameterKind.Double, "Double", "5000", 0.001, 10000, 0.5));
            var vm = Vm(source);

            var root = Instantiate(vm, (DataTemplate)dict["NumericRangeEditorTemplate"]);
            var slider = Assert.Single(FindVisual<Slider>(root));

            Assert.Equal(0, source.SetValueCalls);
            Assert.Equal("5000", vm.SerializedValue);
            Assert.Equal(5000, slider.Value);
            Assert.Equal(0.001, slider.Minimum);
            Assert.Equal(10000, slider.Maximum);
        });
    }

    [Fact]
    public void Binder_ReplacesInlineTemplate_OnParametersItemsControl()
    {
        StaTestHelper.Run(() =>
        {
            var itemsControl = new ItemsControl { ItemTemplate = new DataTemplate() };
            itemsControl.SetBinding(ItemsControl.ItemsSourceProperty, new Binding("Parameters"));
            var root = new Grid();
            root.Children.Add(new StackPanel { Children = { new TextBlock(), itemsControl } });
            var selector = new ParameterEditorTemplateSelector();

            Assert.True(ParameterPanelTemplateBinder.Apply(root, selector));
            Assert.Null(itemsControl.ItemTemplate);
            Assert.Same(selector, itemsControl.ItemTemplateSelector);
        });
    }

    [Fact]
    public void Binder_ReturnsFalse_WhenNoParametersItemsControl()
    {
        StaTestHelper.Run(() =>
        {
            var other = new ItemsControl();
            other.SetBinding(ItemsControl.ItemsSourceProperty, new Binding("Other"));
            var root = new Grid { Children = { other, new ItemsControl() } };
            var selector = new ParameterEditorTemplateSelector();

            Assert.False(ParameterPanelTemplateBinder.Apply(root, selector));
            Assert.False(ParameterPanelTemplateBinder.Apply(null, selector));
            Assert.Null(other.ItemTemplateSelector);
        });
    }

    /// <summary>
    /// 实例化模板并完成一次布局（Measure/Arrange/UpdateLayout），返回模板根所在的呈现器。
    /// 未显示的 Window 不会生成可视树，因此直接对呈现器布局。
    /// </summary>
    private static ContentPresenter Instantiate(ParameterViewModel vm, DataTemplate template)
    {
        var presenter = new ContentPresenter { Content = vm, ContentTemplate = template };
        presenter.Measure(new Size(400, 200));
        presenter.Arrange(new Rect(0, 0, 400, 200));
        presenter.UpdateLayout();
        return presenter;
    }

    private static IEnumerable<T> FindVisual<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) yield return match;
            foreach (var nested in FindVisual<T>(child))
                yield return nested;
        }
    }
}
