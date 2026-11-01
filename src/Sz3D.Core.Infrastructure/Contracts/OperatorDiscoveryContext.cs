namespace Sz3D.Core.Infrastructure.Contracts;

/// <summary>算子发现上下文。</summary>
/// <param name="BaseDirectory">应用基目录，提供者据此定位插件文件。</param>
/// <param name="Report">诊断回调，用于上报单项发现失败或提示信息。</param>
public sealed record OperatorDiscoveryContext(string BaseDirectory, Action<OperatorDiagnostic> Report);
