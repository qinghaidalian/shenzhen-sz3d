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
    public bool HasColorImage =>
        TryFindImage(TY_COMPONENT_ID.RGB_CAM_LEFT, out _) || TryFindImage(TY_COMPONENT_ID.RGB_CAM, out _);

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
    /// <returns>Color image Mat (8-bit BGR), or null if not available or not decodable.</returns>
    public Mat? GetColorImage()
    {
        return TryFindColorImage(out var imageData) ? CreateMatFromImageData(imageData) : null;
    }

    /// <summary>
    /// Gets the color image as JPEG bytes for live display.
    /// JPEG frames from the camera are copied without re-encoding; other formats are converted to BGR and encoded.
    /// </summary>
    /// <returns>JPEG-encoded color image, or null if no decodable color image is available.</returns>
    public byte[]? GetColorImageJpeg()
    {
        if (!TryFindColorImage(out var imageData))
            return null;

        if (IsJpeg(imageData.pixelFormat))
            return CopyEncodedBytes(imageData);

        using var bgr = CreateMatFromImageData(imageData);
        if (bgr is null || bgr.Empty())
            return null;

        Cv2.ImEncode(".jpg", bgr, out var encoded);
        return encoded;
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

    private bool TryFindColorImage(out TY_IMAGE_DATA imageData) =>
        TryFindImage(TY_COMPONENT_ID.RGB_CAM_LEFT, out imageData) ||
        TryFindImage(TY_COMPONENT_ID.RGB_CAM, out imageData);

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

    /// <summary>
    /// Copies an SDK image into an owned Mat. Depth and mono images keep their native bit depth;
    /// color images are normalized to 8-bit BGR so callers never receive raw YUV, Bayer, or JPEG buffers.
    /// </summary>
    private static Mat? CreateMatFromImageData(in TY_IMAGE_DATA imageData)
    {
        if (imageData.buffer == IntPtr.Zero || imageData.width <= 0 || imageData.height <= 0)
            return null;

        if (IsJpeg(imageData.pixelFormat))
        {
            var bytes = CopyEncodedBytes(imageData);
            if (bytes is null)
                return null;

            var decoded = Cv2.ImDecode(bytes, ImreadModes.Color);
            if (!decoded.Empty())
                return decoded;

            decoded.Dispose();
            return null;
        }

        var layout = GetLayout((TY_PIXEL_FORMAT)imageData.pixelFormat);
        if (layout is null)
            return null;

        // The SDK owns the buffer and re-queues it when the frame is disposed, so always copy.
        using var view = Mat.FromPixelData(imageData.height, imageData.width, layout.Value.MatType, imageData.buffer);
        if (layout.Value.ToBgr is not { } conversion)
            return view.Clone();

        var bgr = new Mat();
        Cv2.CvtColor(view, bgr, conversion);
        return bgr;
    }

    private static byte[]? CopyEncodedBytes(in TY_IMAGE_DATA imageData)
    {
        if (imageData.size <= 0)
            return null;

        var bytes = new byte[imageData.size];
        Marshal.Copy(imageData.buffer, bytes, 0, bytes.Length);
        return bytes;
    }

    private static bool IsJpeg(uint pixelFormat) =>
        (TY_PIXEL_FORMAT)pixelFormat is TY_PIXEL_FORMAT.JPEG or TY_PIXEL_FORMAT.MJPG or TY_PIXEL_FORMAT.SFNC_JPEG;

    /// <summary>
    /// Maps both camport v1 and GenICam SFNC pixel formats to an OpenCV layout and an optional BGR conversion.
    /// </summary>
    private static (MatType MatType, ColorConversionCodes? ToBgr)? GetLayout(TY_PIXEL_FORMAT format) => format switch
    {
        TY_PIXEL_FORMAT.DEPTH16 or TY_PIXEL_FORMAT.SFNC_COORD3D_C16 => (MatType.CV_16UC1, null),
        TY_PIXEL_FORMAT.MONO16 or TY_PIXEL_FORMAT.SFNC_MONO16 or TY_PIXEL_FORMAT.TOF_IR_MONO16 => (MatType.CV_16UC1, null),
        TY_PIXEL_FORMAT.MONO or TY_PIXEL_FORMAT.SFNC_MONO8 => (MatType.CV_8UC1, null),
        TY_PIXEL_FORMAT.BGR or TY_PIXEL_FORMAT.SFNC_BGR8 => (MatType.CV_8UC3, null),
        TY_PIXEL_FORMAT.RGB or TY_PIXEL_FORMAT.SFNC_RGB8 => (MatType.CV_8UC3, ColorConversionCodes.RGB2BGR),
        TY_PIXEL_FORMAT.YUYV or TY_PIXEL_FORMAT.SFNC_YUV422_8 => (MatType.CV_8UC2, ColorConversionCodes.YUV2BGR_YUYV),
        TY_PIXEL_FORMAT.YVYU => (MatType.CV_8UC2, ColorConversionCodes.YUV2BGR_YVYU),
        TY_PIXEL_FORMAT.SFNC_YUV422_8_UYVY => (MatType.CV_8UC2, ColorConversionCodes.YUV2BGR_UYVY),
        // OpenCV names Bayer patterns by the second row's first two pixels, so sensor GB/BG/GR/RG maps to GR/RG/GB/BG.
        TY_PIXEL_FORMAT.BAYER8GB or TY_PIXEL_FORMAT.SFNC_BAYER_GBRG8 => (MatType.CV_8UC1, ColorConversionCodes.BayerGR2BGR),
        TY_PIXEL_FORMAT.BAYER8BG or TY_PIXEL_FORMAT.SFNC_BAYER_BGGR8 => (MatType.CV_8UC1, ColorConversionCodes.BayerRG2BGR),
        TY_PIXEL_FORMAT.BAYER8GR or TY_PIXEL_FORMAT.SFNC_BAYER_GRBG8 => (MatType.CV_8UC1, ColorConversionCodes.BayerGB2BGR),
        TY_PIXEL_FORMAT.BAYER8RG or TY_PIXEL_FORMAT.SFNC_BAYER_RGGB8 => (MatType.CV_8UC1, ColorConversionCodes.BayerBG2BGR),
        _ => null
    };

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
