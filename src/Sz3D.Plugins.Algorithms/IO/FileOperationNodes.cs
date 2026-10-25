using Sz3D.Core.Infrastructure;
using Sz3D.Core.Infrastructure.Contracts;

namespace Sz3D.Plugins.Algorithms.IO;

// ───────────────────────────────────────────────────────────────────────────
// 「文件操作」(File) 分类下的占位算子（Phase 1）。
// 当前均为占位实现：记录日志并输出直通/默认值，不执行真实文件系统操作，
// 后续按各自功能补全。端口与参数先给出合理骨架。
// ───────────────────────────────────────────────────────────────────────────

/// <summary>目录操作工具——创建/遍历/删除目录等操作（占位）。</summary>
[NodeType(Category = "文件操作", Name = "目录操作工具",
    Description = "创建/遍历/删除目录等操作（占位实现，待接入文件系统操作）")]
public sealed class DirectoryOperationNode : NodeBase
{
    /// <summary>目标目录路径。</summary>
    [NodeParameter] public string DirectoryPath { get; set; } = "";

    public override IReadOnlyList<PortDescriptor> InputPorts  => [];
    public override IReadOnlyList<PortDescriptor> OutputPorts => [new("Path", typeof(string), PortDirection.Output)];

    public override Task ExecuteAsync(INodeExecutionContext ctx, CancellationToken ct)
    {
        // TODO(文件操作): 实现目录操作
        ctx.LogInfo($"目录操作工具（占位）：路径={DirectoryPath}");
        ctx.SetOutput("Path", DirectoryPath);
        return Task.CompletedTask;
    }
}

/// <summary>判断文件存在——检查指定路径的文件是否存在（占位）。</summary>
[NodeType(Category = "文件操作", Name = "判断文件存在",
    Description = "检查指定路径的文件是否存在（占位实现，待接入文件系统判断）")]
public sealed class FileExistsNode : NodeBase
{
    /// <summary>待检查的文件路径。</summary>
    [NodeParameter] public string FilePath { get; set; } = "";

    public override IReadOnlyList<PortDescriptor> InputPorts  => [];
    public override IReadOnlyList<PortDescriptor> OutputPorts => [new("Exists", typeof(bool), PortDirection.Output)];

    public override Task ExecuteAsync(INodeExecutionContext ctx, CancellationToken ct)
    {
        // TODO(文件操作): 实现文件存在判断
        ctx.LogInfo($"判断文件存在（占位）：路径={FilePath}");
        ctx.SetOutput("Exists", false);
        return Task.CompletedTask;
    }
}

/// <summary>生成日志——向日志文件写入一条记录（占位）。</summary>
[NodeType(Category = "文件操作", Name = "生成日志",
    Description = "向日志文件写入一条记录（占位实现，待接入日志写入）")]
public sealed class GenerateLogNode : NodeBase
{
    /// <summary>日志内容。</summary>
    [NodeParameter] public string Message { get; set; } = "";

    public override IReadOnlyList<PortDescriptor> InputPorts  => [new("Message", typeof(string), PortDirection.Input)];
    public override IReadOnlyList<PortDescriptor> OutputPorts => [new("Done", typeof(bool), PortDirection.Output)];

    public override Task ExecuteAsync(INodeExecutionContext ctx, CancellationToken ct)
    {
        // TODO(文件操作): 实现日志写入
        ctx.LogInfo("生成日志（占位）");
        ctx.SetOutput("Done", true);
        return Task.CompletedTask;
    }
}

/// <summary>统计——对文件/数据做计数或汇总统计（占位）。</summary>
[NodeType(Category = "文件操作", Name = "统计",
    Description = "对文件/数据做计数或汇总统计（占位实现，待接入统计逻辑）")]
public sealed class FileStatisticsNode : NodeBase
{
    public override IReadOnlyList<PortDescriptor> InputPorts  => [];
    public override IReadOnlyList<PortDescriptor> OutputPorts => [new("Count", typeof(int), PortDirection.Output)];

    public override Task ExecuteAsync(INodeExecutionContext ctx, CancellationToken ct)
    {
        // TODO(文件操作): 实现统计
        ctx.LogInfo("统计（占位）");
        ctx.SetOutput("Count", 0);
        return Task.CompletedTask;
    }
}

/// <summary>生成时间戳——输出当前时间戳字符串（占位）。</summary>
[NodeType(Category = "文件操作", Name = "生成时间戳",
    Description = "输出当前时间戳字符串（占位实现，待接入格式化规则）")]
public sealed class GenerateTimestampNode : NodeBase
{
    /// <summary>时间戳格式（如 yyyy-MM-dd_HHmmss）。</summary>
    [NodeParameter] public string Format { get; set; } = "yyyy-MM-dd_HHmmss";

    public override IReadOnlyList<PortDescriptor> InputPorts  => [];
    public override IReadOnlyList<PortDescriptor> OutputPorts => [new("Timestamp", typeof(string), PortDirection.Output)];

    public override Task ExecuteAsync(INodeExecutionContext ctx, CancellationToken ct)
    {
        // TODO(文件操作): 按 Format 生成时间戳
        ctx.LogInfo($"生成时间戳（占位）：格式={Format}");
        ctx.SetOutput("Timestamp", "");
        return Task.CompletedTask;
    }
}
