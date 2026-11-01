using Sz3D.Core.Infrastructure.Contracts;
using Sz3D.Core.Infrastructure.Models;
using Sz3D.Plugins.Native.Descriptors;
using Sz3D.Plugins.Native.Interop;
using Sz3D.Plugins.Native.Tests.Fakes;

namespace Sz3D.Plugins.Native.Tests.Descriptors;

/// <summary>描述符 JSON → 统一参数模型，以及 D10.4 的全部校验规则。</summary>
public sealed class NativeDescriptorParserTests : IDisposable
{
    private readonly FakeNativeLibrary _lib = new();
    private readonly List<string> _warnings = [];

    public void Dispose() => _lib.Dispose();

    /// <summary>D2.4 的样例描述符。</summary>
    private const string SampleJson = """
        {
          "abiVersion": 1,
          "pluginId": "sz3d.native.algorithms",
          "pluginName": "Sz3D C++ 示例算子库",
          "version": "1.0.0",
          "operators": [{
            "typeName": "VoxelDownsample",
            "displayName": "体素降采样 (C++)",
            "category": "C++ 算子",
            "description": "按立方体体素合并点云，降低点数",
            "version": "1.0.0",
            "inputs":  [{ "name": "PointCloud", "type": "PointCloud", "optional": false }],
            "outputs": [{ "name": "PointCloud", "type": "PointCloud" }],
            "parameters": [
              { "name": "LeafSize", "displayName": "体素尺寸", "kind": "double", "default": "5",
                "min": 0.001, "max": 10000, "step": 0.5, "unit": "mm", "group": "基本",
                "description": "体素立方体边长" },
              { "name": "Method", "displayName": "方法", "kind": "enum", "default": "Centroid",
                "options": ["Centroid", "First"], "group": "基本", "description": "体素内代表点的取法" },
              { "name": "KeepColor", "displayName": "保留颜色", "kind": "bool", "default": "True", "group": "高级" }
            ]
          }]
        }
        """;

    private Core.Infrastructure.Common.Result<NativePluginDescription> Parse(string json) =>
        NativeDescriptorParser.Parse(json, _lib, _warnings.Add);

    private static string Plugin(params string[] operators) =>
        $$"""{ "abiVersion": 1, "pluginId": "sz3d.test", "operators": [{{string.Join(",", operators)}}] }""";

    private static string Op(string body) => $$"""{ "typeName": "T", {{body}} }""";

    private static string Param(string body) => Op($$"""
        "parameters": [{ "name": "P", {{body}} }]
        """);

    private ParameterDescriptor SingleParam(string body)
    {
        var parsed = Parse(Plugin(Param(body)));
        Assert.True(parsed.IsSuccess, parsed.Error);
        Assert.Empty(_warnings);
        return Assert.Single(Assert.Single(parsed.Value!.Operators).Parameters);
    }

    // ── 正常解析 ────────────────────────────────────────────

    [Fact]
    public void Sample_MapsToUnifiedParameterModel()
    {
        var parsed = Parse(SampleJson);

        Assert.True(parsed.IsSuccess, parsed.Error);
        Assert.Empty(_warnings);
        var plugin = parsed.Value!;
        Assert.Equal("sz3d.native.algorithms", plugin.PluginId);
        Assert.Equal("Sz3D C++ 示例算子库", plugin.PluginName);
        Assert.Equal("1.0.0", plugin.Version);

        var op = Assert.Single(plugin.Operators);
        Assert.Same(_lib, op.Library);
        Assert.Equal("sz3d.native.algorithms:VoxelDownsample", op.TypeId);
        Assert.Equal("体素降采样 (C++)", op.DisplayName);
        Assert.Equal("C++ 算子", op.Category);
        Assert.Equal("按立方体体素合并点云，降低点数", op.Description);
        var input = Assert.Single(op.Inputs);
        Assert.Equal(new NativePort("PointCloud", NativeValueType.PointCloud, typeof(PointCloud), false), input);
        Assert.Equal(typeof(PointCloud), Assert.Single(op.OutputPorts).DataType);
        Assert.Equal(PortDirection.Input, Assert.Single(op.InputPorts).Direction);

        Assert.Equal(new[] { "LeafSize", "Method", "KeepColor" }, op.Parameters.Select(p => p.Name));
        var leaf = op.Parameters[0];
        Assert.Equal(ParameterKind.Double, leaf.Kind);
        Assert.Equal("体素尺寸", leaf.DisplayName);
        Assert.Equal("Double", leaf.ValueTypeName);
        Assert.Equal("5", leaf.DefaultValue);
        Assert.Equal(0.001, leaf.Minimum);
        Assert.Equal(10000, leaf.Maximum);
        Assert.Equal(0.5, leaf.Step);
        Assert.Equal("mm", leaf.Unit);
        Assert.Equal("基本", leaf.Group);
        Assert.Equal("体素立方体边长", leaf.Description);
        Assert.Null(leaf.Options);
        Assert.Null(leaf.FileFilter);

        var method = op.Parameters[1];
        Assert.Equal(ParameterKind.Enum, method.Kind);
        Assert.Equal("Enum", method.ValueTypeName);
        Assert.Equal(new[] { "Centroid", "First" }, method.Options);
        Assert.Equal("Centroid", method.DefaultValue);
        Assert.Null(method.Minimum);

        var keep = op.Parameters[2];
        Assert.Equal(ParameterKind.Bool, keep.Kind);
        Assert.Equal("Bool", keep.ValueTypeName);
        Assert.Equal("True", keep.DefaultValue);
        Assert.Equal("高级", keep.Group);
        Assert.Null(keep.Unit);
    }

