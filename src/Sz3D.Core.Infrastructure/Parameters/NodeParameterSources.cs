using Sz3D.Core.Infrastructure.Contracts;

namespace Sz3D.Core.Infrastructure.Parameters;

/// <summary>为节点选择参数源的入口。</summary>
public static class NodeParameterSources
{
    /// <summary>
    /// 返回节点的参数源：节点自身实现了 <see cref="INodeParameterSource"/>（如原生节点）则直接返回，
    /// 否则返回基于 [NodeParameter] 反射的 <see cref="ReflectionParameterSource"/>。
    /// </summary>
    /// <param name="node">节点实例，不能为 null。</param>
    /// <returns>该节点的参数源。</returns>
    public static INodeParameterSource For(NodeBase node)
    {
        ArgumentNullException.ThrowIfNull(node);
        return node as INodeParameterSource ?? new ReflectionParameterSource(node);
    }
}
