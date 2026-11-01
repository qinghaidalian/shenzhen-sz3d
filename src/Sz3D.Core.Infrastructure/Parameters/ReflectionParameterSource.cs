using System.Collections.Concurrent;
using System.Globalization;
using System.Reflection;
using Sz3D.Core.Infrastructure.Common;
using Sz3D.Core.Infrastructure.Contracts;

namespace Sz3D.Core.Infrastructure.Parameters;

/// <summary>
/// C# 节点的参数源适配器：把带 <see cref="NodeParameterAttribute"/> 的属性映射为
/// <see cref="ParameterDescriptor"/>，读写转换与旧版 ParameterViewModel 逐字一致。
/// </summary>
public sealed class ReflectionParameterSource : INodeParameterSource
{
    private sealed record Entry(PropertyInfo Property, ParameterDescriptor Descriptor, bool IsRanged);

    private static readonly ConcurrentDictionary<Type, Entry[]> Cache = new();

    private readonly NodeBase _target;
    private readonly Entry[] _entries;

    /// <summary>为指定节点实例创建参数源。</summary>
    /// <param name="target">参数所属的节点实例。</param>
    public ReflectionParameterSource(NodeBase target)
    {
        ArgumentNullException.ThrowIfNull(target);
        _target     = target;
        _entries    = Cache.GetOrAdd(target.GetType(), BuildEntries);
        Descriptors = Array.ConvertAll(_entries, e => e.Descriptor);
    }

    /// <inheritdoc />
    public string OwnerName => _target.GetType().Name;

    /// <inheritdoc />
    public IReadOnlyList<ParameterDescriptor> Descriptors { get; }

    /// <inheritdoc />
    public string GetValue(string name) =>
        Find(name) is { } entry ? entry.Property.GetValue(_target)?.ToString() ?? "" : "";

    /// <inheritdoc />
    public Result SetValue(string name, string? value)
    {
        if (value is null) return Result.Fail("值不能为空");
        if (Find(name) is not { } entry) return Result.Fail("未知参数");

        var prop = entry.Property;
        var type = prop.PropertyType;
        try
        {
            object converted = type.IsEnum
                ? Enum.Parse(type, value, ignoreCase: true)
                : Convert.ChangeType(value, type, CultureInfo.InvariantCulture);

            // 只有特性显式设置了范围才检查；现有算子均未设置，行为不变。
            if (entry.IsRanged
                && ParameterValueCodec.CheckRange(entry.Descriptor, Convert.ToDouble(converted, CultureInfo.InvariantCulture)) is { } rangeError)
                return Result.Fail(rangeError);

            prop.SetValue(_target, converted);
            return Result.Ok();
        }
        catch (Exception ex) when (ex is FormatException or InvalidCastException
                                       or OverflowException or ArgumentException
                                       or TargetInvocationException)
        {
            // 非法输入属于业务错误：以 Fail 返回原因，由调用方（VM）记日志。
            // TargetInvocationException 来自节点属性 setter 自身的校验，取内部异常信息。
            var reason = (ex as TargetInvocationException)?.InnerException?.Message ?? ex.Message;
            return Result.Fail(reason);
        }
    }

    private Entry? Find(string name)
    {
        foreach (var entry in _entries)
        {
            if (entry.Property.Name == name) return entry;
        }
        return null;
    }

    private static Entry[] BuildEntries(Type type)
    {
        var entries = new List<Entry>();
        foreach (var prop in type.GetProperties())
        {
            if (prop.GetCustomAttribute<NodeParameterAttribute>() is not { } attr) continue;

            var propType = prop.PropertyType;
            var kind = InferKind(propType, attr);
            double? min  = double.IsNaN(attr.Minimum) ? null : attr.Minimum;
            double? max  = double.IsNaN(attr.Maximum) ? null : attr.Maximum;
            double? step = double.IsNaN(attr.Step) ? null : attr.Step;

            var descriptor = new ParameterDescriptor(
                Name:          prop.Name,
                DisplayName:   attr.DisplayName ?? prop.Name,
                Kind:          kind,
                ValueTypeName: propType.Name,
                Minimum:       min,
                Maximum:       max,
                Step:          step,
                Unit:          attr.Unit,
                Options:       propType.IsEnum ? Enum.GetNames(propType) : null,
                Description:   attr.Description,
                Group:         attr.Group,
                FileFilter:    kind == ParameterKind.FilePath ? attr.FileFilter : null);

            var isRanged = (min is not null || max is not null)
                           && kind is ParameterKind.Int or ParameterKind.Double;
            entries.Add(new Entry(prop, descriptor, isRanged));
        }
        return [.. entries];
    }

    private static ParameterKind InferKind(Type type, NodeParameterAttribute attr)
    {
        if (type == typeof(bool)) return ParameterKind.Bool;
        if (type.IsEnum) return ParameterKind.Enum;
        if (type == typeof(string)) return attr.IsFilePath ? ParameterKind.FilePath : ParameterKind.String;
        return Type.GetTypeCode(type) switch
        {
            TypeCode.SByte or TypeCode.Byte or TypeCode.Int16 or TypeCode.UInt16
                or TypeCode.Int32 or TypeCode.UInt32 or TypeCode.Int64 or TypeCode.UInt64 => ParameterKind.Int,
            TypeCode.Single or TypeCode.Double or TypeCode.Decimal => ParameterKind.Double,
            _ => ParameterKind.String,
        };
    }
}