    [Fact]
    public void FilePath_KeepsFileFilter()
    {
        var p = SingleParam("""
            "kind": "filePath", "displayName": "文件", "fileFilter": "XYZ 点云 (*.xyz)|*.xyz|所有文件 (*.*)|*.*"
            """);
        Assert.Equal(ParameterKind.FilePath, p.Kind);
        Assert.Equal("FilePath", p.ValueTypeName);
        Assert.Equal("XYZ 点云 (*.xyz)|*.xyz|所有文件 (*.*)|*.*", p.FileFilter);
        Assert.Equal("", p.DefaultValue);
    }

    [Theory]
    [InlineData("int", "Int")]
    [InlineData("double", "Double")]
    [InlineData("bool", "Bool")]
    [InlineData("string", "String")]
    [InlineData("filePath", "FilePath")]
    public void ValueTypeName_FollowsKind(string kind, string expected) =>
        Assert.Equal(expected, SingleParam($"\"kind\": \"{kind}\"").ValueTypeName);

    [Theory]
    [InlineData("PointCloud", typeof(PointCloud))]
    [InlineData("Image", typeof(byte[]))]
    [InlineData("Double", typeof(double))]
    [InlineData("Int", typeof(int))]
    [InlineData("Bool", typeof(bool))]
    [InlineData("String", typeof(string))]
    public void PortTypes_MapToClrTypes(string type, Type clr)
    {
        var parsed = Parse(Plugin(Op($$"""
            "inputs": [{ "name": "In", "type": "{{type}}", "optional": true }],
            "outputs": [{ "name": "Out", "type": "{{type}}", "optional": true }]
            """)));
        var op = Assert.Single(parsed.Value!.Operators);
        Assert.Equal(clr, op.Inputs[0].ClrType);
        Assert.True(op.Inputs[0].Optional);
        Assert.Equal(clr, op.Outputs[0].ClrType);
        Assert.False(op.Outputs[0].Optional);   // optional 只对输入有效
    }

    [Fact]
    public void OptionalFields_FallBackToDefaults()
    {
        var parsed = Parse("""{ "abiVersion": 1, "pluginId": "sz3d.x", "operators": [{ "typeName": "T" }] }""");
        var plugin = parsed.Value!;
        Assert.Equal("sz3d.x", plugin.PluginName);
        Assert.Equal("1.0.0", plugin.Version);
        var op = Assert.Single(plugin.Operators);
        Assert.Equal("T", op.DisplayName);
        Assert.Equal("C++ 算子", op.Category);
        Assert.Equal("", op.Description);
        Assert.Equal("1.0.0", op.Version);
        Assert.Empty(op.Inputs);
        Assert.Empty(op.Outputs);
        Assert.Empty(op.Parameters);
    }

    [Fact]
    public void ParameterDisplayName_DefaultsToName() =>
        Assert.Equal("P", SingleParam("\"kind\": \"string\"").DisplayName);

