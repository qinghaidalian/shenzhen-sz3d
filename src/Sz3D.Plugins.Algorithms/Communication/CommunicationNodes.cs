using Sz3D.Core.Infrastructure;
using Sz3D.Core.Infrastructure.Contracts;

namespace Sz3D.Plugins.Algorithms.Communication;

// ───────────────────────────────────────────────────────────────────────────
// 「通讯」(Communication) 分类下的占位算子（Phase 1）。
// 当前均为占位实现：记录日志并输出直通/默认值，不建立真实网络连接，
// 后续按各自协议补全。端口与参数先给出合理骨架。
// 已有的 TCP 客户端（TcpClientNode）同属本分类。
// ───────────────────────────────────────────────────────────────────────────

/// <summary>通用 Modbus 客户端——通过 Modbus TCP 读写寄存器（占位）。</summary>
[NodeType(Category = "通讯", Name = "通用Modbus客户端",
    Description = "通过 Modbus TCP 读写寄存器（占位实现，待接入 NModbus）")]
public sealed class GenericModbusClientNode : NodeBase
{
    /// <summary>服务器 IP 地址。</summary>
    [NodeParameter] public string Host { get; set; } = "127.0.0.1";

    /// <summary>服务器端口。</summary>
    [NodeParameter] public int Port { get; set; } = 502;

    public override IReadOnlyList<PortDescriptor> InputPorts  => [new("Data", typeof(string), PortDirection.Input)];
    public override IReadOnlyList<PortDescriptor> OutputPorts => [new("Data", typeof(string), PortDirection.Output)];

    public override Task ExecuteAsync(INodeExecutionContext ctx, CancellationToken ct)
    {
        // TODO(通讯): 实现 Modbus 客户端读写
        ctx.LogInfo($"通用Modbus客户端（占位）：{Host}:{Port}");
        ctx.SetOutput("Data", "");
        return Task.CompletedTask;
    }
}

/// <summary>通用 TCP 客户端——连接 TCP 服务器收发数据（占位）。</summary>
[NodeType(Category = "通讯", Name = "通用TCP客户端",
    Description = "连接 TCP 服务器收发数据（占位实现，待接入 TCP 客户端）")]
public sealed class GenericTcpClientNode : NodeBase
{
    /// <summary>服务器 IP 地址。</summary>
    [NodeParameter] public string Host { get; set; } = "127.0.0.1";

    /// <summary>服务器端口。</summary>
    [NodeParameter] public int Port { get; set; } = 8080;

    public override IReadOnlyList<PortDescriptor> InputPorts  => [new("Data", typeof(string), PortDirection.Input)];
    public override IReadOnlyList<PortDescriptor> OutputPorts => [new("Data", typeof(string), PortDirection.Output)];

    public override Task ExecuteAsync(INodeExecutionContext ctx, CancellationToken ct)
    {
        // TODO(通讯): 实现 TCP 客户端收发
        ctx.LogInfo($"通用TCP客户端（占位）：{Host}:{Port}");
        ctx.SetOutput("Data", "");
        return Task.CompletedTask;
    }
}

/// <summary>通用 TCP 服务器——监听端口接收客户端数据（占位）。</summary>
[NodeType(Category = "通讯", Name = "通用TCP服务器",
    Description = "监听端口接收客户端数据（占位实现，待接入 TCP 服务器）")]
public sealed class GenericTcpServerNode : NodeBase
{
    /// <summary>监听端口。</summary>
    [NodeParameter] public int Port { get; set; } = 8080;

    public override IReadOnlyList<PortDescriptor> InputPorts  => [];
    public override IReadOnlyList<PortDescriptor> OutputPorts => [new("Data", typeof(string), PortDirection.Output)];

    public override Task ExecuteAsync(INodeExecutionContext ctx, CancellationToken ct)
    {
        // TODO(通讯): 实现 TCP 服务器监听
        ctx.LogInfo($"通用TCP服务器（占位）：端口={Port}");
        ctx.SetOutput("Data", "");
        return Task.CompletedTask;
    }
}

/// <summary>自定义 TCP 服务器——按自定义协议收发的 TCP 服务器（占位）。</summary>
[NodeType(Category = "通讯", Name = "自定义TCP服务器",
    Description = "按自定义协议收发的 TCP 服务器（占位实现，待接入自定义协议）")]
public sealed class CustomTcpServerNode : NodeBase
{
    /// <summary>监听端口。</summary>
    [NodeParameter] public int Port { get; set; } = 8080;

    public override IReadOnlyList<PortDescriptor> InputPorts  => [new("Data", typeof(string), PortDirection.Input)];
    public override IReadOnlyList<PortDescriptor> OutputPorts => [new("Data", typeof(string), PortDirection.Output)];

    public override Task ExecuteAsync(INodeExecutionContext ctx, CancellationToken ct)
    {
        // TODO(通讯): 实现自定义协议 TCP 服务器
        ctx.LogInfo($"自定义TCP服务器（占位）：端口={Port}");
        ctx.SetOutput("Data", "");
        return Task.CompletedTask;
    }
}

