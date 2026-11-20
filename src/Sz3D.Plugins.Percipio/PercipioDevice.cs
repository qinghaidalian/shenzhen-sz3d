using System.Runtime.InteropServices;
using Sz3D.Core.Infrastructure.Common;
using Sz3D.Plugins.Percipio.Native;

namespace Sz3D.Plugins.Percipio;

/// <summary>
/// Represents an opened Percipio device with IDisposable pattern.
/// Provides methods to configure components, start/stop capture, and fetch frames.
/// </summary>
public sealed class PercipioDevice : IDisposable
{
    private readonly PercipioDeviceHandle _handle;
    private readonly string _deviceId;
    private bool _disposed;
    private bool _capturing;
    private readonly List<IntPtr> _buffers = [];

    internal string ComponentConfigurationSummary { get; set; } = string.Empty;

    internal PercipioDevice(PercipioDeviceHandle handle, string deviceId)
    {
        _handle = handle;
        _deviceId = deviceId;
    }

    /// <summary>
    /// The device serial number/ID.
    /// </summary>
    public string DeviceId => _deviceId;

    /// <summary>
    /// Get all available component IDs for this device.
    /// </summary>
    public Result<TY_COMPONENT_ID> GetComponentIds()
    {
        ThrowIfDisposed();

        var status = TYApi.TYGetComponentIDs(_handle, out var ids);
        return status == TY_STATUS.OK
            ? Result<TY_COMPONENT_ID>.Ok(ids)
            : Result<TY_COMPONENT_ID>.Fail($"阶段=components.available status={FormatStatus(status)}");
    }

    /// <summary>
    /// Get currently enabled component IDs.
    /// </summary>
    public Result<TY_COMPONENT_ID> GetEnabledComponents()
    {
        ThrowIfDisposed();

        var status = TYApi.TYGetEnabledComponents(_handle, out var ids);
        return status == TY_STATUS.OK
            ? Result<TY_COMPONENT_ID>.Ok(ids)
            : Result<TY_COMPONENT_ID>.Fail($"阶段=components.enabled status={FormatStatus(status)}");
    }

    /// <summary>
    /// Reads the depth scale unit reported by the camera.
    /// </summary>
    /// <returns>The scale in the camera's depth unit, or an SDK error.</returns>
    public Result<float> GetDepthScaleUnit()
    {
        ThrowIfDisposed();

        var status = TYApi.TYGetFloat(
            _handle,
            TY_COMPONENT_ID.DEPTH_CAM,
            TY_FEATURE_ID.FLOAT_SCALE_UNIT,
            out var scaleUnit);
        return status == TY_STATUS.OK && scaleUnit > 0f
            ? Result<float>.Ok(scaleUnit)
            : Result<float>.Fail($"阶段=depth.scale_unit status={FormatStatus(status)} value={scaleUnit}");
    }

    /// <summary>
    /// Selects the first valid depth image mode reported by the SDK.
    /// </summary>
    /// <returns>A successful result when a depth image mode is selected.</returns>
    public Result SelectDefaultDepthImageMode()
    {
        ThrowIfDisposed();

        var countStatus = TYApi.TYGetEnumEntryCount(
            _handle,
            TY_COMPONENT_ID.DEPTH_CAM,
            TY_FEATURE_ID.ENUM_IMAGE_MODE,
            out var entryCount);
        if (countStatus != TY_STATUS.OK)
            return Result.Fail($"阶段=image_mode.count status={FormatStatus(countStatus)}");
        if (entryCount == 0)
            return Result.Fail("阶段=image_mode.count status=OK (no valid depth image modes)");

        var entries = new TY_ENUM_ENTRY[checked((int)entryCount)];
        for (var i = 0; i < entries.Length; i++)
            entries[i].reserved = new uint[3];

        var infoStatus = TYApi.TYGetEnumEntryInfo(
            _handle,
            TY_COMPONENT_ID.DEPTH_CAM,
            TY_FEATURE_ID.ENUM_IMAGE_MODE,
            entries,
            entryCount,
            out var filledEntryCount);
        if (infoStatus != TY_STATUS.OK)
            return Result.Fail($"阶段=image_mode.entries status={FormatStatus(infoStatus)}");

        var validEntry = entries
            .Take((int)Math.Min(filledEntryCount, entryCount))
            .FirstOrDefault(static entry => entry.value != 0);
        if (validEntry.value == 0)
            return Result.Fail("阶段=image_mode.select status=OK (no valid depth image mode)");

        var setStatus = TYApi.TYSetEnum(
            _handle,
            TY_COMPONENT_ID.DEPTH_CAM,
            TY_FEATURE_ID.ENUM_IMAGE_MODE,
            validEntry.value);
        return setStatus == TY_STATUS.OK
            ? Result.Ok()
            : Result.Fail($"阶段=image_mode.select status={FormatStatus(setStatus)}");
    }

