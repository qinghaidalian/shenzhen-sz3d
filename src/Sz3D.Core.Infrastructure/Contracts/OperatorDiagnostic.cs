namespace Sz3D.Core.Infrastructure.Contracts;

/// <summary>算子发现过程中的一条诊断信息。</summary>
/// <param name="Level">级别："info"、"warning" 或 "error"。</param>
/// <param name="Message">诊断文案。</param>
public sealed record OperatorDiagnostic(string Level, string Message);
