using System.Globalization;
using FsCheck;
using FsCheck.Xunit;
using Sz3D.Core.Infrastructure.Contracts;
using Sz3D.Core.Infrastructure.Parameters;

namespace Sz3D.Core.Infrastructure.Tests.Parameters;

public sealed class ParameterValueCodecTests
{
    private static ParameterDescriptor D(ParameterKind kind, double? min = null, double? max = null,
                                         IReadOnlyList<string>? options = null) =>
        new("P", "P", kind, kind.ToString(), Minimum: min, Maximum: max, Options: options);

    private static string Ok(ParameterDescriptor d, string raw)
    {
        var r = ParameterValueCodec.Normalize(d, raw);
        Assert.True(r.IsSuccess, r.Error);
        return r.Value!;
    }

    private static string Err(ParameterDescriptor d, string? raw)
    {
        var r = ParameterValueCodec.Normalize(d, raw);
        Assert.False(r.IsSuccess);
        return r.Error;
    }

    [Fact]
    public void NullDescriptor_Throws() =>
        Assert.Throws<ArgumentNullException>(() => ParameterValueCodec.Normalize(null!, "1"));

    [Theory]
    [InlineData(ParameterKind.String)]
    [InlineData(ParameterKind.Int)]
    [InlineData(ParameterKind.Double)]
    [InlineData(ParameterKind.Bool)]
    [InlineData(ParameterKind.Enum)]
    [InlineData(ParameterKind.FilePath)]
    public void NullRaw_FailsForEveryKind(ParameterKind kind) =>
        Assert.Equal("值不能为空", Err(D(kind, options: ["A"]), null));

    [Theory]
    [InlineData("42", "42")]
    [InlineData(" -7 ", "-7")]
    [InlineData("+3", "3")]
    public void Int_Valid(string raw, string expected) => Assert.Equal(expected, Ok(D(ParameterKind.Int), raw));

    [Theory]
    [InlineData("abc")]
    [InlineData("1.5")]
    [InlineData("")]
    [InlineData("99999999999999999999")]
    public void Int_Invalid(string raw) => Assert.Equal("不是有效的整数", Err(D(ParameterKind.Int), raw));

    [Fact]
    public void Int_RangeBoundaries()
    {
        var d = D(ParameterKind.Int, 0, 10);
        Assert.Equal("0", Ok(d, "0"));
        Assert.Equal("10", Ok(d, "10"));
        Assert.Equal("超出范围 [0, 10]", Err(d, "-1"));
        Assert.Equal("超出范围 [0, 10]", Err(d, "11"));
    }

    [Theory]
    [InlineData("1.5", "1.5")]
    [InlineData(" 2 ", "2")]
    [InlineData("1e3", "1000")]
    [InlineData("-0.25", "-0.25")]
    public void Double_Valid(string raw, string expected) => Assert.Equal(expected, Ok(D(ParameterKind.Double), raw));

    [Theory]
    [InlineData("abc")]
    [InlineData("NaN")]
    [InlineData("Infinity")]
    [InlineData("-Infinity")]
    [InlineData("1,5")]
    [InlineData("")]
    public void Double_Invalid(string raw) => Assert.Equal("不是有效的数值", Err(D(ParameterKind.Double), raw));

    [Fact]
    public void Double_RangeBoundaries_UseRoundTripFormat()
    {
        var d = D(ParameterKind.Double, 0.001, 10000);
        Assert.Equal("0.001", Ok(d, "0.001"));
        Assert.Equal("10000", Ok(d, "10000"));
        Assert.Equal("超出范围 [0.001, 10000]", Err(d, "0.0009"));
        Assert.Equal("超出范围 [0.001, 10000]", Err(d, "10000.5"));
    }

    [Theory]
    [InlineData("true", "True")]
    [InlineData("FALSE", "False")]
    [InlineData(" True ", "True")]
    [InlineData("1", "True")]
    [InlineData("0", "False")]
    public void Bool_Valid(string raw, string expected) => Assert.Equal(expected, Ok(D(ParameterKind.Bool), raw));

    [Theory]
    [InlineData("yes")]
    [InlineData("2")]
    [InlineData("")]
    public void Bool_Invalid(string raw) => Assert.Equal("不是有效的布尔值", Err(D(ParameterKind.Bool), raw));

    [Fact]
    public void Enum_CaseInsensitive_ReturnsOptionText()
    {
        var d = D(ParameterKind.Enum, options: ["Chessboard", "Circles"]);
        Assert.Equal("Chessboard", Ok(d, "chessBOARD"));
        Assert.Equal("Circles", Ok(d, "Circles"));
        Assert.Equal("不是有效选项（可选：Chessboard/Circles）", Err(d, "Grid"));
    }

    [Theory]
    [InlineData(ParameterKind.String)]
    [InlineData(ParameterKind.FilePath)]
    public void String_Rules(ParameterKind kind)
    {
        var d = D(kind);
        Assert.Equal("", Ok(d, ""));
        Assert.Equal("  a b ", Ok(d, "  a b "));
        Assert.Equal(new string('x', 4096), Ok(d, new string('x', 4096)));
        Assert.Equal("长度超过 4096", Err(d, new string('x', 4097)));
        Assert.Equal("包含非法字符 NUL", Err(d, "a\0b"));
    }

    [Fact]
    public void CultureIndependent_UnderGerman()
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("de-DE");
            var d = D(ParameterKind.Double, 0.5, 2.5);
            Assert.Equal("1.25", Ok(d, "1.25"));
            Assert.Equal("不是有效的数值", Err(d, "1,25"));
            Assert.Equal("超出范围 [0.5, 2.5]", Err(d, "3"));
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Property(MaxTest = 200)]
    [Trait("Category", "Property")]
    public bool FiniteDoubleWithinRange_RoundTrips(NormalFloat a, NormalFloat b, NormalFloat c)
    {
        double[] s = [a.Get, b.Get, c.Get];
        Array.Sort(s);
        var r = ParameterValueCodec.Normalize(D(ParameterKind.Double, s[0], s[2]), s[1].ToString("R", CultureInfo.InvariantCulture));
        return r.IsSuccess && double.Parse(r.Value!, CultureInfo.InvariantCulture) == s[1];
    }

    [Property(MaxTest = 200)]
    [Trait("Category", "Property")]
    public bool OutOfRange_AlwaysFails(NormalFloat a, NormalFloat b, NormalFloat c)
    {
        double[] s = [a.Get, b.Get, c.Get];
        Array.Sort(s);
        if (s[2] == s[1]) return true;   // 没有严格大于上界的值，跳过
        var d = D(ParameterKind.Double, s[0], s[1]);
        var r = ParameterValueCodec.Normalize(d, s[2].ToString("R", CultureInfo.InvariantCulture));
        return !r.IsSuccess && r.Error.StartsWith("超出范围", StringComparison.Ordinal);
    }
}
