namespace Sz3D.Core.Infrastructure.Contracts;

/// <summary>运行时算子提供者（如 C++ 原生算子），由 NodeLibrary 在扫描时调用。</summary>
public interface IDynamicOperatorProvider
{
    /// <summary>发现运行时算子。实现不得抛出；单项失败通过 <see cref="OperatorDiscoveryContext.Report"/> 上报。</summary>
    /// <param name="context">发现上下文（基目录与诊断回调）。</param>
    /// <returns>发现到的算子类型描述符；没有时返回空列表。</returns>
    IReadOnlyList<NodeTypeDescriptor> DiscoverOperators(OperatorDiscoveryContext context);
}
