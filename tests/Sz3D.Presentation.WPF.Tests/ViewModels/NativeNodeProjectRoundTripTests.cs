using System.IO;
using System.Windows;
using Sz3D.Core.Infrastructure.Contracts;
using Sz3D.Presentation.WPF.Services;
using Sz3D.Presentation.WPF.ViewModels;

namespace Sz3D.Presentation.WPF.Tests.ViewModels;

/// <summary>
/// C++ 节点的参数编辑器与 .sz3d 往返：测试输出目录中的 plugins\native 被 NodeLibrary 发现（D15、验收 6、10、11）。
/// </summary>
[Trait("Category", "Integration")]
public sealed class NativeNodeProjectRoundTripTests
{
    private const string Dll = @"plugins\native\Sz3D.Native.Algorithms.dll";
    private const string VoxelTypeId = "sz3d.native.algorithms:VoxelDownsample";

    private static OperatorDescriptor Voxel => Assert.Single(NodeLibrary.Operators, o => o.TypeId == VoxelTypeId);

    private static ParameterViewModel Param(NodeViewModel node, string name) => Assert.Single(node.Parameters, p => p.Name == name);

    [NativeFact(Dll)]
    public void NodeLibrary_ListsFourCppOperators_AndLogsLoadInfo()
    {
        var group = Assert.Single(NodeLibrary.Groups, g => g.Title == "C++ 算子");
        Assert.Equal(
            ["体素降采样 (C++)", "图像二值化 (C++)", "直通滤波 (C++)", "读取 XYZ 点云 (C++)"],   // 序数排序
            group.Items.Select(o => o.Name).Order(StringComparer.Ordinal));
        Assert.Contains(NodeLibrary.Diagnostics,
            d => d.Level == "info" && d.Message.Contains("C++ 算子库 sz3d.native.algorithms 1.0.0 已加载，算子数量=4"));
    }

    [NativeFact(Dll)]
    public void VoxelDownsample_ShowsSelfDescribedEditors()
    {
        var editor = new NodeEditorViewModel();
        var node = editor.AddOperator(Voxel, new Point());

        Assert.Equal(["LeafSize", "Method", "KeepColor"], node.Parameters.Select(p => p.Name));

        var leaf = Param(node, "LeafSize");
        Assert.Equal(ParameterEditorKind.NumericRange, leaf.EditorKind);
        Assert.Equal("体素尺寸 (mm)", leaf.Label);
        Assert.Equal(0.001, leaf.Minimum);
        Assert.Equal(10000, leaf.Maximum);
        Assert.Equal(0.5, leaf.Step);
        Assert.Equal("5", leaf.Text);
        Assert.NotNull(leaf.ToolTip);
        Assert.Contains("范围 [0.001, 10000]", leaf.ToolTip);

        var method = Param(node, "Method");
        Assert.Equal(ParameterEditorKind.Enum, method.EditorKind);
        Assert.Equal(["Centroid", "First"], method.Options);
        Assert.Equal("Centroid", method.SelectedOption);

        var keep = Param(node, "KeepColor");
        Assert.Equal(ParameterEditorKind.Bool, keep.EditorKind);
        Assert.True(keep.BoolValue);

        // 分组标题只在每组第一项显示（基本：LeafSize/Method；高级：KeepColor）
        Assert.Equal([true, false, true], node.Parameters.Select(p => p.ShowGroupHeader));
    }

    [NativeFact(Dll)]
    public void ProjectFile_RoundTripsNativeParameters()
    {
        var editor = new NodeEditorViewModel();
        var node = editor.AddOperator(Voxel, new Point(10, 20));
        Param(node, "LeafSize").Text = "2.5";
        Param(node, "Method").SelectedOption = "First";
        Param(node, "KeepColor").BoolValue = false;

        var project = editor.ToProjectFile("native-roundtrip");

        var dto = Assert.Single(project.Graph.Nodes);
        Assert.Equal(VoxelTypeId, dto.TypeId);
        Assert.Equal("2.5", dto.Parameters["LeafSize"]);
        Assert.Equal("First", dto.Parameters["Method"]);
        Assert.Equal("False", dto.Parameters["KeepColor"]);
        Assert.Equal(3, dto.Parameters.Count);

        var reloaded = new NodeEditorViewModel();
        var warnings = new List<string>();
        reloaded.LoadProjectFile(project, warnings.Add);

        Assert.Empty(warnings);
        AssertSameParameters(node, Assert.Single(reloaded.Nodes));
    }

    [NativeFact(Dll)]
    public void ProjectSerializer_FileRoundTrip_RestoresNativeParameters()
    {
        var editor = new NodeEditorViewModel();
        var node = editor.AddOperator(Voxel, new Point());
        Param(node, "LeafSize").Text = "7";
        Param(node, "Method").SelectedOption = "First";

        var path = Path.Combine(Path.GetTempPath(), $"native-roundtrip-{Guid.NewGuid():N}{ProjectSerializer.Extension}");
        try
        {
            ProjectSerializer.Save(editor.ToProjectFile("native-file"), path);
            Assert.Contains(VoxelTypeId, File.ReadAllText(path));

            var reloaded = new NodeEditorViewModel();
            var warnings = new List<string>();
            reloaded.LoadProjectFile(ProjectSerializer.Load(path), warnings.Add);

            Assert.Empty(warnings);
            var copy = Assert.Single(reloaded.Nodes);
            Assert.Equal(VoxelTypeId, copy.Model.TypeId);
            AssertSameParameters(node, copy);
            Assert.Equal("7", ((INodeParameterSource)copy.Model.Instance!).GetValue("LeafSize"));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [NativeFact(Dll)]
    public void OutOfRangeValue_LogsExactWarning_AndKeepsValue()
    {
        var editor = new NodeEditorViewModel();
        var logs = new List<(string Level, string Message)>();
        editor.AttachParameterLog((level, message) => logs.Add((level, message)));
        var leaf = Param(editor.AddOperator(Voxel, new Point()), "LeafSize");

        leaf.Text = "0";

        Assert.Equal("5", leaf.Text);
        var (level, message) = Assert.Single(logs);
        Assert.Equal("warning", level);
        Assert.Equal("参数「VoxelDownsample.LeafSize」输入值「0」无法设置为 Double，已保留原值：超出范围 [0.001, 10000]", message);
    }

    private static void AssertSameParameters(NodeViewModel expected, NodeViewModel actual) =>
        Assert.Equal(
            expected.Parameters.Select(p => (p.Name, p.SerializedValue)),
            actual.Parameters.Select(p => (p.Name, p.SerializedValue)));
}
