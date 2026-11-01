using System.Reflection;
using Sz3D.Core.Infrastructure.Contracts;
using Sz3D.Core.Infrastructure.Parameters;

namespace Sz3D.Core.Infrastructure.Tests.Parameters;

public sealed class ReflectionParameterSourceTests
{
    public enum Pattern { Chessboard, Circles }

    /// <summary>测试用节点，故意不带 [NodeType]，避免被 NodeLibrary 扫描。</summary>
    private sealed class SampleNode : NodeBase
    {
        private int _guarded;

        [NodeParameter] public bool Enabled { get; set; } = true;
        [NodeParameter] public int Count { get; set; } = 3;
        [NodeParameter] public float Scale { get; set; } = 1.5f;
        [NodeParameter(DisplayName = "阈值", Unit = "mm", Group = "G", Description = "desc")]
        public double Threshold { get; set; } = 0.25;
        [NodeParameter] public string Label { get; set; } = "hello";
        [NodeParameter] public Pattern Mode { get; set; } = Pattern.Circles;
        [NodeParameter(IsFilePath = true, FileFilter = "PLY (*.ply)|*.ply")]
        public string ModelPath { get; set; } = "";
        [NodeParameter(Minimum = 0, Maximum = 10, Step = 1)]
        public int Ranged { get; set; } = 5;

        [NodeParameter]
        public int Guarded
        {
            get => _guarded;
            set => _guarded = value >= 0 ? value : throw new ArgumentOutOfRangeException(nameof(value), "必须非负");
        }

        public int NotAParameter { get; set; }

        public override IReadOnlyList<PortDescriptor> InputPorts  => [];
        public override IReadOnlyList<PortDescriptor> OutputPorts => [];
        public override Task ExecuteAsync(INodeExecutionContext context, CancellationToken cancellationToken) =>
            Task.CompletedTask;
    }

    private static (SampleNode Node, ReflectionParameterSource Source) Make()
    {
        var node = new SampleNode();
        return (node, new ReflectionParameterSource(node));
    }

    private static ParameterDescriptor Desc(ReflectionParameterSource s, string name) =>
        s.Descriptors.Single(d => d.Name == name);

    [Fact]
    public void NullTarget_Throws() =>
        Assert.Throws<ArgumentNullException>(() => new ReflectionParameterSource(null!));

    [Fact]
    public void DescriptorOrder_MatchesGetProperties()
    {
        var expected = typeof(SampleNode).GetProperties()
            .Where(p => p.GetCustomAttribute<NodeParameterAttribute>() is not null)
            .Select(p => p.Name);
        var (_, s) = Make();
        Assert.Equal(expected, s.Descriptors.Select(d => d.Name));
        Assert.DoesNotContain(s.Descriptors, d => d.Name == nameof(SampleNode.NotAParameter));
    }

    [Fact]
    public void KindInference()
    {
        var (_, s) = Make();
        Assert.Equal(ParameterKind.Bool, Desc(s, "Enabled").Kind);
        Assert.Equal(ParameterKind.Int, Desc(s, "Count").Kind);
        Assert.Equal(ParameterKind.Double, Desc(s, "Scale").Kind);
        Assert.Equal(ParameterKind.Double, Desc(s, "Threshold").Kind);
        Assert.Equal(ParameterKind.String, Desc(s, "Label").Kind);
        Assert.Equal(ParameterKind.Enum, Desc(s, "Mode").Kind);
        Assert.Equal(ParameterKind.FilePath, Desc(s, "ModelPath").Kind);
        Assert.Equal(["Chessboard", "Circles"], Desc(s, "Mode").Options!);
        Assert.Null(Desc(s, "Count").Options);
    }