/// <summary>十六进制 TCP 服务器接收——以十六进制格式接收 TCP 数据（占位）。</summary>
[NodeType(Category = "通讯", Name = "十六进制TCP服务器接收",
    Description = "以十六进制格式接收 TCP 数据（占位实现，待接入 TCP 服务器）")]
public sealed class HexTcpServerReceiveNode : NodeBase
{
    public override IReadOnlyList<PortDescriptor> InputPorts  => [];
    public override IReadOnlyList<PortDescriptor> OutputPorts => [new("Hex", typeof(string), PortDirection.Output)];

    public override Task ExecuteAsync(INodeExecutionContext ctx, CancellationToken ct)
    {
        // TODO(通讯): 实现十六进制 TCP 接收
        ctx.LogInfo("十六进制TCP服务器接收（占位）");
        ctx.SetOutput("Hex", "");
        return Task.CompletedTask;
    }
}

/// <summary>十六进制 TCP 服务器发送——以十六进制格式发送 TCP 数据（占位）。</summary>
[NodeType(Category = "通讯", Name = "十六进制TCP服务器发送",
    Description = "以十六进制格式发送 TCP 数据（占位实现，待接入 TCP 服务器）")]
public sealed class HexTcpServerSendNode : NodeBase
{
    public override IReadOnlyList<PortDescriptor> InputPorts  => [new("Hex", typeof(string), PortDirection.Input)];
    public override IReadOnlyList<PortDescriptor> OutputPorts => [new("Done", typeof(bool), PortDirection.Output)];

    public override Task ExecuteAsync(INodeExecutionContext ctx, CancellationToken ct)
    {
        // TODO(通讯): 实现十六进制 TCP 发送
        ctx.LogInfo("十六进制TCP服务器发送（占位）");
        ctx.SetOutput("Done", true);
        return Task.CompletedTask;
    }
}

/// <summary>手眼标定 TCP 服务器——为手眼标定流程提供 TCP 数据交互（占位）。</summary>
[NodeType(Category = "通讯", Name = "手眼标定TCP服务器",
    Description = "为手眼标定流程提供 TCP 数据交互（占位实现，待接入标定协议）")]
public sealed class HandEyeTcpServerNode : NodeBase
{
    /// <summary>监听端口。</summary>
    [NodeParameter] public int Port { get; set; } = 8080;

    public override IReadOnlyList<PortDescriptor> InputPorts  => [new("Data", typeof(string), PortDirection.Input)];
    public override IReadOnlyList<PortDescriptor> OutputPorts => [new("Data", typeof(string), PortDirection.Output)];

    public override Task ExecuteAsync(INodeExecutionContext ctx, CancellationToken ct)
    {
        // TODO(通讯): 实现手眼标定 TCP 服务器
        ctx.LogInfo($"手眼标定TCP服务器（占位）：端口={Port}");
        ctx.SetOutput("Data", "");
        return Task.CompletedTask;
    }
}

/// <summary>S7 连接读取——建立 S7 连接并读取 PLC 数据（占位）。</summary>
[NodeType(Category = "通讯", Name = "S7ClientConnectionRead",
    Description = "建立 S7 连接并读取 PLC 数据（占位实现，待接入 S7 协议）")]
public sealed class S7ClientConnectionReadNode : NodeBase
{
    public override IReadOnlyList<PortDescriptor> InputPorts  => [];
    public override IReadOnlyList<PortDescriptor> OutputPorts => [new("Data", typeof(string), PortDirection.Output)];

    public override Task ExecuteAsync(INodeExecutionContext ctx, CancellationToken ct)
    {
        // TODO(通讯): 实现 S7 连接读取
        ctx.LogInfo("S7ClientConnectionRead（占位）");
        ctx.SetOutput("Data", "");
        return Task.CompletedTask;
    }
}

/// <summary>S7 连接写入——建立 S7 连接并写入 PLC 数据（占位）。</summary>
[NodeType(Category = "通讯", Name = "S7ClientConnectionWrite",
    Description = "建立 S7 连接并写入 PLC 数据（占位实现，待接入 S7 协议）")]
public sealed class S7ClientConnectionWriteNode : NodeBase
{
    public override IReadOnlyList<PortDescriptor> InputPorts  => [new("Data", typeof(string), PortDirection.Input)];
    public override IReadOnlyList<PortDescriptor> OutputPorts => [new("Done", typeof(bool), PortDirection.Output)];

    public override Task ExecuteAsync(INodeExecutionContext ctx, CancellationToken ct)
    {
        // TODO(通讯): 实现 S7 连接写入
        ctx.LogInfo("S7ClientConnectionWrite（占位）");
        ctx.SetOutput("Done", true);
        return Task.CompletedTask;
    }
}

/// <summary>S7 读取——从已有 S7 连接读取数据（占位）。</summary>
[NodeType(Category = "通讯", Name = "S7ClientRead",
    Description = "从已有 S7 连接读取数据（占位实现，待接入 S7 协议）")]
public sealed class S7ClientReadNode : NodeBase
{
    public override IReadOnlyList<PortDescriptor> InputPorts  => [];
    public override IReadOnlyList<PortDescriptor> OutputPorts => [new("Data", typeof(string), PortDirection.Output)];

