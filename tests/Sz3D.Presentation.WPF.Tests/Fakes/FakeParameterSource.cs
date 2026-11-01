using Sz3D.Core.Infrastructure.Common;
using Sz3D.Core.Infrastructure.Contracts;
using Sz3D.Core.Infrastructure.Parameters;

namespace Sz3D.Presentation.WPF.Tests.Fakes;

/// <summary>测试用参数源：按描述符经 <see cref="ParameterValueCodec"/> 校验，记录 SetValue 调用。</summary>
internal sealed class FakeParameterSource : INodeParameterSource
{
    private readonly Dictionary<string, string> _values = [];

    public FakeParameterSource(string ownerName, params ParameterDescriptor[] descriptors)
    {
        OwnerName = ownerName;
        Descriptors = descriptors;
        foreach (var d in descriptors)
            _values[d.Name] = d.DefaultValue ?? "";
    }

    public string OwnerName { get; }

    public IReadOnlyList<ParameterDescriptor> Descriptors { get; }

    /// <summary>SetValue 被调用的次数（无论成功与否）。</summary>
    public int SetValueCalls { get; private set; }

    /// <summary>不经 SetValue 直接写入当前值。</summary>
    public void Seed(string name, string value) => _values[name] = value;

    public string GetValue(string name) => _values.GetValueOrDefault(name, "");

    public Result SetValue(string name, string? value)
    {
        SetValueCalls++;
        var d = Descriptors.FirstOrDefault(x => x.Name == name);
        if (d is null) return Result.Fail("未知参数");
        var normalized = ParameterValueCodec.Normalize(d, value);
        if (!normalized.IsSuccess) return Result.Fail(normalized.Error);
        _values[name] = normalized.Value!;
        return Result.Ok();
    }
}
