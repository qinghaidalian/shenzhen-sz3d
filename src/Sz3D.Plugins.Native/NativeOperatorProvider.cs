using System.Runtime.InteropServices;
using Sz3D.Core.Infrastructure.Contracts;
using Sz3D.Plugins.Native.Descriptors;
using Sz3D.Plugins.Native.Interop;

namespace Sz3D.Plugins.Native;

/// <summary>
/// 发现 C++ 算子：扫描目录中的 <c>Sz3D.Native.*.dll</c>（仅顶层，按文件名排序），加载、校验自描述，
/// 把每个算子注册为 <c>{pluginId}:{typeName}</c>。单个文件失败只记诊断并跳过；未注册任何算子的库会被释放（D3）。
/// </summary>
public sealed class NativeOperatorProvider : IDynamicOperatorProvider
{
    private readonly string? _directory;

    /// <summary>使用 <c>{context.BaseDirectory}\plugins\native</c> 作为扫描目录。</summary>
    public NativeOperatorProvider()
    {
    }

    /// <summary>使用显式目录（忽略 <see cref="OperatorDiscoveryContext.BaseDirectory"/>），供测试使用。</summary>
    /// <param name="directory">扫描目录。</param>
    public NativeOperatorProvider(string directory)
    {
        ArgumentException.ThrowIfNullOrEmpty(directory);
        _directory = directory;
    }

    /// <summary>发现目录中的 C++ 算子。不抛出；所有失败通过 <see cref="OperatorDiscoveryContext.Report"/> 上报。</summary>
    /// <param name="context">发现上下文。</param>
    /// <returns>发现到的算子类型描述符。</returns>
    public IReadOnlyList<NodeTypeDescriptor> DiscoverOperators(OperatorDiscoveryContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var report = context.Report;
        var result = new List<NodeTypeDescriptor>();

        if (RuntimeInformation.ProcessArchitecture != Architecture.X64)
        {
            report(new OperatorDiagnostic("warning", "C++ 算子仅支持 x64 进程，已跳过"));
            return result;
        }

        var dir = _directory ?? Path.Combine(context.BaseDirectory, "plugins", "native");
        List<string> files;
        try
        {
            if (!Directory.Exists(dir))
            {
                report(new OperatorDiagnostic("info", $"未找到 C++ 算子目录 {dir}，跳过"));
                return result;
            }
            files = [.. Directory.EnumerateFiles(dir, "Sz3D.Native.*.dll", SearchOption.TopDirectoryOnly)
                // 3 字符扩展名的通配会同时匹配 .dllx 之类，按真实扩展名再过滤一次
                .Where(f => f.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
                .OrderBy(f => Path.GetFileName(f), StringComparer.OrdinalIgnoreCase)];
        }
        catch (Exception ex)   // 目录不可访问等：记 error，不影响其他算子来源
        {
            report(new OperatorDiagnostic("error", $"无法枚举 C++ 算子目录 {dir}：{ex.Message}"));
            return result;
        }

        var pluginIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var path in files)
            LoadFile(path, pluginIds, result, report);
        return result;
    }

    private static void LoadFile(
        string path, HashSet<string> pluginIds, List<NodeTypeDescriptor> result, Action<OperatorDiagnostic> report)
    {
        var fileName = Path.GetFileName(path);
        NativePluginLibrary? library = null;
        var registered = false;
        try
        {
            var loaded = NativePluginLibrary.TryLoad(path);
            if (!loaded.IsSuccess)
            {
                report(new OperatorDiagnostic("error", loaded.Error));
                return;
            }
            library = loaded.Value!;

            var parsed = NativeDescriptorParser.Parse(
                library.DescriptorJson, library, w => report(new OperatorDiagnostic("warning", w)));
            if (!parsed.IsSuccess)
            {
                report(new OperatorDiagnostic("error", $"{fileName} 描述符无效：{parsed.Error}"));
                return;
            }
            var plugin = parsed.Value!;
            if (pluginIds.Contains(plugin.PluginId))
            {
                report(new OperatorDiagnostic("error", $"pluginId {plugin.PluginId} 重复（{fileName}），已跳过"));
                return;
            }
            if (plugin.Operators.Count == 0)
            {
                report(new OperatorDiagnostic("error", $"{fileName} 没有可用的算子，已跳过"));
                return;
            }

            var descriptors = plugin.Operators.Select(type => new NodeTypeDescriptor(
                TypeId: type.TypeId,
                Category: type.Category,
                Name: type.DisplayName,
                Description: type.Description,
                Version: type.Version,
                IsPhase2: false,
                Factory: () => new NativeOperatorNode(type))).ToList();
            result.AddRange(descriptors);
            pluginIds.Add(plugin.PluginId);
            registered = true;
            report(new OperatorDiagnostic(
                "info", $"C++ 算子库 {plugin.PluginId} {plugin.Version} 已加载，算子数量={plugin.Operators.Count}（{fileName}）"));
        }
        catch (Exception ex)   // 实现 bug 或未预料的运行时异常：跳过该文件，不影响其余文件
        {
            report(new OperatorDiagnostic("error", $"处理 C++ 算子库 {fileName} 时发生意外错误：{ex}"));
        }
        finally
        {
            // 未注册任何算子时没有任何类型或句柄引用该库，释放是安全的
            if (!registered) library?.Free();
        }
    }
}
