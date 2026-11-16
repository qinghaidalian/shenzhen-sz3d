using Sz3D.Core.Infrastructure.Models;

namespace Sz3D.Core.Infrastructure.Contracts;

/// <summary>Receives point clouds produced by an external live acquisition loop.</summary>
public interface ILivePointCloudPublisher
{
    /// <summary>Marks the beginning of an externally driven point-cloud stream.</summary>
    void BeginExternalPointCloudStream();

    /// <summary>Publishes one point cloud from an externally driven stream.</summary>
    /// <param name="pointCloud">The point cloud to publish.</param>
    void PublishExternalPointCloud(PointCloud pointCloud);

    /// <summary>Marks the end of an externally driven point-cloud stream.</summary>
    void EndExternalPointCloudStream();
}
