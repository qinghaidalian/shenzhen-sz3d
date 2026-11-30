namespace Sz3D.Core.Infrastructure.Contracts;

/// <summary>
/// Receives images produced by an acquisition loop that a node owns (for example a 3D camera's color stream)
/// and shows them in the 2D view. Implemented by the UI-side live frame sink.
/// </summary>
public interface ILiveImagePublisher
{
    /// <summary>Publishes one encoded image (JPEG, PNG, or BMP) to the 2D view.</summary>
    /// <param name="encodedImage">The encoded image bytes. The caller must not modify the array afterwards.</param>
    /// <remarks>May be called from a background thread; implementations marshal to the UI thread and may drop frames.</remarks>
    void PublishExternalImage(byte[] encodedImage);
}
