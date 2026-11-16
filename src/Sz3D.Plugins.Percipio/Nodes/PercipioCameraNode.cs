using System.Runtime.InteropServices;
using OpenCvSharp;
using Sz3D.Core.Infrastructure;
using Sz3D.Core.Infrastructure.Common;
using Sz3D.Core.Infrastructure.Contracts;
using Sz3D.Core.Infrastructure.Models;
using Sz3D.Plugins.Percipio.Native;

namespace Sz3D.Plugins.Percipio.Nodes;

/// <summary>
/// Percipio 3D camera acquisition node.
/// Supports depth, color, and IR image capture from Percipio GM461-E1 and similar cameras.
/// </summary>
[NodeType(Category = "Cameras", Name = "Percipio Camera",
    Description = "图漾 3D 相机采集节点")]
public sealed class PercipioCameraNode : NodeBase, IDisposable
{
    #region Parameters

    /// <summary>
    /// Device IP address for direct connection (optional).
    /// If empty, the first available device will be used.
    /// </summary>
    [NodeParameter(DisplayName = "设备 IP", Description = "直接连接的设备 IP 地址（可选）")]
    public string DeviceIP { get; set; } = string.Empty;

    /// <summary>
    /// Enable depth image capture.
    /// </summary>
    [NodeParameter(DisplayName = "启用深度", Description = "启用深度图像采集")]
    public bool EnableDepth { get; set; } = true;

    /// <summary>
    /// Enable color image capture.
    /// </summary>
    [NodeParameter(DisplayName = "启用彩色", Description = "启用彩色图像采集")]
    public bool EnableColor { get; set; } = true;

    /// <summary>
    /// Enable IR image capture.
    /// </summary>
    [NodeParameter(DisplayName = "启用红外", Description = "启用红外图像采集")]
    public bool EnableIR { get; set; } = false;

    /// <summary>
    /// Frame capture timeout in milliseconds.
    /// </summary>
    [NodeParameter(DisplayName = "超时时间", Description = "帧捕获超时时间（毫秒）", Unit = "ms", Minimum = 100, Maximum = 30000)]
    public int TimeoutMs { get; set; } = 3000;

    /// <summary>
    /// Exposure time in microseconds.
    /// </summary>
    [NodeParameter(DisplayName = "曝光时间", Description = "曝光时间（微秒）", Unit = "μs", Minimum = 100, Maximum = 100000)]
    public int ExposureTime { get; set; } = 5000;

    /// <summary>
    /// Sensor gain value.
    /// </summary>
    [NodeParameter(DisplayName = "增益", Description = "传感器增益值", Minimum = 0, Maximum = 100)]
    public int Gain { get; set; } = 1;

    #endregion

    #region Port Definitions

    private static readonly PortDescriptor _triggerPort = new("Trigger", typeof(bool), PortDirection.Input);

    public override IReadOnlyList<PortDescriptor> InputPorts => [_triggerPort];

    public override IReadOnlyList<PortDescriptor> OutputPorts =>
    [
        new PortDescriptor("DepthImage", typeof(Mat), PortDirection.Output),
        new PortDescriptor("ColorImage", typeof(Mat), PortDirection.Output),
        new PortDescriptor("IRImage", typeof(Mat), PortDirection.Output)
    ];

    #endregion

    #region Device Management

    private PercipioInterface? _interface;
    private PercipioDevice? _device;
    private TY_CAMERA_CALIB_INFO? _depthCalibInfo;
    private string? _calibrationError;
    private bool _calibrationWarningLogged;
    private bool _connectionEstablished;
    private readonly object _continuousCaptureGate = new();
    private CancellationTokenSource? _continuousCaptureCts;
    private Task? _continuousCaptureTask;
    private bool _disposed;

    private const int ContinuousRetryDelayMs = 100;

