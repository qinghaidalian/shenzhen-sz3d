using Sz3D.Core.Infrastructure.Contracts;

namespace Sz3D.Plugins.Native.Tests.Fakes;

/// <summary>
/// 模拟 UiContext：输入与输出共用同一个按端口名索引的存储（与 PortId 不区分方向一致），
/// GetInput 在键缺失或值为 null 时抛 InvalidOperationException。
/// </summary>
internal sealed class FakeExecutionContext : INodeExecutionContext
{
    private readonly Lock _sync = new();

    /// <summary>端口名 → 值。</summary>
    public Dictionary<string, object?> Store { get; } = new(StringComparer.Ordinal);

    public IProgress<NodeProgress> Progress { get; } = new Progress<NodeProgress>(_ => { });

    public ILiveFrameSink? LiveFrameSink => null;

    public ILivePointCloudSink? LivePointCloudSink => null;

    public T GetInput<T>(string portName)
    {
        lock (_sync)
        {
            return (T)(Store.GetValueOrDefault(portName) ?? throw new InvalidOperationException($"输入端口 '{portName}' 没有数据。"));
        }
    }

    public void SetOutput<T>(string portName, T value)
    {
        lock (_sync) Store[portName] = value;
    }

    public void LogInfo(string message) { }

    public void LogWarning(string message) { }

    public void LogError(string message) { }
}
