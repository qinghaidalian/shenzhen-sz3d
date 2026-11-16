using System.IO;
using System.Reflection;
using Sz3D.Core.Infrastructure;
using Sz3D.Core.Infrastructure.Contracts;

namespace Sz3D.Presentation.WPF.Services;

/// <summary>算子目录中的一项（来自插件 [NodeType] 元数据或动态算子提供者）。</summary>
public sealed record OperatorDescriptor(
    string TypeId,
    string Category,
    string Name,
    string Description,
    bool IsPhase2,
    Func<NodeBase> Factory);

/// <summary>算子分组（如「图像处理 2D」「图像处理 3D」）。</summary>
public sealed record OperatorGroup(string Title, IReadOnlyList<OperatorDescriptor> Items);

/// <summary>
/// 算子库——通过反射扫描插件程序集中的 [NodeType] 节点，并汇总公开的 <see cref="IDynamicOperatorProvider"/>
/// 发现的运行时算子（如 C++ 原生算子），供右侧「算子列表」展示与拖拽建节点。
/// 首版从输出目录加载插件 DLL。扫描只做一次，线程安全。
/// </summary>
public static class NodeLibrary
{
    private static readonly Lazy<(IReadOnlyList<OperatorDescriptor> Operators, IReadOnlyList<OperatorDiagnostic> Diagnostics)> _catalog =
        new(Scan, LazyThreadSafetyMode.ExecutionAndPublication);

    private static readonly Lazy<IReadOnlyList<OperatorGroup>> _groups =
        new(BuildGroups, LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>全部已注册算子（TypeId 唯一）。</summary>
    public static IReadOnlyList<OperatorDescriptor> Operators => _catalog.Value.Operators;

    /// <summary>扫描期间产生的诊断（插件加载失败、提供者错误、TypeId 重复等）。</summary>
    public static IReadOnlyList<OperatorDiagnostic> Diagnostics => _catalog.Value.Diagnostics;

    /// <summary>按类别分组、组内按名称排序的算子。</summary>
    public static IReadOnlyList<OperatorGroup> Groups => _groups.Value;

    private static IReadOnlyList<OperatorGroup> BuildGroups() =>
        Operators
            .GroupBy(o => o.Category)
            .OrderBy(g => g.Key)
            .Select(g => new OperatorGroup(g.Key, g.OrderBy(o => o.Name).ToList()))
            .ToList();

    private static (IReadOnlyList<OperatorDescriptor> Operators, IReadOnlyList<OperatorDiagnostic> Diagnostics) Scan()
    {
        var loadDiagnostics = new List<OperatorDiagnostic>();

        // 1) 从输出目录加载插件 DLL，使反射可发现 NodeBase 子类；单个失败不影响主界面
        foreach (var dll in Directory.GetFiles(AppContext.BaseDirectory, "Sz3D.Plugins.*.dll"))
        {
            try
            {
                Assembly.LoadFrom(dll);
            }
            catch (Exception ex)
            {
                loadDiagnostics.Add(new OperatorDiagnostic("error", $"插件加载失败 {Path.GetFileName(dll)}：{ex.Message}"));
            }
        }
        // 1.1) 从 plugins 子目录加载插件 DLL
        var pluginsDir = Path.Combine(AppContext.BaseDirectory, "plugins");
        if (Directory.Exists(pluginsDir))
        {
            foreach (var dll in Directory.GetFiles(pluginsDir, "Sz3D.Plugins.*.dll"))
            {
                try
                {
                    Assembly.LoadFrom(dll);
                }
                catch (Exception ex)
                {
                    loadDiagnostics.Add(new OperatorDiagnostic("error", $"插件加载失败 {Path.GetFileName(dll)}：{ex.Message}"));
                }
            }
        }

        // 2) 扫描所有已加载程序集：[NodeType] 节点 + 公开的动态算子提供者
        var assemblies = AppDomain.CurrentDomain.GetAssemblies();
        var providers = DiscoverProviders(assemblies, loadDiagnostics);
        var (operators, diagnostics) = OperatorCatalogBuilder.Build(assemblies, providers, AppContext.BaseDirectory);

        return (operators, [.. loadDiagnostics, .. diagnostics]);
    }

    /// <summary>
    /// 实例化程序集中的动态算子提供者。只接受顶层 public、非抽象、非泛型定义、
    /// 有公开无参构造函数且实现 <see cref="IDynamicOperatorProvider"/> 的类型；构造失败记 error 并跳过。
    /// </summary>
    private static List<IDynamicOperatorProvider> DiscoverProviders(
        IEnumerable<Assembly> assemblies, List<OperatorDiagnostic> diagnostics)
    {
        var providers = new List<IDynamicOperatorProvider>();
        foreach (var asm in assemblies)
        {
            // 类型枚举的 warning 由 OperatorCatalogBuilder.Build 统一上报，这里丢弃以免重复
            foreach (var type in OperatorCatalogBuilder.SafeGetTypes(asm, _ => { }))
            {
                if (!type.IsPublic || type.IsAbstract || type.IsGenericTypeDefinition) continue;
                if (!typeof(IDynamicOperatorProvider).IsAssignableFrom(type)) continue;
                if (type.GetConstructor(Type.EmptyTypes) is null) continue;

                try
                {
                    providers.Add((IDynamicOperatorProvider)Activator.CreateInstance(type)!);
                }
                catch (Exception ex)
                {
                    var reason = (ex as TargetInvocationException)?.InnerException?.Message ?? ex.Message;
                    diagnostics.Add(new OperatorDiagnostic("error", $"动态算子提供者 {type.FullName} 创建失败：{reason}"));
                }
            }
        }
        return providers;
    }
}