    [Fact]
    public void UnknownFields_AreIgnored()
    {
        var parsed = Parse("""
            { "abiVersion": 1, "pluginId": "sz3d.x", "future": { "a": [1, 2] },
              "operators": [{ "typeName": "T", "visibleWhen": "x > 1",
                "parameters": [{ "name": "P", "kind": "int", "default": "2", "precision": 3 }] }] }
            """);
        Assert.True(parsed.IsSuccess, parsed.Error);
        Assert.Empty(_warnings);
        Assert.Equal("2", Assert.Single(Assert.Single(parsed.Value!.Operators).Parameters).DefaultValue);
    }

    // ── 默认值推导与规范化 ──────────────────────────────────

    [Theory]
    [InlineData("\"kind\": \"int\", \"min\": 3, \"max\": 9", "3")]
    [InlineData("\"kind\": \"int\"", "0")]
    [InlineData("\"kind\": \"int\", \"max\": -5", "-5")]
    [InlineData("\"kind\": \"double\", \"min\": 0.25", "0.25")]
    [InlineData("\"kind\": \"double\", \"max\": -1.5", "-1.5")]
    [InlineData("\"kind\": \"bool\"", "False")]
    [InlineData("\"kind\": \"enum\", \"options\": [\"B\", \"A\"]", "B")]
    [InlineData("\"kind\": \"string\"", "")]
    [InlineData("\"kind\": \"filePath\"", "")]
    public void MissingDefault_IsDerived(string body, string expected) =>
        Assert.Equal(expected, SingleParam(body).DefaultValue);

    [Theory]
    [InlineData("\"kind\": \"double\", \"default\": \"5.0\"", "5")]
    [InlineData("\"kind\": \"double\", \"default\": \"1e3\"", "1000")]
    [InlineData("\"kind\": \"int\", \"default\": \" +7 \"", "7")]
    [InlineData("\"kind\": \"bool\", \"default\": \"true\"", "True")]
    [InlineData("\"kind\": \"bool\", \"default\": \"0\"", "False")]
    [InlineData("\"kind\": \"enum\", \"default\": \"centroid\", \"options\": [\"Centroid\", \"First\"]", "Centroid")]
    public void GivenDefault_IsNormalized(string body, string expected) =>
        Assert.Equal(expected, SingleParam(body).DefaultValue);

    [Fact]
    public void RangeIsDroppedForNonNumericKinds()
    {
        var p = SingleParam("\"kind\": \"string\", \"min\": 1, \"max\": 2, \"step\": 1, \"options\": [\"a\"], \"fileFilter\": \"a|b\"");
        Assert.Null(p.Minimum);
        Assert.Null(p.Maximum);
        Assert.Null(p.Step);
        Assert.Null(p.Options);
        Assert.Null(p.FileFilter);
    }

    // ── 插件级错误 ──────────────────────────────────────────

    [Theory]
    [InlineData("not json", "JSON 无效")]
    [InlineData("null", "根对象为空")]
    [InlineData("[]", "JSON 无效")]
    [InlineData("""{ "pluginId": "sz3d.x", "operators": [{ "typeName": "T" }] }""", "缺少 abiVersion")]
    [InlineData("""{ "abiVersion": 2, "pluginId": "sz3d.x", "operators": [{ "typeName": "T" }] }""", "abiVersion 必须为 1")]
    [InlineData("""{ "abiVersion": "1", "pluginId": "sz3d.x", "operators": [{ "typeName": "T" }] }""", "$.abiVersion")]
    [InlineData("""{ "abiVersion": 1, "operators": [{ "typeName": "T" }] }""", "缺少 pluginId")]
    [InlineData("""{ "abiVersion": 1, "pluginId": "Sz3D.X", "operators": [{ "typeName": "T" }] }""", "pluginId「Sz3D.X」不合法")]
    [InlineData("""{ "abiVersion": 1, "pluginId": "sz3d..x", "operators": [{ "typeName": "T" }] }""", "不合法")]
    [InlineData("""{ "abiVersion": 1, "pluginId": "sz3d.x" }""", "缺少 operators")]
    [InlineData("""{ "abiVersion": 1, "pluginId": "sz3d.x", "operators": [] }""", "operators 元素个数必须在 1–1024 之间")]
    [InlineData("""{ "abiVersion": 1, "pluginId": "sz3d.x", "operators": {} }""", "$.operators")]
    public void PluginLevelErrors_Fail(string json, string expected)
    {
        var parsed = Parse(json);
        Assert.False(parsed.IsSuccess);
        Assert.Contains(expected, parsed.Error);
    }

