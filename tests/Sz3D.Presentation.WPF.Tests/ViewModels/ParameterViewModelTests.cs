using System.Windows;
using Sz3D.Core.Infrastructure;
using Sz3D.Core.Infrastructure.Contracts;
using Sz3D.Presentation.WPF.Services;
using Sz3D.Presentation.WPF.Tests.Fakes;
using Sz3D.Presentation.WPF.ViewModels;

namespace Sz3D.Presentation.WPF.Tests.ViewModels;

/// <summary><see cref="ParameterViewModel"/>：编辑器映射、标签/提示、写入校验与日志、滑条量化、浏览命令。</summary>
public sealed class ParameterViewModelTests
{
    private readonly List<(string Level, string Message)> _logs = [];

    private ParameterViewModel Create(FakeParameterSource source, IFileDialogService? dialogs = null) =>
        new(source, source.Descriptors[0], (l, m) => _logs.Add((l, m)), dialogs);

    private static ParameterDescriptor D(
        ParameterKind kind, string? def = null, double? min = null, double? max = null, double? step = null,
        string? unit = null, IReadOnlyList<string>? options = null, string? description = null,
        string valueTypeName = "Double", string name = "P") =>
        new(name, name, kind, valueTypeName, def, min, max, step, unit, options, description);

    private static List<string> TrackChanges(ParameterViewModel vm)
    {
        var changed = new List<string>();
        vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName!);
        return changed;
    }

    [Theory]
    [InlineData(ParameterKind.Bool, null, null, ParameterEditorKind.Bool)]
    [InlineData(ParameterKind.Enum, null, null, ParameterEditorKind.Enum)]
    [InlineData(ParameterKind.FilePath, null, null, ParameterEditorKind.FilePath)]
    [InlineData(ParameterKind.String, null, null, ParameterEditorKind.Text)]
    [InlineData(ParameterKind.Int, null, null, ParameterEditorKind.Text)]
    [InlineData(ParameterKind.Int, 0.0, null, ParameterEditorKind.Text)]
    [InlineData(ParameterKind.Double, null, 1.0, ParameterEditorKind.Text)]
    [InlineData(ParameterKind.Int, 0.0, 10.0, ParameterEditorKind.NumericRange)]
    [InlineData(ParameterKind.Double, 0.0, 10.0, ParameterEditorKind.NumericRange)]
    public void EditorKind_FollowsDescriptor(ParameterKind kind, double? min, double? max, ParameterEditorKind expected)
    {
        var vm = Create(new FakeParameterSource("Owner", D(kind, min: min, max: max)));

        Assert.Equal(expected, vm.EditorKind);
        Assert.Equal(kind == ParameterKind.Bool, vm.IsBool);
    }

    [Fact]
    public void Label_AppendsUnit_WhenPresent()
    {
        var withUnit = Create(new FakeParameterSource("O",
            new ParameterDescriptor("LeafSize", "体素尺寸", ParameterKind.Double, "Double", "1", Unit: "mm")));
        var withoutUnit = Create(new FakeParameterSource("O", D(ParameterKind.Double)));

        Assert.Equal("体素尺寸 (mm)", withUnit.Label);
        Assert.Equal("体素尺寸", withUnit.DisplayName);
        Assert.Equal("P", withoutUnit.Label);
    }

    [Fact]
    public void ToolTip_IsNull_WhenNoDescriptionOrRange()
    {
        Assert.Null(Create(new FakeParameterSource("O", D(ParameterKind.Double))).ToolTip);
    }

    [Fact]
    public void ToolTip_ContainsDescriptionRangeAndStep_InvariantFormat()
    {
        var vm = Create(new FakeParameterSource("O",
            D(ParameterKind.Double, min: 0.001, max: 10000, step: 0.5, description: "叶子尺寸")));

        Assert.NotNull(vm.ToolTip);
        Assert.Contains("叶子尺寸", vm.ToolTip);
        Assert.Contains("范围 [0.001, 10000]，步长 0.5", vm.ToolTip);
    }

    [Fact]
    public void Text_InvalidValue_LogsVerbatimWarning_AndKeepsValue()
    {
        var source = new FakeParameterSource("GaussianBlurNode", D(ParameterKind.Int, "5", valueTypeName: "Int32", name: "KernelSize"));
        var vm = Create(source);

        vm.Text = "abc";

        Assert.Equal("5", vm.Text);
        var log = Assert.Single(_logs);
        Assert.Equal("warning", log.Level);
        Assert.Equal("参数「GaussianBlurNode.KernelSize」输入值「abc」无法设置为 Int32，已保留原值：不是有效的整数", log.Message);
    }

    [Fact]
    public void Text_Null_LogsOneWarning_AndKeepsValue()
    {
        var source = new FakeParameterSource("O", D(ParameterKind.String, "abc"));
        var vm = Create(source);

        vm.Text = null!;

        Assert.Equal("abc", vm.Text);
        var log = Assert.Single(_logs);
        Assert.Contains("值不能为空", log.Message);
    }

    [Fact]
    public void SerializedValue_RoundTripsThroughSource()
    {
        var source = new FakeParameterSource("O", D(ParameterKind.Double, "1"));
        var vm = Create(source);

        vm.SerializedValue = "2.5";

        Assert.Equal("2.5", vm.SerializedValue);
        Assert.Equal("2.5", vm.Text);
        Assert.Empty(_logs);
    }

    [Fact]
    public void BoolValue_NonBoolParameter_ReadsFalse_AndIgnoresWrites()
    {
        var source = new FakeParameterSource("O", D(ParameterKind.String, "True"));
        var vm = Create(source);

        Assert.False(vm.BoolValue);
        vm.BoolValue = true;

        Assert.Equal(0, source.SetValueCalls);
        Assert.Equal("True", vm.Text);
    }

    [Fact]
    public void BoolValue_BoolParameter_WritesTrueFalse()
    {
        var source = new FakeParameterSource("O", D(ParameterKind.Bool, "False"));
        var vm = Create(source);

        vm.BoolValue = true;
        Assert.Equal("True", vm.SerializedValue);
        Assert.True(vm.BoolValue);

        vm.BoolValue = false;
        Assert.Equal("False", vm.SerializedValue);
    }

    [Fact]
    public void SelectedOption_MatchesCaseInsensitively_AndWritesOption()
    {
        var source = new FakeParameterSource("O", D(ParameterKind.Enum, "centroid", options: ["Centroid", "First"]));
        var vm = Create(source);

        Assert.Equal("Centroid", vm.SelectedOption);
        vm.SelectedOption = "First";

        Assert.Equal("First", vm.SerializedValue);
        Assert.Equal(["Centroid", "First"], vm.Options);
    }

    [Fact]
    public void SelectedOption_NoMatch_IsNull()
    {
        var vm = Create(new FakeParameterSource("O", D(ParameterKind.Enum, "Other", options: ["A", "B"])));

        Assert.Null(vm.SelectedOption);
    }

    [Fact]
    public void SelectedOption_Null_IsIgnoredSilently()
    {
        var source = new FakeParameterSource("O", D(ParameterKind.Enum, "A", options: ["A", "B"]));
        var vm = Create(source);

        vm.SelectedOption = null;

        Assert.Equal(0, source.SetValueCalls);
        Assert.Empty(_logs);
        Assert.Equal("A", vm.SerializedValue);
    }

    [Theory]
    [InlineData("1", 5.001, 0.0, 10.0, 0.5, "5")]
    [InlineData("0", 0.30000000000000004, 0.0, 1.0, 0.1, "0.3")]
    [InlineData("5000", 0.2, 0.001, 10000.0, 0.5, "0.001")]
    [InlineData("1", 20.0, 0.0, 10.0, 0.5, "10")]
    public void NumericValue_QuantizesThenClamps(string initial, double input, double min, double max, double step, string expected)
    {
        var source = new FakeParameterSource("O", D(ParameterKind.Double, initial, min, max, step));
        var vm = Create(source);

        vm.NumericValue = input;

        Assert.Equal(expected, vm.SerializedValue);
        Assert.Empty(_logs);
    }

    [Fact]
    public void NumericValue_EqualToCurrent_DoesNotWrite_ButRaisesPropertyChanged()
    {
        var source = new FakeParameterSource("O", D(ParameterKind.Double, "5", 0, 10, 0.5));
        var vm = Create(source);
        var changed = TrackChanges(vm);

        vm.NumericValue = 5.1;   // 量化后仍为 5

        Assert.Equal(0, source.SetValueCalls);
        Assert.Empty(_logs);
        Assert.Contains(nameof(ParameterViewModel.NumericValue), changed);
    }

    [Fact]
    public void NumericValue_NonFinite_IsIgnored()
    {
        var source = new FakeParameterSource("O", D(ParameterKind.Double, "5", 0, 10));
        var vm = Create(source);

        vm.NumericValue = double.NaN;
        vm.NumericValue = double.PositiveInfinity;

        Assert.Equal(0, source.SetValueCalls);
    }

    [Theory]
    [InlineData(2.5, "3")]
    [InlineData(2.4, "2")]
    [InlineData(-0.5, "0")]
    public void NumericValue_IntParameter_RoundsAwayFromZero(double input, string expected)
    {
        var source = new FakeParameterSource("O", D(ParameterKind.Int, "7", 0, 100, valueTypeName: "Int"));
        var vm = Create(source);

        vm.NumericValue = input;

        Assert.Equal(expected, vm.SerializedValue);
    }

    [Fact]
    public void NumericValue_Get_ParsesCurrent_OrFallsBackToMinimum()
    {
        var source = new FakeParameterSource("O", D(ParameterKind.Double, "2.5", 1, 10));
        var vm = Create(source);
        Assert.Equal(2.5, vm.NumericValue);

        source.Seed("P", "not-a-number");
        Assert.Equal(1, vm.NumericValue);
    }

    [Fact]
    public void BrowseCommand_WritesSelectedPath()
    {
        var source = new FakeParameterSource("O",
            new ParameterDescriptor("Path", "文件", ParameterKind.FilePath, "FilePath", "old.xyz", FileFilter: "XYZ (*.xyz)|*.xyz"));
        var dialogs = new FakeFileDialogService { OpenFileResult = @"C:\data\new.xyz" };
        var vm = Create(source, dialogs);

        Assert.True(vm.BrowseCommand.CanExecute(null));
        vm.BrowseCommand.Execute(null);

        Assert.Equal(@"C:\data\new.xyz", vm.Text);
        var call = Assert.Single(dialogs.OpenFileCalls);
        Assert.Equal(("文件", "XYZ (*.xyz)|*.xyz", "old.xyz"), call);
    }

    [Fact]
    public void BrowseCommand_Cancel_KeepsValue_AndUsesDefaultFilter()
    {
        var source = new FakeParameterSource("O", D(ParameterKind.FilePath, "old.xyz"));
        var dialogs = new FakeFileDialogService { OpenFileResult = null };
        var vm = Create(source, dialogs);

        vm.BrowseCommand.Execute(null);

        Assert.Equal("old.xyz", vm.Text);
        Assert.Equal(0, source.SetValueCalls);
        Assert.Equal("所有文件 (*.*)|*.*", Assert.Single(dialogs.OpenFileCalls).Filter);
    }

    [Fact]
    public void BrowseCommand_CannotExecute_WithoutDialogs()
    {
        var vm = Create(new FakeParameterSource("O", D(ParameterKind.FilePath, "")));

        Assert.False(vm.BrowseCommand.CanExecute(null));
    }

    [Fact]
    public void AllSetters_RaisePropertyChanged()
    {
        var text = Create(new FakeParameterSource("O", D(ParameterKind.Double, "1", 0, 10)));
        var textChanges = TrackChanges(text);
        text.Text = "2";
        text.SerializedValue = "3";
        text.NumericValue = 4;
        Assert.Contains(nameof(ParameterViewModel.Text), textChanges);
        Assert.Contains(nameof(ParameterViewModel.SerializedValue), textChanges);
        Assert.Contains(nameof(ParameterViewModel.NumericValue), textChanges);

        var flag = Create(new FakeParameterSource("O", D(ParameterKind.Bool, "False")));
        var flagChanges = TrackChanges(flag);
        flag.BoolValue = true;
        Assert.Contains(nameof(ParameterViewModel.BoolValue), flagChanges);

        var choice = Create(new FakeParameterSource("O", D(ParameterKind.Enum, "A", options: ["A", "B"])));
        var choiceChanges = TrackChanges(choice);
        choice.SelectedOption = "B";
        Assert.Contains(nameof(ParameterViewModel.SelectedOption), choiceChanges);

        var grouped = Create(new FakeParameterSource("O", D(ParameterKind.String, "")));
        var groupedChanges = TrackChanges(grouped);
        grouped.ShowGroupHeader = true;
        Assert.Contains(nameof(ParameterViewModel.ShowGroupHeader), groupedChanges);
    }

    [Fact]
    public void ShowGroupHeader_OnlyFirstOfEachNonEmptyGroup()
    {
        var editor = new NodeEditorViewModel();
        var node = editor.AddOperator(
            new OperatorDescriptor("test:Grouped", "Test", "Grouped", "", false, () => new GroupedNode()), new Point());

        var flags = node.Parameters.Select(p => (p.Name, p.ShowGroupHeader)).ToList();

        Assert.Equal(
            [("NoGroup", false), ("A1", true), ("A2", false), ("Empty", false), ("B1", true), ("A3", true)],
            flags);
    }

    /// <summary>测试专用节点（不加 [NodeType]，不会进入全局算子库）。</summary>
    private sealed class GroupedNode : NodeBase
    {
        [NodeParameter] public int NoGroup { get; set; }
        [NodeParameter(Group = "A")] public int A1 { get; set; }
        [NodeParameter(Group = "A")] public int A2 { get; set; }
        [NodeParameter(Group = "")] public int Empty { get; set; }
        [NodeParameter(Group = "B")] public int B1 { get; set; }
        [NodeParameter(Group = "A")] public int A3 { get; set; }

        public override IReadOnlyList<PortDescriptor> InputPorts => [];
        public override IReadOnlyList<PortDescriptor> OutputPorts => [];
        public override Task ExecuteAsync(INodeExecutionContext context, CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