    [Fact]
    public void DescriptorMetadata()
    {
        var (node, s) = Make();
        Assert.Equal(nameof(SampleNode), s.OwnerName);
        Assert.Equal("Count", Desc(s, "Count").DisplayName);
        Assert.Equal("Int32", Desc(s, "Count").ValueTypeName);
        Assert.Equal("Single", Desc(s, "Scale").ValueTypeName);
        Assert.Equal("Pattern", Desc(s, "Mode").ValueTypeName);

        var t = Desc(s, "Threshold");
        Assert.Equal("阈值", t.DisplayName);
        Assert.Equal("mm", t.Unit);
        Assert.Equal("G", t.Group);
        Assert.Equal("desc", t.Description);
        Assert.Null(t.Minimum);
        Assert.Null(t.Maximum);
        Assert.Null(t.Step);
        Assert.Null(t.DefaultValue);

        var r = Desc(s, "Ranged");
        Assert.Equal(0d, r.Minimum);
        Assert.Equal(10d, r.Maximum);
        Assert.Equal(1d, r.Step);

        Assert.Equal("PLY (*.ply)|*.ply", Desc(s, "ModelPath").FileFilter);
        Assert.NotNull(node);
    }

    [Fact]
    public void GetValue_EqualsToString()
    {
        var (node, s) = Make();
        Assert.Equal(node.Enabled.ToString(), s.GetValue("Enabled"));
        Assert.Equal(node.Scale.ToString(), s.GetValue("Scale"));
        Assert.Equal(node.Threshold.ToString(), s.GetValue("Threshold"));
        Assert.Equal("Circles", s.GetValue("Mode"));
        Assert.Equal("hello", s.GetValue("Label"));
        Assert.Equal("", s.GetValue("Missing"));
    }

    [Fact]
    public void SetValue_ValidInputs()
    {
        var (node, s) = Make();
        Assert.True(s.SetValue("Count", "7").IsSuccess);
        Assert.True(s.SetValue("Threshold", "0.75").IsSuccess);
        Assert.True(s.SetValue("Enabled", "False").IsSuccess);
        Assert.True(s.SetValue("Mode", "chessboard").IsSuccess);
        Assert.Equal(7, node.Count);
        Assert.Equal(0.75, node.Threshold);
        Assert.False(node.Enabled);
        Assert.Equal(Pattern.Chessboard, node.Mode);
    }

    [Fact]
    public void SetValue_InvalidInt_FailsAndKeepsValue()
    {
        var (node, s) = Make();
        var r = s.SetValue("Count", "abc");
        Assert.False(r.IsSuccess);
        Assert.False(string.IsNullOrEmpty(r.Error));
        Assert.Equal(3, node.Count);
    }

    [Fact]
    public void SetValue_EnumAcceptsNumericString()
    {
        var (node, s) = Make();
        Assert.True(s.SetValue("Mode", "0").IsSuccess);
        Assert.Equal(Pattern.Chessboard, node.Mode);
    }

    [Fact]
    public void SetValue_ThrowingSetter_ReturnsInnerMessage()
    {
        var (node, s) = Make();
        var r = s.SetValue("Guarded", "-1");
        Assert.False(r.IsSuccess);
        Assert.StartsWith("必须非负", r.Error);
        Assert.Equal(0, node.Guarded);
    }

    [Fact]
    public void SetValue_RangedOutOfRange_Fails()
    {
        var (node, s) = Make();
        var r = s.SetValue("Ranged", "11");
        Assert.False(r.IsSuccess);
        Assert.Equal("超出范围 [0, 10]", r.Error);
        Assert.Equal(5, node.Ranged);
        Assert.True(s.SetValue("Ranged", "10").IsSuccess);
        Assert.Equal(10, node.Ranged);
    }

    [Theory]
    [InlineData("Label")]
    [InlineData("Mode")]
    public void SetValue_Null_FailsWithoutThrowing(string name)
    {
        var (node, s) = Make();
        var r = s.SetValue(name, null);
        Assert.False(r.IsSuccess);
        Assert.Equal("值不能为空", r.Error);
        Assert.Equal("hello", node.Label);
        Assert.Equal(Pattern.Circles, node.Mode);
    }

    [Fact]
    public void SetValue_UnknownName_Fails()
    {
        var (_, s) = Make();
        Assert.Equal("未知参数", s.SetValue("Missing", "1").Error);
    }
}