    [Fact]
    public void PluginId_TooLong_Fails()
    {
        var id = new string('a', 129);
        var parsed = Parse($$"""{ "abiVersion": 1, "pluginId": "{{id}}", "operators": [{ "typeName": "T" }] }""");
        Assert.False(parsed.IsSuccess);
        Assert.Contains("不合法", parsed.Error);
    }

    [Fact]
    public void TooManyOperators_Fails()
    {
        var ops = Enumerable.Range(0, 1025).Select(i => $$"""{ "typeName": "T{{i}}" }""").ToArray();
        var parsed = Parse(Plugin(ops));
        Assert.False(parsed.IsSuccess);
        Assert.Contains("实际为 1025", parsed.Error);
    }

    [Fact]
    public void ExcessiveNesting_Fails()
    {
        var deep = string.Concat(Enumerable.Repeat("""{ "a": """, 20)) + "1" + new string('}', 20);
        var parsed = Parse($$"""{ "abiVersion": 1, "pluginId": "sz3d.x", "extra": {{deep}}, "operators": [{ "typeName": "T" }] }""");
        Assert.False(parsed.IsSuccess);
        Assert.Contains("JSON 无效", parsed.Error);
    }

    // ── 算子级错误：只跳过该算子 ────────────────────────────

    public static TheoryData<string, string> OperatorLevelErrors() => new()
    {
        { """{ "displayName": "无类型名" }""", "缺少 typeName" },
        { """{ "typeName": "1abc" }""", "typeName「1abc」不合法" },
        { """{ "typeName": "T", "inputs": [{ "name": "a-b", "type": "Int" }] }""", "输入端口名「a-b」不合法" },
        { """{ "typeName": "T", "inputs": [{ "name": "A", "type": "Int" }, { "name": "A", "type": "Int" }] }""", "输入端口名「A」重复" },
        { """{ "typeName": "T", "outputs": [{ "name": "A", "type": "Pose" }] }""", "输出端口 'A' 的类型「Pose」未知" },
        { """{ "typeName": "T", "outputs": [{ "name": "A" }] }""", "类型「」未知" },
        { """{ "typeName": "T", "outputs": [null] }""", "输出端口[0] 为空" },
        { """{ "typeName": "T", "inputs": "abc" }""", "字段类型错误" },
        { "42", "算子必须是 JSON 对象" },
        { """{ "typeName": "T", "parameters": [{ "name": "", "kind": "int" }] }""", "参数名「」不合法" },
        { """{ "typeName": "T", "parameters": [{ "name": "P", "kind": "int" }, { "name": "P", "kind": "int" }] }""", "参数名「P」重复" },
        { """{ "typeName": "T", "parameters": [{ "name": "P", "kind": "float" }] }""", "参数 P 的 kind「float」未知" },
        { """{ "typeName": "T", "parameters": [{ "name": "P", "kind": "int", "default": "abc" }] }""", "参数 P 的默认值「abc」无效：不是有效的整数" },
        { """{ "typeName": "T", "parameters": [{ "name": "P", "kind": "int", "default": "11", "min": 0, "max": 10 }] }""", "超出范围 [0, 10]" },
        { """{ "typeName": "T", "parameters": [{ "name": "P", "kind": "double", "min": 2, "max": 1 }] }""", "min 不能大于 max" },
        { """{ "typeName": "T", "parameters": [{ "name": "P", "kind": "double", "step": 0 }] }""", "step 必须大于 0" },
        { """{ "typeName": "T", "parameters": [{ "name": "P", "kind": "double", "step": -1 }] }""", "step 必须大于 0" },
        { """{ "typeName": "T", "parameters": [{ "name": "P", "kind": "int", "min": 0.5 }] }""", "int64 范围内的整数" },
        { """{ "typeName": "T", "parameters": [{ "name": "P", "kind": "int", "max": 1e19 }] }""", "int64 范围内的整数" },
        { """{ "typeName": "T", "parameters": [{ "name": "P", "kind": "enum" }] }""", "options 必须有 1–256 项" },
        { """{ "typeName": "T", "parameters": [{ "name": "P", "kind": "enum", "options": [] }] }""", "options 必须有 1–256 项" },
        { """{ "typeName": "T", "parameters": [{ "name": "P", "kind": "enum", "options": ["A", ""] }] }""", "选项必须非空" },
        { """{ "typeName": "T", "parameters": [{ "name": "P", "kind": "enum", "options": ["A", "a"] }] }""", "选项「a」重复" },
        { """{ "typeName": "T", "parameters": [{ "name": "P", "kind": "enum", "options": ["A"], "default": "B" }] }""", "不是有效选项（可选：A）" },
        { """{ "typeName": "T", "parameters": [{ "name": "P", "kind": "filePath", "fileFilter": "a|b|c" }] }""", "fileFilter 不合法" },
        { """{ "typeName": "T", "parameters": [{ "name": "P", "kind": "string", "default": 5 }] }""", "字段类型错误" },
    };