    /// <summary>
    /// Configures the device for free-running capture instead of hardware triggering.
    /// </summary>
    public Result SetFreeRunMode()
    {
        ThrowIfDisposed();

        var hasFeatureStatus = TYApi.TYHasFeature(
            _handle,
            TY_COMPONENT_ID.DEVICE,
            TY_FEATURE_ID.STRUCT_TRIGGER_PARAM_EX,
            out var hasExtendedTrigger);
        if (hasFeatureStatus == TY_STATUS.INVALID_FEATURE || hasFeatureStatus == TY_STATUS.INVALID_COMPONENT)
            return Result.Ok();
        if (hasFeatureStatus != TY_STATUS.OK)
            return Result.Fail($"阶段=trigger.has_feature status={FormatStatus(hasFeatureStatus)}");
        if (!hasExtendedTrigger)
            return Result.Ok();

        var trigger = new TY_TRIGGER_PARAM_EX
        {
            mode = TY_TRIGGER_MODE.OFF,
            reserved = new int[32]
        };
        var size = (uint)Marshal.SizeOf<TY_TRIGGER_PARAM_EX>();
        var pointer = Marshal.AllocHGlobal((int)size);
        try
        {
            Marshal.StructureToPtr(trigger, pointer, false);
            var status = TYApi.TYSetStruct(
                _handle,
                TY_COMPONENT_ID.DEVICE,
                TY_FEATURE_ID.STRUCT_TRIGGER_PARAM_EX,
                pointer,
                size);
            return status == TY_STATUS.OK
                ? Result.Ok()
                : Result.Fail($"阶段=trigger.set_free_run status={FormatStatus(status)}");
        }
        finally
        {
            Marshal.FreeHGlobal(pointer);
        }
    }

    /// <summary>
    /// Enable a component by ID.
    /// </summary>
    public Result EnableComponent(TY_COMPONENT_ID componentId)
    {
        ThrowIfDisposed();

        if (_capturing)
            return Result.Fail("Cannot enable components while capturing.");

        var status = TYApi.TYEnableComponents(_handle, componentId);
        return status == TY_STATUS.OK
            ? Result.Ok()
            : Result.Fail($"阶段=components.enable component={componentId} status={FormatStatus(status)}");
    }

    /// <summary>
    /// Disable a component by ID.
    /// </summary>
    public Result DisableComponent(TY_COMPONENT_ID componentId)
    {
        ThrowIfDisposed();

        if (_capturing)
            return Result.Fail("Cannot disable components while capturing.");

        var status = TYApi.TYDisableComponents(_handle, componentId);
        return status == TY_STATUS.OK
            ? Result.Ok()
            : Result.Fail($"阶段=components.disable component={componentId} status={FormatStatus(status)}");
    }

