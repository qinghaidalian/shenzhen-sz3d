using System.Runtime.InteropServices;
using OpenCvSharp;
using Sz3D.Core.Infrastructure.Common;
using Sz3D.Plugins.Percipio.Native;

namespace Sz3D.Plugins.Percipio;

/// <summary>
/// Represents a captured frame from a Percipio device.
/// Provides access to depth, color, and IR image data.
/// </summary>
public sealed class PercipioFrame : IDisposable
{
    private readonly TY_FRAME_DATA _frameData;
    private Func<Result>? _releaseBuffer;
    private bool _disposed;

    internal PercipioFrame(TY_FRAME_DATA frameData, Func<Result>? releaseBuffer = null)
    {
        _frameData = frameData;
        _releaseBuffer = releaseBuffer;
        Timestamp = frameData.validCount > 0 && frameData.image[0].buffer != IntPtr.Zero
            ? frameData.image[0].timestamp
            : 0;
    }

    internal Result BufferReleaseResult { get; private set; } = Result.Ok();

    /// <summary>
    /// Timestamp of the frame in microseconds.
    /// </summary>
    public ulong Timestamp { get; }

    /// <summary>
    /// Number of valid images in this frame.
    /// </summary>
    public int ImageCount => _frameData.validCount;

    /// <summary>
    /// Check if this frame contains a depth image.
    /// </summary>
    public bool HasDepthImage => TryFindImage(TY_COMPONENT_ID.DEPTH_CAM, out _);

    /// <summary>
    /// Check if this frame contains a color/RGB image.
    /// </summary>
    public bool HasColorImage => TryFindImage(TY_COMPONENT_ID.RGB_CAM_LEFT, out _);

    /// <summary>
    /// Check if this frame contains an IR image.
    /// </summary>
    public bool HasIRImage => TryFindImage(TY_COMPONENT_ID.IR_CAM_LEFT, out _);

    /// <summary>
    /// Get the depth image as an OpenCV Mat (16-bit single channel).
    /// </summary>
    /// <returns>Depth image Mat, or null if not available.</returns>
    public Mat? GetDepthImage()
    {
        if (!TryFindImage(TY_COMPONENT_ID.DEPTH_CAM, out var imageData))
            return null;

        return CreateMatFromImageData(imageData);
    }

    /// <summary>
    /// Get the raw depth buffer pointer for point cloud generation.
    /// </summary>
    /// <returns>IntPtr to the depth buffer, or null if not available.</returns>
    public IntPtr? GetDepthBuffer()
    {
        if (!TryFindImage(TY_COMPONENT_ID.DEPTH_CAM, out var imageData))
            return null;

        return imageData.buffer;
    }

    /// <summary>
    /// Get the depth image dimensions.
    /// </summary>
    /// <returns>Tuple of (width, height) or null if depth not available.</returns>
    public (int Width, int Height)? GetDepthDimensions()
    {
        if (!TryFindImage(TY_COMPONENT_ID.DEPTH_CAM, out var imageData))
            return null;

        return (imageData.width, imageData.height);
    }

    /// <summary>
    /// Get the color/RGB image as an OpenCV Mat.
    /// </summary>
    /// <returns>Color image Mat (BGR format), or null if not available.</returns>
    public Mat? GetColorImage()
    {
        // Try RGB_CAM_LEFT first, then RGB_CAM
        if (TryFindImage(TY_COMPONENT_ID.RGB_CAM_LEFT, out var imageData) ||
            TryFindImage(TY_COMPONENT_ID.RGB_CAM, out imageData))
        {
            return CreateMatFromImageData(imageData);
        }
        return null;
    }

    /// <summary>
    /// Get the IR image as an OpenCV Mat.
    /// </summary>
    /// <returns>IR image Mat, or null if not available.</returns>
    public Mat? GetIRImage()
    {
        if (TryFindImage(TY_COMPONENT_ID.IR_CAM_LEFT, out var imageData))
        {
            return CreateMatFromImageData(imageData);
        }
        return null;
    }

    /// <summary>
    /// Get the right IR image as an OpenCV Mat.
    /// </summary>
    /// <returns>Right IR image Mat, or null if not available.</returns>
    public Mat? GetIRRightImage()
    {
        if (TryFindImage(TY_COMPONENT_ID.IR_CAM_RIGHT, out var imageData))
        {
            return CreateMatFromImageData(imageData);
        }
        return null;
    }

    /// <summary>
    /// Get all images in this frame.
    /// </summary>
    public IEnumerable<(TY_COMPONENT_ID Component, Mat Image)> GetAllImages()
    {
        for (int i = 0; i < _frameData.validCount; i++)
        {
            ref var img = ref _frameData.image[i];
            if (img.status != (int)TY_STATUS.OK || img.buffer == IntPtr.Zero || img.width <= 0 || img.height <= 0)
                continue;

            var mat = CreateMatFromImageData(img);
            if (mat != null)
            {
                yield return (img.componentID, mat);
            }
        }
    }

    private bool TryFindImage(TY_COMPONENT_ID componentId, out TY_IMAGE_DATA imageData)
    {
        imageData = default;

        for (int i = 0; i < _frameData.validCount; i++)
        {
            ref var img = ref _frameData.image[i];
            if (img.status == (int)TY_STATUS.OK && img.componentID.HasFlag(componentId) && img.buffer != IntPtr.Zero && img.width > 0 && img.height > 0)
            {
                imageData = img;
                return true;
            }
        }

        return false;
    }

    private static Mat? CreateMatFromImageData(in TY_IMAGE_DATA imageData)
    {
        if (imageData.buffer == IntPtr.Zero || imageData.width <= 0 || imageData.height <= 0)
            return null;

        // Determine pixel format and MatType
        var matType = GetMatType(imageData.pixelFormat);
        if (matType == null)
            return null;

        // Create Mat using FromPixelData (wraps existing buffer, doesn't copy)
        // We need to copy since the SDK buffer is managed by PercipioDevice
        var tempMat = Mat.FromPixelData(
            imageData.height,
            imageData.width,
            matType.Value,
            imageData.buffer);

        // Clone to create our own copy
        var result = tempMat.Clone();
        return result;
    }

    private static MatType? GetMatType(uint pixelFormat)
    {
        // Convert Percipio pixel format to OpenCV MatType
        var format = (TY_PIXEL_FORMAT)pixelFormat;

        return format switch
        {
            TY_PIXEL_FORMAT.DEPTH16 => MatType.CV_16UC1,
            TY_PIXEL_FORMAT.MONO16 => MatType.CV_16UC1,
            TY_PIXEL_FORMAT.MONO => MatType.CV_8UC1,
            TY_PIXEL_FORMAT.RGB => MatType.CV_8UC3,
            TY_PIXEL_FORMAT.BGR => MatType.CV_8UC3,
            TY_PIXEL_FORMAT.YUYV => MatType.CV_8UC2,
            TY_PIXEL_FORMAT.YVYU => MatType.CV_8UC2,
            TY_PIXEL_FORMAT.TOF_IR_MONO16 => MatType.CV_16UC1,
            _ => null
        };
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        var releaseBuffer = Interlocked.Exchange(ref _releaseBuffer, null);
        if (releaseBuffer is null)
            return;

        try
        {
            BufferReleaseResult = releaseBuffer();
        }
        catch (Exception ex)
        {
            BufferReleaseResult = Result.Fail($"阶段=buffer.enqueue exception={ex.Message}");
        }
    }

    public override string ToString() => $"PercipioFrame: {ImageCount} images, timestamp={Timestamp}";
}