    // Test seams keep runtime-path tests independent of the native SDK and hardware.
    internal Func<Result>? ConnectOverride { get; set; }
    internal Func<int, CancellationToken, Task<Result<PercipioFrame>>>? FetchFrameOverride { get; set; }
    internal TY_CAMERA_CALIB_INFO? CalibrationInfoOverride { get; set; }
    internal static Func<TY_CAMERA_CALIB_INFO, int, int, IntPtr, PointCloud?>? PointCloudMapperOverride { get; set; }
    internal Task? ContinuousCaptureTask => _continuousCaptureTask;

    /// <summary>
    /// Gets whether the device is currently connected and capturing.
    /// </summary>
    public bool IsConnected => _device != null;

    /// <summary>
    /// Initialize connection to the camera.
    /// </summary>
    public Result Connect()
    {
        if (_device != null || _connectionEstablished)
            return Result.Ok();

        if (ConnectOverride is not null)
        {
            var overrideResult = ConnectOverride();
            if (overrideResult.IsSuccess)
            {
                _depthCalibInfo = CalibrationInfoOverride;
                _calibrationError = null;
                _connectionEstablished = true;
            }

            return overrideResult;
        }

        // Initialize SDK
        var initResult = PercipioSDK.Initialize();
        if (!initResult.IsSuccess)
            return initResult;

        // Get interfaces
        var interfacesResult = PercipioSDK.GetInterfaces();
        if (!interfacesResult.IsSuccess)
            return Result.Fail($"Failed to get interfaces: {interfacesResult.Error}");

        var interfaces = interfacesResult.Value;
        if (interfaces == null || interfaces.Count == 0)
            return Result.Fail("No network interfaces found. Please check network connection.");

        // Find a network interface (Ethernet or WiFi)
        PercipioInterfaceInfo? networkInterface = null;
        foreach (var iface in interfaces)
        {
            if (iface.IsNetwork)
            {
                networkInterface = iface;
                break;
            }
        }

        if (networkInterface == null)
            return Result.Fail("No network interface available. Please connect to a network.");

        // Open interface
        var openIfaceResult = PercipioSDK.OpenInterface(networkInterface.Id);
        if (!openIfaceResult.IsSuccess)
            return Result.Fail($"Failed to open interface: {openIfaceResult.Error}");

        _interface = openIfaceResult.Value;

        // Open device - either by IP or by discovery
        Result<PercipioDevice> deviceResult;

        if (!string.IsNullOrWhiteSpace(DeviceIP))
        {
            deviceResult = PercipioSDK.OpenDeviceWithIP(_interface!, DeviceIP);
        }
        else
        {
            // Discover devices
            var devicesResult = PercipioSDK.GetDevices(_interface!);
            if (!devicesResult.IsSuccess)
                return Result.Fail($"Failed to discover devices: {devicesResult.Error}");

            var devices = devicesResult.Value;
            if (devices == null || devices.Count == 0)
                return Result.Fail("No Percipio devices found. Please check camera connection.");

            deviceResult = PercipioSDK.OpenDevice(_interface!, devices[0].Id);
        }

        if (!deviceResult.IsSuccess)
            return Result.Fail($"Failed to open device: {deviceResult.Error}");

        _device = deviceResult.Value;
        _connectionEstablished = true;

        // Configure enabled components
        var availableComponentsResult = _device!.GetComponentIds();
        if (!availableComponentsResult.IsSuccess)
            return Result.Fail($"Failed to get components: {availableComponentsResult.Error}");

        var availableComponents = availableComponentsResult.Value;
        var componentsToEnable = TY_COMPONENT_ID.DEVICE;

        if (EnableDepth && availableComponents.HasFlag(TY_COMPONENT_ID.DEPTH_CAM))
            componentsToEnable |= TY_COMPONENT_ID.DEPTH_CAM;

        if (EnableColor && availableComponents.HasFlag(TY_COMPONENT_ID.RGB_CAM_LEFT))
            componentsToEnable |= TY_COMPONENT_ID.RGB_CAM_LEFT;

        if (EnableIR && availableComponents.HasFlag(TY_COMPONENT_ID.IR_CAM_LEFT))
            componentsToEnable |= TY_COMPONENT_ID.IR_CAM_LEFT;

        var enableResult = _device.EnableComponent(componentsToEnable);
        if (!enableResult.IsSuccess)
            return Result.Fail($"Failed to enable components: {enableResult.Error}");

        // Set exposure and gain
        _device.SetExposure(ExposureTime);
        _device.SetGain(Gain);

        // Get calibration info for point cloud generation
        if (EnableDepth)
        {
            var calibResult = _device.GetCalibrationInfo(TY_COMPONENT_ID.DEPTH_CAM);
            if (calibResult.IsSuccess)
            {
                _depthCalibInfo = calibResult.Value;
                _calibrationError = null;
            }
            else
            {
                _depthCalibInfo = null;
                _calibrationError = calibResult.Error;
            }
        }

        // Start capture
        var startResult = _device.StartCapture();
        if (!startResult.IsSuccess)
            return Result.Fail($"Failed to start capture: {startResult.Error}");

        return Result.Ok();
    }

