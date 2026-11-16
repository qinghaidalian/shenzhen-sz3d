namespace Sz3D.Core.Infrastructure.Contracts;

/// <summary>Controls a node-owned background execution session independently of graph execution.</summary>
public interface IExecutionSessionController
{
    /// <summary>Requests the session to stop without waiting for background work to finish.</summary>
    void RequestStop();
}
