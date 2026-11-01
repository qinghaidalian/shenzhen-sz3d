using Sz3D.Core.Infrastructure.Common;
using Sz3D.Core.Infrastructure.Contracts;
using Sz3D.Core.Infrastructure.Parameters;

namespace Sz3D.Core.Infrastructure.Tests.Parameters;

public sealed class NodeParameterSourcesTests
{
    private class PlainNode : NodeBase
    {
        [NodeParameter] public int Value { get; set; }

        public override IReadOnlyList<PortDescriptor> InputPorts  => [];
        public override IReadOnlyList<PortDescriptor> OutputPorts => [];
        public override Task ExecuteAsync(INodeExecutionContext context, CancellationToken cancellationToken) =>
            Task.CompletedTask;
    }

    private sealed class SelfDescribingNode : PlainNode, INodeParameterSource
    {
        public string OwnerName => "Self";
        public IReadOnlyList<ParameterDescriptor> Descriptors => [];
        public string GetValue(string name) => "";
        public Result SetValue(string name, string? value) => Result.Ok();
    }

    [Fact]
    public void Null_Throws() => Assert.Throws<ArgumentNullException>(() => NodeParameterSources.For(null!));

    [Fact]
    public void PlainNode_GetsReflectionSource()
    {
        var source = NodeParameterSources.For(new PlainNode());
        Assert.IsType<ReflectionParameterSource>(source);
        Assert.Equal("Value", Assert.Single(source.Descriptors).Name);
    }

    [Fact]
    public void SelfDescribingNode_ReturnsItself()
    {
        var node = new SelfDescribingNode();
        Assert.Same(node, NodeParameterSources.For(node));
    }
}
