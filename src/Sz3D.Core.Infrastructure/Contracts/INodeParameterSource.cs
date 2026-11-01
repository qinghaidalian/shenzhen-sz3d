using Sz3D.Core.Infrastructure.Common;

namespace Sz3D.Core.Infrastructure.Contracts;

/// <summary>节点参数源：属性面板与项目序列化只通过此接口读写参数。</summary>
public interface INodeParameterSource
{
    /// <summary>所属节点名，用于 warning 文案中的「{Owner}.{Name}」。</summary>
    string OwnerName { get; }

    /// <summary>参数描述符列表，顺序即面板顺序。</summary>
    IReadOnlyList<ParameterDescriptor> Descriptors { get; }

    /// <summary>以字符串形式读取参数当前值。</summary>
    /// <param name="name">参数名（<see cref="ParameterDescriptor.Name"/>）。</param>
    /// <returns>当前值的字符串形式；未知名称返回空字符串。</returns>
    string GetValue(string name);

    /// <summary>以字符串形式写入参数值。失败时值不变，不抛异常。</summary>
    /// <param name="name">参数名（<see cref="ParameterDescriptor.Name"/>）。</param>
    /// <param name="value">新值；为 null 时返回 <c>Fail("值不能为空")</c>。</param>
    /// <returns>成功返回 Ok；失败返回 Fail，Error 为原因。</returns>
    Result SetValue(string name, string? value);
}
