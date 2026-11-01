using System.Reflection;
using System.Windows;
using Sz3D.Core.Infrastructure;
using Sz3D.Core.Infrastructure.Contracts;
using Sz3D.Plugins.Algorithms.Image2D;
using Sz3D.Plugins.Algorithms.IO;
using Sz3D.Plugins.Cameras.Local2D;
using Sz3D.Plugins.Cameras.TcpCamera;
using Sz3D.Presentation.WPF.Services;
using Sz3D.Presentation.WPF.ViewModels;

namespace Sz3D.Presentation.WPF.Tests.ViewModels;

/// <summary>C# [NodeParameter] 参数经统一参数源后不回归：名称、顺序、编辑器、取值与工程往返。</summary>
public sealed class NodeEditorParameterRegressionTests
{
    public static TheoryData<Type> CSharpNodes => [typeof(GaussianBlurNode), typeof(LoadImageNode), typeof(TcpCameraNode)];

    private static NodeViewModel Add(NodeEditorViewModel editor, Type type) =>
        editor.AddOperator(
            NodeLibrary.Operators.Single(o => o.TypeId == $"{type.Assembly.GetName().Name}:{type.Name}"),
            new Point());

    [Theory]
    [MemberData(nameof(CSharpNodes))]
    public void Parameters_MatchLegacyReflection(Type type)
    {
        var editor = new NodeEditorViewModel();
        var vm = Add(editor, type);
        var instance = vm.Model.Instance!;
        var legacy = type.GetProperties()
            .Where(p => p.GetCustomAttribute<NodeParameterAttribute>() is not null)
            .ToList();

        Assert.Equal(legacy.Select(p => p.Name), vm.Parameters.Select(p => p.Name));
        foreach (var (prop, pvm) in legacy.Zip(vm.Parameters))
        {
            Assert.Equal(prop.Name, pvm.Label);
            Assert.Null(pvm.ToolTip);
            Assert.False(pvm.ShowGroupHeader);
            Assert.Equal(prop.PropertyType == typeof(bool) ? ParameterEditorKind.Bool : ParameterEditorKind.Text, pvm.EditorKind);
            Assert.Equal(prop.GetValue(instance)?.ToString() ?? "", pvm.SerializedValue);
        }
    }

    [Fact]
    public void KnownParameters_ArePresent()
    {
        var editor = new NodeEditorViewModel();

        Assert.Contains(Add(editor, typeof(GaussianBlurNode)).Parameters, p => p.Name == "KernelSize" && p.Text == "5");
        Assert.Contains(Add(editor, typeof(LoadImageNode)).Parameters, p => p.Name == "FilePath" && p.Text == "");
        var sim = Assert.Single(Add(editor, typeof(TcpCameraNode)).Parameters, p => p.Name == "SimMode");
        Assert.Equal(ParameterEditorKind.Bool, sim.EditorKind);
        Assert.True(sim.BoolValue);
    }

    [Fact]
    public void Camera2DPattern_UsesEnumEditor_WithFourOptions()
    {
        var editor = new NodeEditorViewModel();
        var pattern = Assert.Single(Add(editor, typeof(Camera2DConnectNode)).Parameters, p => p.Name == "Pattern");

        Assert.Equal(ParameterEditorKind.Enum, pattern.EditorKind);
        Assert.Equal(["Gradient", "Checkerboard", "Circles", "Solid"], pattern.Options);
        Assert.Equal("Gradient", pattern.SelectedOption);

        pattern.SelectedOption = "Circles";
        Assert.Equal("Circles", pattern.SerializedValue);
    }

    [Fact]
    public void ProjectFile_RoundTripsCSharpParameters()
    {
        var editor = new NodeEditorViewModel();
        var blur = Add(editor, typeof(GaussianBlurNode));
        var tcp = Add(editor, typeof(TcpCameraNode));
        var cam = Add(editor, typeof(Camera2DConnectNode));
        blur.Parameters.Single(p => p.Name == "KernelSize").Text = "9";
        tcp.Parameters.Single(p => p.Name == "SimMode").BoolValue = false;
        tcp.Parameters.Single(p => p.Name == "Host").Text = "10.0.0.2";
        cam.Parameters.Single(p => p.Name == "Pattern").SelectedOption = "Solid";
        cam.Parameters.Single(p => p.Name == "NoiseAmplitude").Text = "0.5";

        var project = editor.ToProjectFile("roundtrip");
        var reloaded = new NodeEditorViewModel();
        var warnings = new List<string>();
        reloaded.LoadProjectFile(project, warnings.Add);

        Assert.Empty(warnings);
        Assert.Equal(3, reloaded.Nodes.Count);
        foreach (var original in editor.Nodes)
        {
            var copy = reloaded.Nodes.Single(n => n.Model.Id == original.Model.Id);
            Assert.Equal(
                original.Parameters.Select(p => (p.Name, p.SerializedValue)),
                copy.Parameters.Select(p => (p.Name, p.SerializedValue)));
        }
        var reloadedCam = (Camera2DConnectNode)reloaded.Nodes.Single(n => n.Model.Instance is Camera2DConnectNode).Model.Instance!;
        Assert.Equal(Camera2DPattern.Solid, reloadedCam.Pattern);
        Assert.Equal(0.5, reloadedCam.NoiseAmplitude);
    }
}
