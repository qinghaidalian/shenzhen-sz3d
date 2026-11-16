using OpenCvSharp;
using Sz3D.Core.Infrastructure;
using Sz3D.Core.Infrastructure.Common;
using Sz3D.Core.Infrastructure.Contracts;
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
    private bool _disposed;

    /// <summary>
    /// Gets whether the device is currently connected and capturing.
    /// </summary>
    public bool IsConnected => _device != null;

    /// <summary>
    /// Initialize connection to the camera.
    /// </summary>
    public Result Connect()
    {
        if (_device != null)
            return Result.Ok();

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

        _interface?.Dispose();
        _interface = null;
    }

    #endregion

    #region Node Execution

    public override async Task ExecuteAsync(INodeExecutionContext context, CancellationToken cancellationToken)
    {
        // Check for trigger input (optional - if not connected, always capture)
        try
        {
            var trigger = context.GetInput<bool>("Trigger");
            if (!trigger)
            {
                // No trigger, skip capture
                return;
            }
        }
        catch (KeyNotFoundException)
        {
            // Trigger not connected, proceed with capture
        }

        // Ensure connected
        if (_device == null)
        {
            var connectResult = Connect();
            if (!connectResult.IsSuccess)
            {
                context.LogError($"Failed to connect to camera: {connectResult.Error}");
                return;
            }
        }

        // Capture frame with cancellation support
        // Use a shorter timeout in a loop to check for cancellation
        var frameResult = await FetchFrameWithCancellationAsync(_device!, TimeoutMs, cancellationToken);
        
        if (cancellationToken.IsCancellationRequested)
        {
            context.LogWarning("Frame capture cancelled.");
            return;
        }
        
        if (!frameResult.IsSuccess)
        {
            context.LogError($"Failed to capture frame: {frameResult.Error}");
            return;
        }

        var frame = frameResult.Value;
        if (frame == null)
        {
            context.LogError("Frame capture returned null.");
            return;
        }

        // Output depth image
        if (EnableDepth)
        {
            var depthImage = frame.GetDepthImage();
            if (depthImage != null)
            {
                context.SetOutput("DepthImage", depthImage);
            }
            else
            {
                context.LogWarning("Depth image not available in this frame.");
            }
        }

        // Output color image
        if (EnableColor)
        {
            var colorImage = frame.GetColorImage();
            if (colorImage != null)
            {
                context.SetOutput("ColorImage", colorImage);
            }
            else
            {
                context.LogWarning("Color image not available in this frame.");
            }
        }

        // Output IR image
        if (EnableIR)
        {
            var irImage = frame.GetIRImage();
            if (irImage != null)
            {
                context.SetOutput("IRImage", irImage);
            }
            else
            {
                context.LogWarning("IR image not available in this frame.");
            }
        }

        context.LogInfo($"Frame captured: {frame.ImageCount} images, timestamp={frame.Timestamp}");
        
        // Dispose the frame when done
        frame.Dispose();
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
        Disconnect();
        _disposed = true;
    }

    #endregion
}