    /// <summary>
    /// Disconnect from the camera.
    /// </summary>
    public void Disconnect()
    {
        _device?.StopCapture();
        _device?.Dispose();
        _device = null;
        _connectionEstablished = false;
        _depthCalibInfo = null;
        _calibrationError = null;
        _calibrationWarningLogged = false;

        _interface?.Dispose();
        _interface = null;
    }

    #endregion

    #region Node Execution

    /// <summary>
    /// Determines whether the node should capture a frame for the current execution.
    /// A missing Trigger input means the port is not connected and enables continuous capture.
    /// </summary>
    /// <param name="context">The node execution context.</param>
    /// <returns><c>true</c> when capture should proceed; otherwise, <c>false</c>.</returns>
    internal static bool ShouldCapture(INodeExecutionContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return !TryReadTrigger(context, out var trigger) || trigger;
    }

    private static bool TryReadTrigger(INodeExecutionContext context, out bool trigger)
    {
        try
        {
            trigger = context.GetInput<bool>("Trigger");
            return true;
        }
        catch (InvalidOperationException)
        {
            trigger = true;
            return false;
        }
        catch (KeyNotFoundException)
        {
            trigger = true;
            return false;
        }
    }

    public override async Task ExecuteAsync(INodeExecutionContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        var triggerConnected = TryReadTrigger(context, out var trigger);
        if (!triggerConnected)
        {
            await StartContinuousCaptureAsync(context, cancellationToken).ConfigureAwait(false);
            return;
        }

        await StopContinuousCaptureAsync().ConfigureAwait(false);
        if (!trigger)
            return;

        await CaptureFrameAsync(context, publisher: null, cancellationToken).ConfigureAwait(false);
    }

    private async Task StartContinuousCaptureAsync(
        INodeExecutionContext context,
        CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
            return;

        Task? canceledTask = null;
        lock (_continuousCaptureGate)
        {
            if (_continuousCaptureTask is { IsCompleted: false })
            {
                if (_continuousCaptureCts?.IsCancellationRequested != true)
                    return;

                canceledTask = _continuousCaptureTask;
                _continuousCaptureCts.Cancel();
            }
        }

        if (canceledTask is not null)
            await canceledTask.ConfigureAwait(false);

        if (cancellationToken.IsCancellationRequested)
            return;

        lock (_continuousCaptureGate)
        {
            if (_continuousCaptureTask is { IsCompleted: false })
                return;

            _continuousCaptureCts?.Dispose();
            _continuousCaptureCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            var loopToken = _continuousCaptureCts.Token;
            _continuousCaptureTask = Task.Run(
                () => RunContinuousCaptureAsync(context, loopToken),
                loopToken);
        }
    }