    /// <summary>
    /// Set exposure time in microseconds.
    /// </summary>
    public Result SetExposure(int exposureUs, TY_COMPONENT_ID component = TY_COMPONENT_ID.DEPTH_CAM)
    {
        ThrowIfDisposed();

        // Try float exposure first (TY_FLOAT_EXPOSURE_TIME_US)
        var status = TYApi.TYSetFloat(_handle, component, TY_FEATURE_ID.FLOAT_EXPOSURE_TIME_US, exposureUs);
        if (status == TY_STATUS.OK)
            return Result.Ok();

        // Fallback to integer exposure (TY_INT_EXPOSURE_TIME)
        status = TYApi.TYSetInt(_handle, component, TY_FEATURE_ID.INT_EXPOSURE_TIME, exposureUs);
        return status == TY_STATUS.OK
            ? Result.Ok()
            : Result.Fail($"阶段=exposure.set status={FormatStatus(status)}");
    }

    /// <summary>
    /// Set gain value.
    /// </summary>
    public Result SetGain(int gain, TY_COMPONENT_ID component = TY_COMPONENT_ID.DEPTH_CAM)
    {
        ThrowIfDisposed();

        var status = TYApi.TYSetInt(_handle, component, TY_FEATURE_ID.INT_GAIN, gain);
        return status == TY_STATUS.OK
            ? Result.Ok()
            : Result.Fail($"阶段=gain.set status={FormatStatus(status)}");
    }

    /// <summary>
    /// Enable or disable auto exposure.
    /// </summary>
    public Result SetAutoExposure(bool enable, TY_COMPONENT_ID component = TY_COMPONENT_ID.DEPTH_CAM)
    {
        ThrowIfDisposed();

        var status = TYApi.TYSetBool(_handle, component, TY_FEATURE_ID.BOOL_AUTO_EXPOSURE, enable);
        return status == TY_STATUS.OK
            ? Result.Ok()
            : Result.Fail($"阶段=auto_exposure.set status={FormatStatus(status)}");
    }

    /// <summary>
    /// Get the required frame buffer size for current configuration.
    /// </summary>
    public Result<uint> GetFrameBufferSize()
    {
        ThrowIfDisposed();

        var status = TYApi.TYGetFrameBufferSize(_handle, out var size);
        return status == TY_STATUS.OK
            ? Result<uint>.Ok(size)
            : Result<uint>.Fail($"阶段=buffer.size status={FormatStatus(status)}");
    }

    /// <summary>
    /// Start capturing frames.
    /// </summary>
    public Result StartCapture()
    {
        ThrowIfDisposed();

        if (_capturing)
            return Result.Ok();

        // Get buffer size and allocate buffers
        var bufferSizeResult = GetFrameBufferSize();
        if (!bufferSizeResult.IsSuccess)
            return Result.Fail($"Failed to get frame buffer size: {bufferSizeResult.Error}");

        var bufferSize = bufferSizeResult.Value!;
        if (bufferSize == 0)
            return Result.Fail("阶段=buffer.size status=OK (zero buffer size)");

        // Allocate and enqueue buffers (at least 3 for smooth capture)
        for (int i = 0; i < 3; i++)
        {
            var buffer = Marshal.AllocHGlobal((int)bufferSize);
            _buffers.Add(buffer);

            var status = TYApi.TYEnqueueBuffer(_handle, buffer, bufferSize);
            if (status != TY_STATUS.OK)
            {
                // Cleanup allocated buffers on failure
                foreach (var buf in _buffers)
                    Marshal.FreeHGlobal(buf);
                _buffers.Clear();
                return Result.Fail($"阶段=buffer.enqueue index={i} status={FormatStatus(status)}");
            }
        }

        var startStatus = TYApi.TYStartCapture(_handle);
        if (startStatus != TY_STATUS.OK)
        {
            // Cleanup on failure
            TYApi.TYClearBufferQueue(_handle);
            foreach (var buf in _buffers)
                Marshal.FreeHGlobal(buf);
            _buffers.Clear();
            return Result.Fail($"阶段=capture.start status={FormatStatus(startStatus)}");
        }

        _capturing = true;
        ComponentConfigurationSummary = $"{ComponentConfigurationSummary}, StartCapture=OK";
        return Result.Ok();
    }

