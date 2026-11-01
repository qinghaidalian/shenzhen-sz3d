using System.Reflection;
using Sz3D.Core.Infrastructure;
using Sz3D.Core.Infrastructure.Contracts;

namespace Sz3D.Presentation.WPF.Services;

/// <summary>
/// 算子目录构建：C# 反射算子（[NodeType]）在前、动态算子提供者（如 C++ 原生算子）在后，
/// 按 TypeId 先到先得去重。只消费传入的程序集与提供者实例，不做发现，便于测试。
/// </summary>
internal static class OperatorCatalogBuilder
{
    /// <summary>构建算子目录。</summary>
    /// <param name="assemblies">要反射扫描 [NodeType] 节点的程序集。</param>
    /// <param name="providers">动态算子提供者实例；单个提供者失败不影响其他来源。</param>
    /// <param name="baseDirectory">传给提供者的应用基目录。</param>
    /// <returns>去重后的算子列表与扫描诊断。</returns>
    internal static (IReadOnlyList<OperatorDescriptor> Operators, IReadOnlyList<OperatorDiagnostic> Diagnostics)
        Build(IEnumerable<Assembly> assemblies, IEnumerable<IDynamicOperatorProvider> providers, string baseDirectory)
    {
        ArgumentNullException.ThrowIfNull(assemblies);
        ArgumentNullException.ThrowIfNull(providers);
        ArgumentNullException.ThrowIfNull(baseDirectory);

        var diagnostics = new List<OperatorDiagnostic>();
        var candidates = new List<OperatorDescriptor>();

        // 1) C# 反射算子
        foreach (var asm in assemblies)
        {
            foreach (var type in SafeGetTypes(asm, diagnostics.Add))
            {
                if (type.IsAbstract || !typeof(NodeBase).IsAssignableFrom(type)) continue;
                var attr = type.GetCustomAttribute<NodeTypeAttribute>();
                if (attr is null) continue;

                candidates.Add(new OperatorDescriptor(
                    TypeId:      $"{asm.GetName().Name}:{type.Name}",
                    Category:    attr.Category,
                    Name:        attr.Name,
                    Description: attr.Description,
                    IsPhase2:    attr.IsPhase2,
                    Factory:     () => (NodeBase)Activator.CreateInstance(type)!));
            }
        }

        // 2) 动态算子提供者：每个单独隔离，异常记 error
        foreach (var provider in providers)
        {
            try
            {
                var context = new OperatorDiscoveryContext(baseDirectory, diagnostics.Add);
                foreach (var d in provider.DiscoverOperators(context))
                    candidates.Add(new OperatorDescriptor(d.TypeId, d.Category, d.Name, d.Description, d.IsPhase2, d.Factory));
            }
            catch (Exception ex)
            {
                diagnostics.Add(new OperatorDiagnostic("error", $"动态算子提供者 {provider.GetType().FullName} 失败：{ex}"));
            }
        }

        // 3) 按 TypeId 去重（先到先得），保证 LoadProjectFile 的 ToDictionary 不抛
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var operators = new List<OperatorDescriptor>();
        foreach (var op in candidates)
        {
            if (seen.Add(op.TypeId))
                operators.Add(op);
            else
                diagnostics.Add(new OperatorDiagnostic("warning", $"算子 TypeId「{op.TypeId}」重复，已忽略后注册的「{op.Name}」"));
        }

        return (operators, diagnostics);
    }

    /// <summary>
    /// 安全枚举程序集中的类型：部分类型加载失败时取可加载的部分；其他异常记 warning 并返回空。
    /// </summary>
    /// <param name="assembly">要枚举的程序集。</param>
    /// <param name="report">诊断上报回调。</param>
    /// <returns>可用的类型。</returns>
    internal static IReadOnlyList<Type> SafeGetTypes(Assembly assembly, Action<OperatorDiagnostic> report)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        ArgumentNullException.ThrowIfNull(report);
        try
        {
            return assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException ex)
        {
            return ex.Types.OfType<Type>().ToArray();
        }
        catch (Exception ex)
        {
            report(new OperatorDiagnostic("warning", $"无法枚举程序集 {assembly.GetName().Name} 的类型：{ex.Message}"));
            return [];
        }
    }
}