    private async Task RunContinuousCaptureAsync(INodeExecutionContext context, CancellationToken cancellationToken)
    {
        var publisher = context.LivePointCloudSink as ILivePointCloudPublisher;
        publisher?.BeginExternalPointCloudStream();

        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                if (await CaptureFrameAsync(context, publisher, cancellationToken).ConfigureAwait(false))
                    continue;

                if (cancellationToken.IsCancellationRequested)
                    break;

                // Keep a live session alive across transient SDK/network failures. The next
                // iteration reconnects when connection setup failed and retries frame fetches
                // when an established device temporarily stops delivering frames.
                await Task.Delay(ContinuousRetryDelayMs, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Cancellation is the normal way to stop a live acquisition session.
        }
        finally
        {
            publisher?.EndExternalPointCloudStream();
            lock (_continuousCaptureGate)
            {
                _continuousCaptureCts?.Dispose();
                _continuousCaptureCts = null;
                _continuousCaptureTask = null;
            }
        }
    }

    private async Task<bool> CaptureFrameAsync(
        INodeExecutionContext context,
        ILivePointCloudPublisher? publisher,
        CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
            return false;

        if (_device == null && !_connectionEstablished)
        {
            var connectResult = Connect();
            if (!connectResult.IsSuccess)
            {
                context.LogError($"Failed to connect to camera: {connectResult.Error}");
                return false;
            }
        }

        var frameResult = FetchFrameOverride is not null
            ? await FetchFrameOverride(TimeoutMs, cancellationToken).ConfigureAwait(false)
            : await FetchFrameWithCancellationAsync(_device!, TimeoutMs, cancellationToken).ConfigureAwait(false);

        if (cancellationToken.IsCancellationRequested)
            return false;

        if (!frameResult.IsSuccess)
        {
            context.LogError($"Failed to capture frame: {frameResult.Error}");
            return false;
        }

        var frame = frameResult.Value;
        if (frame == null)
        {
            context.LogError("Frame capture returned null.");
            return false;
        }

        try
        {
            if (EnableDepth)
            {
                var depthImage = frame.GetDepthImage();
                if (depthImage != null)
                    context.SetOutput("DepthImage", depthImage);
                else
                    context.LogWarning("Depth image not available in this frame.");
            }

            if (EnableColor)
            {
                var colorImage = frame.GetColorImage();
                if (colorImage != null)
                    context.SetOutput("ColorImage", colorImage);
                else
                    context.LogWarning("Color image not available in this frame.");
            }

            if (EnableIR)
            {
                var irImage = frame.GetIRImage();
                if (irImage != null)
                    context.SetOutput("IRImage", irImage);
                else
                    context.LogWarning("IR image not available in this frame.");
            }

            if (publisher is not null && EnableDepth && _depthCalibInfo.HasValue)
            {
                var pointCloud = GeneratePointCloud(frame, _depthCalibInfo.Value);
                if (pointCloud is not null)
                    publisher.PublishExternalPointCloud(pointCloud);
                else
                    context.LogWarning("Point cloud generation failed.");
            }
            else if (_calibrationError is not null && !_calibrationWarningLogged)
            {
                context.LogWarning($"Point cloud disabled because calibration failed: {_calibrationError}");
                _calibrationWarningLogged = true;
            }

            context.LogInfo($"Frame captured: {frame.ImageCount} images, timestamp={frame.Timestamp}");
            return true;
        }
        finally
        {
            frame.Dispose();
        }
    }

    private async Task StopContinuousCaptureAsync()
    {
        Task? task;
        lock (_continuousCaptureGate)
        {
            task = _continuousCaptureTask;
            _continuousCaptureCts?.Cancel();
        }

        if (task is not null)
        {
            try
            {
                await task.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Cancellation is expected during shutdown.
            }
        }
    }

