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
    /// Enable point cloud output from depth image.
    /// </summary>
    [NodeParameter(DisplayName = "启用点云", Description = "启用点云输出")]
    public bool EnablePointCloud { get; set; } = true;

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
        new PortDescriptor("IRImage", typeof(Mat), PortDirection.Output),
        new PortDescriptor("PointCloud", typeof(PointCloud), PortDirection.Output)
    ];

    #endregion

    #region Device Management

    private PercipioInterface? _interface;
    private PercipioDevice? _device;
    private TY_CAMERA_CALIB_INFO? _depthCalibInfo;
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

        // Get calibration info for point cloud generation
        if (EnableDepth && EnablePointCloud)
        {
            var calibResult = _device.GetCalibrationInfo(TY_COMPONENT_ID.DEPTH_CAM);
            if (calibResult.IsSuccess)
            {
                _depthCalibInfo = calibResult.Value;
            }
            else
            {
                // Log warning but continue - point cloud will be disabled
                _depthCalibInfo = null;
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
        _depthCalibInfo = null;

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

        try
        {
            return context.GetInput<bool>("Trigger");
        }
        catch (InvalidOperationException)
        {
            // The execution context uses InvalidOperationException for an unconnected input.
            return true;
        }
        catch (KeyNotFoundException)
        {
            // Preserve compatibility with contexts that report missing inputs this way.
            return true;
        }
    }

    public override async Task ExecuteAsync(INodeExecutionContext context, CancellationToken cancellationToken)
    {
        // Check for trigger input (optional - if not connected, always capture)
        if (!ShouldCapture(context))
            return;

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

        // Output point cloud
        if (EnablePointCloud && EnableDepth && _depthCalibInfo.HasValue)
        {
            var pointCloud = GeneratePointCloud(frame, _depthCalibInfo.Value);
            if (pointCloud != null)
            {
                context.SetOutput("PointCloud", pointCloud);
            }
            else
            {
                context.LogWarning("Point cloud generation failed.");
            }
        }

        context.LogInfo($"Frame captured: {frame.ImageCount} images, timestamp={frame.Timestamp}");
        
        // Dispose the frame when done
        frame.Dispose();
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
        Disconnect();
        _disposed = true;
    }

    #endregion
}