    public override Task ExecuteAsync(INodeExecutionContext ctx, CancellationToken ct)
    {
        // TODO(通讯): 实现 S7 读取
        ctx.LogInfo("S7ClientRead（占位）");
        ctx.SetOutput("Data", "");
        return Task.CompletedTask;
    }
}

/// <summary>S7 写入——向已有 S7 连接写入数据（占位）。</summary>
[NodeType(Category = "通讯", Name = "S7ClientWrite",
    Description = "向已有 S7 连接写入数据（占位实现，待接入 S7 协议）")]
public sealed class S7ClientWriteNode : NodeBase
{
    public override IReadOnlyList<PortDescriptor> InputPorts  => [new("Data", typeof(string), PortDirection.Input)];
    public override IReadOnlyList<PortDescriptor> OutputPorts => [new("Done", typeof(bool), PortDirection.Output)];

    public override Task ExecuteAsync(INodeExecutionContext ctx, CancellationToken ct)
    {
        // TODO(通讯): 实现 S7 写入
        ctx.LogInfo("S7ClientWrite（占位）");
        ctx.SetOutput("Done", true);
        return Task.CompletedTask;
    }
}

/// <summary>TCP 服务器接收——从 TCP 服务器接收数据（占位）。</summary>
[NodeType(Category = "通讯", Name = "TCP服务器接收",
    Description = "从 TCP 服务器接收数据（占位实现，待接入 TCP 服务器）")]
public sealed class TcpServerReceiveNode : NodeBase
{
    public override IReadOnlyList<PortDescriptor> InputPorts  => [];
    public override IReadOnlyList<PortDescriptor> OutputPorts => [new("Data", typeof(string), PortDirection.Output)];

    public override Task ExecuteAsync(INodeExecutionContext ctx, CancellationToken ct)
    {
        // TODO(通讯): 实现 TCP 服务器接收
        ctx.LogInfo("TCP服务器接收（占位）");
        ctx.SetOutput("Data", "");
        return Task.CompletedTask;
    }
}

/// <summary>TCP 服务器发送——通过 TCP 服务器发送数据（占位）。</summary>
[NodeType(Category = "通讯", Name = "TCP服务器发送",
    Description = "通过 TCP 服务器发送数据（占位实现，待接入 TCP 服务器）")]
public sealed class TcpServerSendNode : NodeBase
{
    public override IReadOnlyList<PortDescriptor> InputPorts  => [new("Data", typeof(string), PortDirection.Input)];
    public override IReadOnlyList<PortDescriptor> OutputPorts => [new("Done", typeof(bool), PortDirection.Output)];

    public override Task ExecuteAsync(INodeExecutionContext ctx, CancellationToken ct)
    {
        // TODO(通讯): 实现 TCP 服务器发送
        ctx.LogInfo("TCP服务器发送（占位）");
        ctx.SetOutput("Done", true);
        return Task.CompletedTask;
    }
}

/// <summary>测试 TCP 命令服务器——用于调试的 TCP 命令响应服务器（占位）。</summary>
[NodeType(Category = "通讯", Name = "测试TCP命令服务器",
    Description = "用于调试的 TCP 命令响应服务器（占位实现，待接入命令协议）")]
public sealed class TestTcpCommandServerNode : NodeBase
{
    /// <summary>监听端口。</summary>
    [NodeParameter] public int Port { get; set; } = 8080;

    public override IReadOnlyList<PortDescriptor> InputPorts  => [new("Command", typeof(string), PortDirection.Input)];
    public override IReadOnlyList<PortDescriptor> OutputPorts => [new("Response", typeof(string), PortDirection.Output)];

    public override Task ExecuteAsync(INodeExecutionContext ctx, CancellationToken ct)
    {
        // TODO(通讯): 实现测试 TCP 命令服务器
        ctx.LogInfo($"测试TCP命令服务器（占位）：端口={Port}");
        ctx.SetOutput("Response", "");
        return Task.CompletedTask;
    }
}

/// <summary>测试 TCP 服务器——用于调试的回显 TCP 服务器（占位）。</summary>
[NodeType(Category = "通讯", Name = "测试TCP服务器",
    Description = "用于调试的回显 TCP 服务器（占位实现，待接入 TCP 服务器）")]
public sealed class TestTcpServerNode : NodeBase
{
    /// <summary>监听端口。</summary>
    [NodeParameter] public int Port { get; set; } = 8080;

    public override IReadOnlyList<PortDescriptor> InputPorts  => [new("Data", typeof(string), PortDirection.Input)];
    public override IReadOnlyList<PortDescriptor> OutputPorts => [new("Data", typeof(string), PortDirection.Output)];

    public override Task ExecuteAsync(INodeExecutionContext ctx, CancellationToken ct)
    {
        // TODO(通讯): 实现测试 TCP 服务器
        ctx.LogInfo($"测试TCP服务器（占位）：端口={Port}");
        ctx.SetOutput("Data", "");
        return Task.CompletedTask;
    }
}
