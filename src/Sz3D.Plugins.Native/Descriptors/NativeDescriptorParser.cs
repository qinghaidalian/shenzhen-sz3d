using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Sz3D.Core.Infrastructure.Common;
using Sz3D.Core.Infrastructure.Contracts;
using Sz3D.Core.Infrastructure.Models;
using Sz3D.Core.Infrastructure.Parameters;
using Sz3D.Plugins.Native.Interop;

namespace Sz3D.Plugins.Native.Descriptors;

/// <summary>
/// 解析并校验来自不受信任 DLL 的自描述 JSON（D2.4 结构，D10.4 规则）。
/// 插件级错误返回 <see cref="Result{T}.Fail"/>；算子级错误只跳过该算子并通过 warn 回调上报
/// <c>{pluginId}:{typeName} 已跳过：{原因}</c>。可选字段不合法（如超长）时回退为缺省值，不影响注册。
/// </summary>
internal static partial class NativeDescriptorParser
{
    private const int MaxOperators = 1024;
    private const int MaxPortsPerDirection = 32;
    private const int MaxParameters = 128;
    private const int MaxOptions = 256;

    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        MaxDepth = 16,
    };

    private static readonly Dictionary<string, (NativeValueType ValueType, Type ClrType)> PortTypes = new(StringComparer.Ordinal)
    {
        ["PointCloud"] = (NativeValueType.PointCloud, typeof(PointCloud)),
        ["Image"] = (NativeValueType.Image, typeof(byte[])),
        ["Double"] = (NativeValueType.Double, typeof(double)),
        ["Int"] = (NativeValueType.Int, typeof(int)),
        ["Bool"] = (NativeValueType.Bool, typeof(bool)),
        ["String"] = (NativeValueType.String, typeof(string)),
    };

    private static readonly Dictionary<string, ParameterKind> Kinds = new(StringComparer.Ordinal)
    {
        ["int"] = ParameterKind.Int,
        ["double"] = ParameterKind.Double,
        ["bool"] = ParameterKind.Bool,
        ["string"] = ParameterKind.String,
        ["enum"] = ParameterKind.Enum,
        ["filePath"] = ParameterKind.FilePath,
    };

    [GeneratedRegex(@"^[a-z0-9]+(\.[a-z0-9_-]+)*$", RegexOptions.CultureInvariant)]
    private static partial Regex PluginIdPattern();

    [GeneratedRegex(@"^[A-Za-z_][A-Za-z0-9_]{0,63}$", RegexOptions.CultureInvariant)]
    private static partial Regex NamePattern();

    /// <summary>解析描述符。</summary>
    /// <param name="json">自描述 JSON。</param>
    /// <param name="library">提供算子的库，写入每个 <see cref="NativeOperatorType"/>。</param>
    /// <param name="warn">算子级 warning 回调（完整文案）。</param>
    /// <returns>成功时为插件描述（算子可能为空）；失败时 Error 为原因（含 JSON 路径）。</returns>
    public static Result<NativePluginDescription> Parse(string json, INativeOperatorLibrary library, Action<string> warn)
    {
        ArgumentNullException.ThrowIfNull(json);
        ArgumentNullException.ThrowIfNull(library);
        ArgumentNullException.ThrowIfNull(warn);

        NativePluginDescriptorDto? dto;
        try
        {
            dto = JsonSerializer.Deserialize<NativePluginDescriptorDto>(json, Options);
        }
        catch (JsonException ex)   // 不受信任输入的格式错误属业务失败：原因（含路径）随 Result 返回，由调用方记 error
        {
            return Fail($"JSON 无效：{ex.Message}");
        }
        if (dto is null) return Fail("根对象为空（$）");

        if (dto.AbiVersion is not { } abi) return Fail("缺少 abiVersion（$.abiVersion）");
        if (abi != (int)NativeAbiConstants.AbiVersion) return Fail($"abiVersion 必须为 1，实际为 {abi}（$.abiVersion）");

        var pluginId = dto.PluginId;
        if (string.IsNullOrEmpty(pluginId)) return Fail("缺少 pluginId（$.pluginId）");
        if (pluginId.Length > 128 || !PluginIdPattern().IsMatch(pluginId)) return Fail($"pluginId「{pluginId}」不合法（$.pluginId）");

        if (dto.Operators is not { } operators) return Fail("缺少 operators（$.operators）");
        if (operators.Count is < 1 or > MaxOperators)
            return Fail($"operators 元素个数必须在 1–{MaxOperators} 之间，实际为 {operators.Count}（$.operators）");

        var pluginName = OptionalText(dto.PluginName, 128) ?? pluginId;
        var version = OptionalText(dto.Version, 32) ?? "1.0.0";

        var types = new List<NativeOperatorType>();
        var typeNames = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < operators.Count; i++)
        {
            var element = operators[i];
            var label = TryGetTypeName(element) ?? $"operators[{i}]";
            var parsed = ParseOperator(element, library, pluginId);
            if (!parsed.IsSuccess)
            {
                warn($"{pluginId}:{label} 已跳过：{parsed.Error}");
                continue;
            }
            var type = parsed.Value!;
            if (!typeNames.Add(type.TypeName))
            {
                warn($"{pluginId}:{label} 已跳过：typeName 在插件内重复");
                continue;
            }
            types.Add(type);
        }

        return Result<NativePluginDescription>.Ok(new NativePluginDescription(pluginId, pluginName, version, types));
    }

    private static Result<NativePluginDescription> Fail(string reason) => Result<NativePluginDescription>.Fail(reason);

    private static string? TryGetTypeName(JsonElement element) =>
        element.ValueKind == JsonValueKind.Object
        && element.TryGetProperty("typeName", out var name)
        && name.ValueKind == JsonValueKind.String
            ? name.GetString()
            : null;

    /// <summary>可选文本字段：缺省、空串或超长时返回 null（调用方回退为缺省值）。</summary>
    private static string? OptionalText(string? value, int maxLength) =>
        string.IsNullOrEmpty(value) || value.Length > maxLength ? null : value;

    private static Result<NativeOperatorType> ParseOperator(JsonElement element, INativeOperatorLibrary library, string pluginId)
    {
        if (element.ValueKind != JsonValueKind.Object) return OperatorFail("算子必须是 JSON 对象");

        NativeOperatorDescriptorDto dto;
        try
        {
            dto = element.Deserialize<NativeOperatorDescriptorDto>(Options)!;
        }
        catch (JsonException ex)   // 单个算子的字段类型错误只跳过该算子，原因随 Result 返回并由调用方记 warning
        {
            return OperatorFail($"字段类型错误：{ex.Message}");
        }

        var typeName = dto.TypeName;
        if (string.IsNullOrEmpty(typeName)) return OperatorFail("缺少 typeName");
        if (!NamePattern().IsMatch(typeName)) return OperatorFail($"typeName「{typeName}」不合法");

        var inputs = ParsePorts(dto.Inputs, isInput: true);
        if (!inputs.IsSuccess) return OperatorFail(inputs.Error);
        var outputs = ParsePorts(dto.Outputs, isInput: false);
        if (!outputs.IsSuccess) return OperatorFail(outputs.Error);
        var parameters = ParseParameters(dto.Parameters);
        if (!parameters.IsSuccess) return OperatorFail(parameters.Error);

        return Result<NativeOperatorType>.Ok(new NativeOperatorType(
            library,
            pluginId,
            typeName,
            OptionalText(dto.DisplayName, 64) ?? typeName,
            OptionalText(dto.Category, 64) ?? "C++ 算子",
            OptionalText(dto.Description, 1024) ?? "",
            OptionalText(dto.Version, 32) ?? "1.0.0",
            inputs.Value!,
            outputs.Value!,
            parameters.Value!));
    }

    private static Result<NativeOperatorType> OperatorFail(string reason) => Result<NativeOperatorType>.Fail(reason);

    private static Result<IReadOnlyList<NativePort>> ParsePorts(List<NativePortDescriptorDto?>? ports, bool isInput)
    {
        var direction = isInput ? "输入" : "输出";
        if (ports is null) return Result<IReadOnlyList<NativePort>>.Ok([]);
        if (ports.Count > MaxPortsPerDirection)
            return Result<IReadOnlyList<NativePort>>.Fail($"{direction}端口超过 {MaxPortsPerDirection} 个");

        var result = new List<NativePort>(ports.Count);
        var names = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < ports.Count; i++)
        {
            var port = ports[i];
            if (port is null) return Result<IReadOnlyList<NativePort>>.Fail($"{direction}端口[{i}] 为空");
            var name = port.Name;
            if (string.IsNullOrEmpty(name) || !NamePattern().IsMatch(name))
                return Result<IReadOnlyList<NativePort>>.Fail($"{direction}端口名「{name}」不合法");
            if (!names.Add(name))
                return Result<IReadOnlyList<NativePort>>.Fail($"{direction}端口名「{name}」重复");
            if (port.Type is null || !PortTypes.TryGetValue(port.Type, out var type))
                return Result<IReadOnlyList<NativePort>>.Fail($"{direction}端口 '{name}' 的类型「{port.Type}」未知");
            result.Add(new NativePort(name, type.ValueType, type.ClrType, isInput && port.Optional == true));
        }
        return Result<IReadOnlyList<NativePort>>.Ok(result);
    }

    private static Result<IReadOnlyList<ParameterDescriptor>> ParseParameters(List<NativeParameterDescriptorDto?>? parameters)
    {
        if (parameters is null) return Result<IReadOnlyList<ParameterDescriptor>>.Ok([]);
        if (parameters.Count > MaxParameters)
            return Result<IReadOnlyList<ParameterDescriptor>>.Fail($"参数超过 {MaxParameters} 个");

        var result = new List<ParameterDescriptor>(parameters.Count);
        var names = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < parameters.Count; i++)
        {
            var parsed = ParseParameter(parameters[i], i, names);
            if (!parsed.IsSuccess) return Result<IReadOnlyList<ParameterDescriptor>>.Fail(parsed.Error);
            result.Add(parsed.Value!);
        }
        return Result<IReadOnlyList<ParameterDescriptor>>.Ok(result);
    }

    private static Result<ParameterDescriptor> ParseParameter(NativeParameterDescriptorDto? dto, int index, HashSet<string> names)
    {
        if (dto is null) return ParamFail($"参数[{index}] 为空");
        var name = dto.Name;
        if (string.IsNullOrEmpty(name) || !NamePattern().IsMatch(name)) return ParamFail($"参数名「{name}」不合法");
        if (!names.Add(name)) return ParamFail($"参数名「{name}」重复");
        if (dto.Kind is null || !Kinds.TryGetValue(dto.Kind, out var kind)) return ParamFail($"参数 {name} 的 kind「{dto.Kind}」未知");

        double? min = null, max = null, step = null;
        if (kind is ParameterKind.Int or ParameterKind.Double)
        {
            var range = CheckRange(name, kind, dto.Min, dto.Max, dto.Step);
            if (range is not null) return ParamFail(range);
            (min, max, step) = (dto.Min, dto.Max, dto.Step);
        }

        IReadOnlyList<string>? options = null;
        if (kind == ParameterKind.Enum)
        {
            var checkedOptions = CheckOptions(name, dto.Options);
            if (!checkedOptions.IsSuccess) return ParamFail(checkedOptions.Error);
            options = checkedOptions.Value;
        }

        string? fileFilter = null;
        if (kind == ParameterKind.FilePath && !string.IsNullOrEmpty(dto.FileFilter))
        {
            if (dto.FileFilter.Length > 512 || dto.FileFilter.Split('|').Length % 2 != 0)
                return ParamFail($"参数 {name} 的 fileFilter 不合法（长度不超过 512，'|' 分段数为偶数）");
            fileFilter = dto.FileFilter;
        }

        var descriptor = new ParameterDescriptor(
            Name: name,
            DisplayName: OptionalText(dto.DisplayName, 64) ?? name,
            Kind: kind,
            ValueTypeName: kind.ToString(),   // Int/Double/Bool/String/Enum/FilePath（D9.3）
            Minimum: min,
            Maximum: max,
            Step: step,
            Unit: OptionalText(dto.Unit, 32),
            Options: options,
            Description: OptionalText(dto.Description, 1024),
            Group: OptionalText(dto.Group, 32),
            FileFilter: fileFilter);

        var raw = dto.Default ?? DeriveDefault(kind, min, max, options);
        var normalized = ParameterValueCodec.Normalize(descriptor, raw);
        if (!normalized.IsSuccess) return ParamFail($"参数 {name} 的默认值「{raw}」无效：{normalized.Error}");
        return Result<ParameterDescriptor>.Ok(descriptor with { DefaultValue = normalized.Value });
    }

    private static Result<ParameterDescriptor> ParamFail(string reason) => Result<ParameterDescriptor>.Fail(reason);

    private static string? CheckRange(string name, ParameterKind kind, double? min, double? max, double? step)
    {
        if (min is { } a && !double.IsFinite(a)) return $"参数 {name} 的 min 必须是有限值";
        if (max is { } b && !double.IsFinite(b)) return $"参数 {name} 的 max 必须是有限值";
        if (step is { } s && !double.IsFinite(s)) return $"参数 {name} 的 step 必须是有限值";
        if (min is { } lo && max is { } hi && lo > hi) return $"参数 {name} 的 min 不能大于 max";
        if (step is <= 0) return $"参数 {name} 的 step 必须大于 0";
        if (kind == ParameterKind.Int && (!IsInt64(min) || !IsInt64(max)))
            return $"参数 {name} 的 min/max 必须是 int64 范围内的整数";
        return null;
    }

    // long.MinValue 可精确表示为 double；long.MaxValue 转 double 会进位到 2^63，所以上界用开区间
    private static bool IsInt64(double? value) =>
        value is not { } v || (Math.Floor(v) == v && v >= -9223372036854775808.0 && v < 9223372036854775808.0);

    private static Result<IReadOnlyList<string>> CheckOptions(string name, List<string?>? options)
    {
        if (options is null || options.Count is < 1 or > MaxOptions)
            return Result<IReadOnlyList<string>>.Fail($"参数 {name} 的 options 必须有 1–{MaxOptions} 项");
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<string>(options.Count);
        foreach (var option in options)
        {
            if (string.IsNullOrEmpty(option) || option.Length > 64)
                return Result<IReadOnlyList<string>>.Fail($"参数 {name} 的选项必须非空且长度不超过 64");
            if (!seen.Add(option))
                return Result<IReadOnlyList<string>>.Fail($"参数 {name} 的选项「{option}」重复（不区分大小写）");
            result.Add(option);
        }
        return Result<IReadOnlyList<string>>.Ok(result);
    }

    /// <summary>D10.4 缺省默认值：数值取 min（无 min 时为 0，再限制到 max）；bool 为 False；enum 为首项；文本为空串。</summary>
    private static string DeriveDefault(ParameterKind kind, double? min, double? max, IReadOnlyList<string>? options)
    {
        switch (kind)
        {
            case ParameterKind.Int:
            case ParameterKind.Double:
                var value = min ?? 0;
                if (max is { } hi && value > hi) value = hi;
                return kind == ParameterKind.Int
                    ? ((long)value).ToString(Invariant)
                    : value.ToString("R", Invariant);
            case ParameterKind.Bool:
                return "False";
            case ParameterKind.Enum:
                return options is { Count: > 0 } ? options[0] : "";
            default:
                return "";
        }
    }
}
