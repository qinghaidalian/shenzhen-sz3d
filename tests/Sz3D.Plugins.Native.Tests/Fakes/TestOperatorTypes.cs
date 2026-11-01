using Sz3D.Plugins.Native.Descriptors;

namespace Sz3D.Plugins.Native.Tests.Fakes;

/// <summary>经真实解析器构造测试用 <see cref="NativeOperatorType"/>。</summary>
internal static class TestOperatorTypes
{
    /// <summary>
    /// 输入 PointCloud（必需）、Text（可选 String）；输出 PointCloud、Count(Int)；
    /// 参数 A(int 1 [0,10])、B(double 0.5)、C(enum X/Y，默认 X)。
    /// </summary>
    public const string Basic = """
        {
          "typeName": "Basic",
          "inputs":  [{ "name": "PointCloud", "type": "PointCloud" }, { "name": "Text", "type": "String", "optional": true }],
          "outputs": [{ "name": "PointCloud", "type": "PointCloud" }, { "name": "Count", "type": "Int" }],
          "parameters": [
            { "name": "A", "kind": "int", "default": "1", "min": 0, "max": 10 },
            { "name": "B", "kind": "double", "default": "0.5" },
            { "name": "C", "kind": "enum", "default": "X", "options": ["X", "Y"] }
          ]
        }
        """;

    /// <summary>无输入；输出 Img、Cloud、Text、Flag、Num、Value 各一种类型；无参数。</summary>
    public const string AllOutputs = """
        {
          "typeName": "AllOutputs",
          "outputs": [
            { "name": "Img", "type": "Image" }, { "name": "Cloud", "type": "PointCloud" },
            { "name": "Text", "type": "String" }, { "name": "Flag", "type": "Bool" },
            { "name": "Num", "type": "Int" }, { "name": "Value", "type": "Double" }
          ]
        }
        """;

    /// <summary>解析单个算子 JSON（包进插件 sz3d.test）。</summary>
    public static NativeOperatorType Create(FakeNativeLibrary library, string operatorJson)
    {
        var json = $$"""{ "abiVersion": 1, "pluginId": "sz3d.test", "operators": [{{operatorJson}}] }""";
        var warnings = new List<string>();
        var parsed = NativeDescriptorParser.Parse(json, library, warnings.Add);
        Assert.True(parsed.IsSuccess, parsed.Error);
        Assert.Empty(warnings);
        return Assert.Single(parsed.Value!.Operators);
    }
}