    [Theory]
    [MemberData(nameof(OperatorLevelErrors))]
    public void OperatorLevelErrors_SkipOnlyThatOperator(string badOperator, string expected)
    {
        var parsed = Parse(Plugin("""{ "typeName": "Good" }""", badOperator));

        Assert.True(parsed.IsSuccess, parsed.Error);
        Assert.Equal("Good", Assert.Single(parsed.Value!.Operators).TypeName);
        var warning = Assert.Single(_warnings);
        Assert.StartsWith("sz3d.test:", warning);
        Assert.Contains(" 已跳过：", warning);
        Assert.Contains(expected, warning);
    }

    [Fact]
    public void BadOperatorWarning_UsesPluginIdAndTypeName()
    {
        Parse(Plugin("""{ "typeName": "Good" }""", """{ "typeName": "Bad", "outputs": [{ "name": "A", "type": "Pose" }] }"""));
        Assert.Equal("sz3d.test:Bad 已跳过：输出端口 'A' 的类型「Pose」未知", Assert.Single(_warnings));
    }

    [Fact]
    public void DuplicateTypeName_SkipsLaterOne()
    {
        var parsed = Parse(Plugin("""{ "typeName": "T", "displayName": "first" }""", """{ "typeName": "T", "displayName": "second" }"""));
        Assert.Equal("first", Assert.Single(parsed.Value!.Operators).DisplayName);
        Assert.Equal("sz3d.test:T 已跳过：typeName 在插件内重复", Assert.Single(_warnings));
    }

    [Fact]
    public void TooManyPorts_Skipped()
    {
        var ports = string.Join(",", Enumerable.Range(0, 33).Select(i => $$"""{ "name": "P{{i}}", "type": "Int" }"""));
        Parse(Plugin("""{ "typeName": "Good" }""", $$"""{ "typeName": "T", "inputs": [{{ports}}] }"""));
        Assert.Contains("输入端口超过 32 个", Assert.Single(_warnings));
    }

    [Fact]
    public void TooManyParameters_Skipped()
    {
        var ps = string.Join(",", Enumerable.Range(0, 129).Select(i => $$"""{ "name": "P{{i}}", "kind": "int" }"""));
        Parse(Plugin("""{ "typeName": "Good" }""", $$"""{ "typeName": "T", "parameters": [{{ps}}] }"""));
        Assert.Contains("参数超过 128 个", Assert.Single(_warnings));
    }

    [Fact]
    public void TooManyOrTooLongOptions_Skipped()
    {
        var many = string.Join(",", Enumerable.Range(0, 257).Select(i => $"\"O{i}\""));
        var longOption = new string('x', 65);
        Parse(Plugin(
            """{ "typeName": "Good" }""",
            $$"""{ "typeName": "A", "parameters": [{ "name": "P", "kind": "enum", "options": [{{many}}] }] }""",
            $$"""{ "typeName": "B", "parameters": [{ "name": "P", "kind": "enum", "options": ["{{longOption}}"] }] }"""));
        Assert.Equal(2, _warnings.Count);
        Assert.Contains("options 必须有 1–256 项", _warnings[0]);
        Assert.Contains("长度不超过 64", _warnings[1]);
    }

    [Fact]
    public void FileFilter_TooLong_Skipped()
    {
        var filter = new string('a', 300) + "|" + new string('b', 300);
        Parse(Plugin("""{ "typeName": "Good" }""", $$"""{ "typeName": "T", "parameters": [{ "name": "P", "kind": "filePath", "fileFilter": "{{filter}}" }] }"""));
        Assert.Contains("fileFilter 不合法", Assert.Single(_warnings));
    }

    [Fact]
    public void AllOperatorsSkipped_StillSucceedsWithEmptyList()
    {
        var parsed = Parse(Plugin("""{ "typeName": "1bad" }"""));
        Assert.True(parsed.IsSuccess);
        Assert.Empty(parsed.Value!.Operators);
        Assert.Single(_warnings);
    }
}