    /// <summary>
    /// Generate a point cloud from the depth frame using camera calibration data.
    /// </summary>
    /// <param name="frame">The captured frame containing depth data.</param>
    /// <param name="calibInfo">The camera calibration information.</param>
    /// <returns>The generated point cloud, or null if generation failed.</returns>
    private static PointCloud? GeneratePointCloud(PercipioFrame frame, TY_CAMERA_CALIB_INFO calibInfo)
    {
        // Get depth image dimensions
        var depthImage = frame.GetDepthImage();
        if (depthImage == null)
            return null;

        var width = depthImage.Width;
        var height = depthImage.Height;
        var totalPoints = width * height;

        // Get depth data as raw buffer
        var depthData = frame.GetDepthBuffer();
        if (depthData == null)
        {
            depthImage.Dispose();
            return null;
        }

        var mapper = PointCloudMapperOverride;
        if (mapper is not null)
        {
            try
            {
                return mapper(calibInfo, width, height, depthData.Value);
            }
            finally
            {
                depthImage.Dispose();
            }
        }

        // Allocate output buffer for 3D points
        var pointSize = Marshal.SizeOf(typeof(TY_VECT_3F));
        var pointsBuffer = Marshal.AllocHGlobal(totalPoints * pointSize);

        try
        {
            // Use scale_unit = 0.001f to convert from mm to meters
            const float scaleUnit = 0.001f;

            var status = TYApi.TYMapDepthImageToPoint3d(
                ref calibInfo,
                width,
                height,
                depthData.Value,
                pointsBuffer,
                scaleUnit);

            if (status != TY_STATUS.OK)
            {
                return null;
            }

            // Convert TY_VECT_3F array to PointCloud (SOA layout)
            var xArray = new float[totalPoints];
            var yArray = new float[totalPoints];
            var zArray = new float[totalPoints];

            // Read the points and convert to SOA layout
            var offset = 0;
            for (var i = 0; i < totalPoints; i++)
            {
                var point = Marshal.PtrToStructure<TY_VECT_3F>(pointsBuffer + offset);
                xArray[i] = point.x;
                yArray[i] = point.y;
                zArray[i] = point.z;
                offset += pointSize;
            }

            return new PointCloud
            {
                X = xArray,
                Y = yArray,
                Z = zArray
            };
        }
        finally
        {
            Marshal.FreeHGlobal(pointsBuffer);
            depthImage.Dispose();
        }
    }
    
    /// <summary>
    /// Fetches a frame from the device with cancellation support.
    /// Uses shorter polling intervals to allow cancellation between attempts.
    /// </summary>
    private static async Task<Result<PercipioFrame>> FetchFrameWithCancellationAsync(
        PercipioDevice device, 
        int totalTimeoutMs, 
        CancellationToken cancellationToken)
    {
        // Use 200ms polling interval for responsive cancellation
        const int pollIntervalMs = 200;
        var remainingTimeout = totalTimeoutMs;
        
        while (remainingTimeout > 0 && !cancellationToken.IsCancellationRequested)
        {
            var attemptTimeout = Math.Min(pollIntervalMs, remainingTimeout);
            var frameResult = device.FetchFrame(attemptTimeout);
            
            if (frameResult.IsSuccess)
            {
                return frameResult;
            }
            
            // Only timeout error allows retry
            if (!frameResult.Error.Contains("timeout", StringComparison.OrdinalIgnoreCase))
            {
                return frameResult;
            }
            
            remainingTimeout -= attemptTimeout;
            
            // Yield to allow cancellation check
            if (!cancellationToken.IsCancellationRequested)
            {
                await Task.Delay(1, cancellationToken).ConfigureAwait(false);
            }
        }
        
        if (cancellationToken.IsCancellationRequested)
        {
            return Result<PercipioFrame>.Fail("Operation cancelled");
        }
        
        return Result<PercipioFrame>.Fail("Frame capture timeout");
    }

    #endregion

    #region Cleanup

    public void Dispose()
    {
        if (_disposed) return;
        StopContinuousCaptureAsync().GetAwaiter().GetResult();
        Disconnect();
        _disposed = true;
    }

    #endregion
}
