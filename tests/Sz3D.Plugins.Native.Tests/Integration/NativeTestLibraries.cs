using Sz3D.Core.Infrastructure.Contracts;

namespace Sz3D.Plugins.Native.Tests.Integration;

/// <summary>集成测试使用的真实 C++ 算子 DLL 路径，以及按目录发现一次的算子类型（同一进程内复用）。</summary>
internal static class NativeTestLibraries
{
    /// <summary>示例算子库（相对测试输出目录）。</summary>
    public const string AlgorithmsDll = @"plugins\native\Sz3D.Native.Algorithms.dll";

    /// <summary>测试算子库（相对测试输出目录）。</summary>
    public const string TestOperatorsDll = @"native-testops\Sz3D.Native.TestOperators.dll";

    private static readonly Lazy<(IReadOnlyList<NodeTypeDescriptor> Types, IReadOnlyList<OperatorDiagnostic> Diagnostics)> _algorithms =
        new(() => Discover(Path.GetDirectoryName(FullPath(AlgorithmsDll))!), LazyThreadSafetyMode.ExecutionAndPublication);

    private static readonly Lazy<(IReadOnlyList<NodeTypeDescriptor> Types, IReadOnlyList<OperatorDiagnostic> Diagnostics)> _testOperators =
        new(() => Discover(Path.GetDirectoryName(FullPath(TestOperatorsDll))!), LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>示例算子库发现结果。</summary>
    public static (IReadOnlyList<NodeTypeDescriptor> Types, IReadOnlyList<OperatorDiagnostic> Diagnostics) Algorithms => _algorithms.Value;

    /// <summary>测试算子库发现结果。</summary>
    public static (IReadOnlyList<NodeTypeDescriptor> Types, IReadOnlyList<OperatorDiagnostic> Diagnostics) TestOperators => _testOperators.Value;

    /// <summary>相对测试输出目录的完整路径。</summary>
    public static string FullPath(string relative) => Path.Combine(AppContext.BaseDirectory, relative);

    /// <summary>用真实 <see cref="NativeOperatorProvider"/> 扫描目录。</summary>
    public static (IReadOnlyList<NodeTypeDescriptor> Types, IReadOnlyList<OperatorDiagnostic> Diagnostics) Discover(string directory)
    {
        var diagnostics = new List<OperatorDiagnostic>();
        var types = new NativeOperatorProvider(directory)
            .DiscoverOperators(new OperatorDiscoveryContext(AppContext.BaseDirectory, diagnostics.Add));
        return (types, diagnostics);
    }

    /// <summary>按 TypeId 创建示例库中的节点。</summary>
    public static NativeOperatorNode CreateAlgorithm(string typeName) =>
        (NativeOperatorNode)Algorithms.Types.Single(t => t.TypeId == $"sz3d.native.algorithms:{typeName}").Factory();

    /// <summary>按 TypeId 创建测试库中的节点。</summary>
    public static NativeOperatorNode CreateTestOperator(string typeName) =>
        (NativeOperatorNode)TestOperators.Types.Single(t => t.TypeId == $"sz3d.native.testops:{typeName}").Factory();
}
