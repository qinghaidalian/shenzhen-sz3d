using Sz3D.Core.Infrastructure;
using Sz3D.Core.Infrastructure.Contracts;
using Sz3D.Plugins.Algorithms.Image2D;
using Sz3D.Presentation.WPF.Services;

namespace Sz3D.Presentation.WPF.Tests.Services;

/// <summary><see cref="OperatorCatalogBuilder"/> 与 <see cref="NodeLibrary"/>：提供者注册、隔离、去重与线程安全。</summary>
public sealed class OperatorCatalogBuilderTests
{
    private const string FakeTypeIdA = "fake.catalog:Alpha";
    private const string FakeTypeIdB = "fake.catalog:Beta";

    [Fact]
    public void Build_RegistersProviderOperators()
    {
        var provider = new FakeProvider(Descriptor(FakeTypeIdA, "Alpha"), Descriptor(FakeTypeIdB, "Beta"));

        var (operators, diagnostics) = OperatorCatalogBuilder.Build([], [provider], @"C:\base");

        Assert.Equal([FakeTypeIdA, FakeTypeIdB], operators.Select(o => o.TypeId));
        var alpha = operators[0];
        Assert.Equal("C++ 算子", alpha.Category);
        Assert.Equal("Alpha", alpha.Name);
        Assert.Equal("desc", alpha.Description);
        Assert.IsType<DummyNode>(alpha.Factory());
        Assert.Empty(diagnostics);
        Assert.Equal(@"C:\base", provider.LastContext!.BaseDirectory);
    }

    [Fact]
    public void Build_ProviderReportsAreCollected()
    {
        var provider = new FakeProvider(Descriptor(FakeTypeIdA, "Alpha"))
        {
            OnDiscover = ctx => ctx.Report(new OperatorDiagnostic("warning", "跳过一个坏算子")),
        };

        var (_, diagnostics) = OperatorCatalogBuilder.Build([], [provider], "");

        Assert.Equal(new OperatorDiagnostic("warning", "跳过一个坏算子"), Assert.Single(diagnostics));
    }

    [Fact]
    public void Build_ThrowingProvider_IsIsolated_AndLoggedAsError()
    {
        var throwing = new ThrowingProvider();
        var healthy = new FakeProvider(Descriptor(FakeTypeIdA, "Alpha"));

        var (operators, diagnostics) = OperatorCatalogBuilder.Build([], [throwing, healthy], "");

        Assert.Equal([FakeTypeIdA], operators.Select(o => o.TypeId));
        var error = Assert.Single(diagnostics);
        Assert.Equal("error", error.Level);
        Assert.StartsWith($"动态算子提供者 {typeof(ThrowingProvider).FullName} 失败：", error.Message);
        Assert.Contains("provider boom", error.Message);
    }

    [Fact]
    public void Build_DuplicateTypeId_FirstWins_WithWarning()
    {
        var first = new FakeProvider(Descriptor(FakeTypeIdA, "First"));
        var second = new FakeProvider(Descriptor(FakeTypeIdA, "Second"));

        var (operators, diagnostics) = OperatorCatalogBuilder.Build([], [first, second], "");

        Assert.Equal("First", Assert.Single(operators).Name);
        var warning = Assert.Single(diagnostics);
        Assert.Equal("warning", warning.Level);
        Assert.Contains(FakeTypeIdA, warning.Message);
    }

    [Fact]
    public void Build_ReflectionOperator_WinsOverProvider()
    {
        const string realTypeId = "Sz3D.Plugins.Algorithms:GaussianBlurNode";
        var provider = new FakeProvider(Descriptor(realTypeId, "Fake blur"));

        var (operators, diagnostics) = OperatorCatalogBuilder.Build(
            [typeof(GaussianBlurNode).Assembly], [provider], "");

        var kept = Assert.Single(operators, o => o.TypeId == realTypeId);
        Assert.IsType<GaussianBlurNode>(kept.Factory());
        Assert.Equal("高斯滤波", kept.Name);
        var warning = Assert.Single(diagnostics, d => d.Message.Contains(realTypeId));
        Assert.Equal("warning", warning.Level);
    }

    [Fact]
    public void SafeGetTypes_ReturnsTypes_ForNormalAssembly()
    {
        var reports = new List<OperatorDiagnostic>();

        var types = OperatorCatalogBuilder.SafeGetTypes(typeof(GaussianBlurNode).Assembly, reports.Add);

        Assert.Contains(typeof(GaussianBlurNode), types);
        Assert.Empty(reports);
    }

    [Fact]
    public void NodeLibrary_DoesNotContainTestTypesOrFakeProviderOperators()
    {
        var testPrefix = typeof(OperatorCatalogBuilderTests).Assembly.GetName().Name + ":";

        Assert.DoesNotContain(NodeLibrary.Operators, o => o.TypeId.StartsWith(testPrefix, StringComparison.Ordinal));
        Assert.DoesNotContain(NodeLibrary.Operators, o => o.TypeId is FakeTypeIdA or FakeTypeIdB);
        Assert.Contains(NodeLibrary.Operators, o => o.TypeId == "Sz3D.Plugins.Algorithms:GaussianBlurNode");
    }

    [Fact]
    public void NodeLibrary_ConcurrentFirstAccess_ReturnsSameInstances()
    {
        var operators = new IReadOnlyList<OperatorDescriptor>[8];
        var diagnostics = new IReadOnlyList<OperatorDiagnostic>[8];

        Parallel.For(0, 8, i =>
        {
            operators[i] = NodeLibrary.Operators;
            diagnostics[i] = NodeLibrary.Diagnostics;
        });

        Assert.All(operators, o => Assert.Same(operators[0], o));
        Assert.All(diagnostics, d => Assert.Same(diagnostics[0], d));
    }

    private static NodeTypeDescriptor Descriptor(string typeId, string name) =>
        new(typeId, "C++ 算子", name, "desc", "1.0.0", false, () => new DummyNode());

    /// <summary>测试用提供者（internal，NodeLibrary 只实例化顶层 public 类型）。</summary>
    internal sealed class FakeProvider(params NodeTypeDescriptor[] descriptors) : IDynamicOperatorProvider
    {
        public OperatorDiscoveryContext? LastContext { get; private set; }

        public Action<OperatorDiscoveryContext>? OnDiscover { get; init; }

        public IReadOnlyList<NodeTypeDescriptor> DiscoverOperators(OperatorDiscoveryContext context)
        {
            LastContext = context;
            OnDiscover?.Invoke(context);
            return descriptors;
        }
    }

    /// <summary>违反“不得抛出”约定的提供者。</summary>
    internal sealed class ThrowingProvider : IDynamicOperatorProvider
    {
        public IReadOnlyList<NodeTypeDescriptor> DiscoverOperators(OperatorDiscoveryContext context) =>
            throw new InvalidOperationException("provider boom");
    }

    /// <summary>测试专用节点（不加 [NodeType]）。</summary>
    internal sealed class DummyNode : NodeBase
    {
        public override IReadOnlyList<PortDescriptor> InputPorts => [];
        public override IReadOnlyList<PortDescriptor> OutputPorts => [];
        public override Task ExecuteAsync(INodeExecutionContext context, CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