    /// <summary>
    /// Stop capturing frames.
    /// </summary>
    public Result StopCapture()
    {
        ThrowIfDisposed();

        if (!_capturing)
            return Result.Ok();

        var status = TYApi.TYStopCapture(_handle);
        _capturing = false;

        // Clear buffer queue and free buffers
        TYApi.TYClearBufferQueue(_handle);
        foreach (var buffer in _buffers)
            Marshal.FreeHGlobal(buffer);
        _buffers.Clear();

        return status == TY_STATUS.OK
            ? Result.Ok()
            : Result.Fail($"Failed to stop capture: {TYApi.GetErrorString(status)}");
    }

    /// <summary>
    /// Fetch a frame from the device.
    /// </summary>
    /// <param name="timeoutMs">Timeout in milliseconds. -1 for infinite wait.</param>
    /// <returns>The captured frame data or error.</returns>
    public Result<PercipioFrame> FetchFrame(int timeoutMs = 3000)
    {
        ThrowIfDisposed();

        if (!_capturing)
            return Result<PercipioFrame>.Fail("Device is not capturing. Call StartCapture() first.");

        var status = TYApi.TYFetchFrame(_handle, out var frameData, timeoutMs);
        if (status != TY_STATUS.OK)
        {
            return status == TY_STATUS.TIMEOUT
                ? Result<PercipioFrame>.Fail($"阶段=frame.fetch status={FormatStatus(status)} timeout")
                : Result<PercipioFrame>.Fail($"阶段=frame.fetch status={FormatStatus(status)}");
        }

        return Result<PercipioFrame>.Ok(new PercipioFrame(
            frameData,
            frameData.userBuffer == IntPtr.Zero
                ? null
                : () =>
                {
                    var enqueueStatus = TYApi.TYEnqueueBuffer(
                        _handle,
                        frameData.userBuffer,
                        (uint)frameData.bufferSize);
                    return enqueueStatus == TY_STATUS.OK
                        ? Result.Ok()
                        : Result.Fail($"阶段=buffer.enqueue status={FormatStatus(enqueueStatus)}");
                }));
    }

    /// <summary>
    /// Get the camera calibration information for a specific component.
    /// </summary>
    /// <param name="component">The component to get calibration for (e.g., TY_COMPONENT_ID.DEPTH_CAM).</param>
    /// <returns>The calibration information or error.</returns>
    public Result<TY_CAMERA_CALIB_INFO> GetCalibrationInfo(TY_COMPONENT_ID component)
    {
        ThrowIfDisposed();

        // Allocate unmanaged memory for the struct
        var structSize = Marshal.SizeOf(typeof(TY_CAMERA_CALIB_INFO));
        var ptr = Marshal.AllocHGlobal(structSize);

        try
        {
            var status = TYApi.TYGetStruct(
                _handle,
                component,
                TY_FEATURE_ID.STRUCT_CAM_CALIB_DATA,
                ptr,
                (uint)structSize);

            if (status != TY_STATUS.OK)
            {
                return Result<TY_CAMERA_CALIB_INFO>.Fail(
                    $"阶段=calibration.read status={FormatStatus(status)}");
            }

            var calibInfo = Marshal.PtrToStructure<TY_CAMERA_CALIB_INFO>(ptr);
            return Result<TY_CAMERA_CALIB_INFO>.Ok(calibInfo);
        }
        finally
        {
            Marshal.FreeHGlobal(ptr);
        }
    }

    private static string FormatStatus(TY_STATUS status) =>
        $"{status} ({(int)status}): {TYApi.GetErrorString(status)}";

    private void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
    }

    public void Dispose()
    {
        if (_disposed) return;

        if (_capturing)
            StopCapture();

        _handle?.Dispose();
        _disposed = true;
    }

    public override string ToString() => $"PercipioDevice: {DeviceId}";
}
