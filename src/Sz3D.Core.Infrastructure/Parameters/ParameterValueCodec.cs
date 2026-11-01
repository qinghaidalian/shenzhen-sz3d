using System.Globalization;
using Sz3D.Core.Infrastructure.Common;
using Sz3D.Core.Infrastructure.Contracts;

namespace Sz3D.Core.Infrastructure.Parameters;

/// <summary>
/// 参数值编解码：C# 侧“值是否符合描述符”这一规则的唯一实现。
/// 原生桥接的预校验与反射参数源的范围检查都使用此类。所有解析与输出均与当前区域性无关。
/// </summary>
public static class ParameterValueCodec
{
    /// <summary>字符串参数允许的最大长度。</summary>
    public const int MaxStringLength = 4096;

    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    /// <summary>按描述符校验原始字符串并返回规范化后的值。</summary>
    /// <param name="d">参数描述符，不能为 null。</param>
    /// <param name="raw">原始输入；为 null 时返回失败。</param>
    /// <returns>成功时 Value 为规范化字符串；失败时 Error 为固定文案。</returns>
    /// <exception cref="ArgumentNullException"><paramref name="d"/> 为 null。</exception>
    public static Result<string> Normalize(ParameterDescriptor d, string? raw)
    {
        ArgumentNullException.ThrowIfNull(d);
        if (raw is null) return Result<string>.Fail("值不能为空");

        return d.Kind switch
        {
            ParameterKind.Int    => NormalizeInt(d, raw),
            ParameterKind.Double => NormalizeDouble(d, raw),
            ParameterKind.Bool   => NormalizeBool(raw),
            ParameterKind.Enum   => NormalizeEnum(d, raw),
            _                    => NormalizeString(raw),
        };
    }

    /// <summary>检查数值是否在描述符的 [Minimum, Maximum] 内；未设置的一端不限制。</summary>
    /// <returns>越界时返回错误文案，否则返回 null。</returns>
    internal static string? CheckRange(ParameterDescriptor d, double value)
    {
        if ((d.Minimum is { } min && value < min) || (d.Maximum is { } max && value > max))
            return $"超出范围 [{Format(d.Minimum ?? double.NegativeInfinity)}, {Format(d.Maximum ?? double.PositiveInfinity)}]";
        return null;
    }

    private static string Format(double value) => value.ToString("R", Invariant);

    private static Result<string> NormalizeInt(ParameterDescriptor d, string raw)
    {
        if (!long.TryParse(raw.Trim(), NumberStyles.Integer, Invariant, out var value))
            return Result<string>.Fail("不是有效的整数");
        return CheckRange(d, value) is { } error
            ? Result<string>.Fail(error)
            : Result<string>.Ok(value.ToString(Invariant));
    }

    private static Result<string> NormalizeDouble(ParameterDescriptor d, string raw)
    {
        if (!double.TryParse(raw.Trim(), NumberStyles.Float, Invariant, out var value) || !double.IsFinite(value))
            return Result<string>.Fail("不是有效的数值");
        return CheckRange(d, value) is { } error
            ? Result<string>.Fail(error)
            : Result<string>.Ok(Format(value));
    }

    private static Result<string> NormalizeBool(string raw)
    {
        var text = raw.Trim();
        if (bool.TryParse(text, out var value)) return Result<string>.Ok(value ? "True" : "False");
        return text switch
        {
            "1" => Result<string>.Ok("True"),
            "0" => Result<string>.Ok("False"),
            _   => Result<string>.Fail("不是有效的布尔值"),
        };
    }

    private static Result<string> NormalizeEnum(ParameterDescriptor d, string raw)
    {
        var options = d.Options ?? [];
        foreach (var option in options)
        {
            if (string.Equals(option, raw, StringComparison.OrdinalIgnoreCase))
                return Result<string>.Ok(option);
        }
        return Result<string>.Fail($"不是有效选项（可选：{string.Join("/", options)}）");
    }

    private static Result<string> NormalizeString(string raw)
    {
        if (raw.Length > MaxStringLength) return Result<string>.Fail($"长度超过 {MaxStringLength}");
        if (raw.Contains('\0')) return Result<string>.Fail("包含非法字符 NUL");
        return Result<string>.Ok(raw);
    }
}
