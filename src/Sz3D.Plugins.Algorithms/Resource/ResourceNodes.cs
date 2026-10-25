using Sz3D.Core.Infrastructure;
using Sz3D.Core.Infrastructure.Contracts;

namespace Sz3D.Plugins.Algorithms.Resource;

// ───────────────────────────────────────────────────────────────────────────
// 「资源」(Resource) 分类下的占位算子（Phase 1）。
// 资源类节点通常在流程中声明/持有一类共享资源（连接、场景、数据中心等），
// 供下游节点引用。当前均为占位实现：记录日志并输出直通/默认值，不建立真实资源，
// 后续按各自资源类型补全。端口与参数先给出合理骨架。
// ───────────────────────────────────────────────────────────────────────────

/// <summary>数据中心资源管理——声明并管理数据中心连接资源（占位）。</summary>
[NodeType(Category = "资源", Name = "数据中心资源管理",
    Description = "声明并管理数据中心连接资源（占位实现，待接入数据中心客户端）")]
public sealed class DataCenterResourceNode : NodeBase
{
    /// <summary>数据中心地址。</summary>
    [NodeParameter] public string Endpoint { get; set; } = "";

    public override IReadOnlyList<PortDescriptor> InputPorts  => [];
    public override IReadOnlyList<PortDescriptor> OutputPorts => [new("Resource", typeof(string), PortDirection.Output)];

    public override Task ExecuteAsync(INodeExecutionContext ctx, CancellationToken ct)
    {
        // TODO(资源): 实现数据中心资源管理
        ctx.LogInfo($"数据中心资源管理（占位）：地址={Endpoint}");
        ctx.SetOutput("Resource", Endpoint);
        return Task.CompletedTask;
    }
}

/// <summary>TCP 服务器连接资源——声明一个可复用的 TCP 服务器连接资源（占位）。</summary>
[NodeType(Category = "资源", Name = "TCP服务器连接资源",
    Description = "声明一个可复用的 TCP 服务器连接资源（占位实现，待接入 TCP 服务器）")]
public sealed class TcpServerResourceNode : NodeBase
{
    /// <summary>监听端口。</summary>
    [NodeParameter] public int Port { get; set; } = 8080;

    public override IReadOnlyList<PortDescriptor> InputPorts  => [];
    public override IReadOnlyList<PortDescriptor> OutputPorts => [new("Resource", typeof(string), PortDirection.Output)];

    public override Task ExecuteAsync(INodeExecutionContext ctx, CancellationToken ct)
    {
        // TODO(资源): 实现 TCP 服务器连接资源
        ctx.LogInfo($"TCP服务器连接资源（占位）：端口={Port}");
        ctx.SetOutput("Resource", "");
        return Task.CompletedTask;
    }
}

/// <summary>S7 客户端连接资源——声明一个可复用的 S7 客户端连接资源（占位）。</summary>
[NodeType(Category = "资源", Name = "S7客户端连接资源",
    Description = "声明一个可复用的 S7 客户端连接资源（占位实现，待接入 S7 协议）")]
public sealed class S7ClientResourceNode : NodeBase
{
    /// <summary>PLC 地址。</summary>
    [NodeParameter] public string Host { get; set; } = "127.0.0.1";

    public override IReadOnlyList<PortDescriptor> InputPorts  => [];
    public override IReadOnlyList<PortDescriptor> OutputPorts => [new("Resource", typeof(string), PortDirection.Output)];

    public override Task ExecuteAsync(INodeExecutionContext ctx, CancellationToken ct)
    {
        // TODO(资源): 实现 S7 客户端连接资源
        ctx.LogInfo($"S7客户端连接资源（占位）：{Host}");
        ctx.SetOutput("Resource", "");
        return Task.CompletedTask;
    }
}

/// <summary>十六进制 TCP 服务器资源——声明按十六进制收发的 TCP 服务器资源（占位）。</summary>
[NodeType(Category = "资源", Name = "十六进制TCP服务器资源",
    Description = "声明按十六进制收发的 TCP 服务器资源（占位实现，待接入 TCP 服务器）")]
public sealed class HexTcpServerResourceNode : NodeBase
{
    /// <summary>监听端口。</summary>
    [NodeParameter] public int Port { get; set; } = 8080;

    public override IReadOnlyList<PortDescriptor> InputPorts  => [];
    public override IReadOnlyList<PortDescriptor> OutputPorts => [new("Resource", typeof(string), PortDirection.Output)];

    public override Task ExecuteAsync(INodeExecutionContext ctx, CancellationToken ct)
    {
        // TODO(资源): 实现十六进制 TCP 服务器资源
        ctx.LogInfo($"十六进制TCP服务器资源（占位）：端口={Port}");
        ctx.SetOutput("Resource", "");
        return Task.CompletedTask;
    }
}

/// <summary>场景资源——声明并持有 3D 场景资源供下游引用（占位）。</summary>
[NodeType(Category = "资源", Name = "场景资源",
    Description = "声明并持有 3D 场景资源供下游引用（占位实现，待接入场景管理）")]
public sealed class SceneResourceNode : NodeBase
{
    /// <summary>场景名称。</summary>
    [NodeParameter] public string SceneName { get; set; } = "default";

    public override IReadOnlyList<PortDescriptor> InputPorts  => [];
    public override IReadOnlyList<PortDescriptor> OutputPorts => [new("Resource", typeof(string), PortDirection.Output)];

    public override Task ExecuteAsync(INodeExecutionContext ctx, CancellationToken ct)
    {
        // TODO(资源): 实现场景资源
        ctx.LogInfo($"场景资源（占位）：场景={SceneName}");
        ctx.SetOutput("Resource", SceneName);
        return Task.CompletedTask;
    }
}

/// <summary>机器人仿真控制资源——声明机器人仿真控制资源供下游引用（占位）。</summary>
[NodeType(Category = "资源", Name = "机器人仿真控制资源",
    Description = "声明机器人仿真控制资源供下游引用（占位实现，待接入仿真控制器）")]
public sealed class RobotSimulationResourceNode : NodeBase
{
    public override IReadOnlyList<PortDescriptor> InputPorts  => [];
    public override IReadOnlyList<PortDescriptor> OutputPorts => [new("Resource", typeof(string), PortDirection.Output)];

    public override Task ExecuteAsync(INodeExecutionContext ctx, CancellationToken ct)
    {
        // TODO(资源): 实现机器人仿真控制资源
        ctx.LogInfo("机器人仿真控制资源（占位）");
        ctx.SetOutput("Resource", "");
        return Task.CompletedTask;
    }
}
