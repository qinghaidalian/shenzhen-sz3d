using System.Net;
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
public sealed class PercipioCameraNode : NodeBase, IDisposable, IExecutionSessionController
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
    private float _depthScaleUnit = 0.001f;
    private string? _scaleUnitError;
    private string? _selectedInterfaceIp;
    private long _capturedFrameCount;
    private bool _colorFramePublished;
    private bool _colorWarningLogged;
    private readonly object _continuousCaptureGate = new();
    private CancellationTokenSource? _continuousCaptureCts;
    private Task? _continuousCaptureTask;
    private bool _disposed;
    private readonly List<string> _connectionWarnings = [];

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

        try
        {
            _connectionWarnings.Clear();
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

            var initResult = PercipioSDK.Initialize();
            if (!initResult.IsSuccess)
                return FailConnection(initResult.Error);

            var interfacesResult = PercipioSDK.GetInterfaces();
            if (!interfacesResult.IsSuccess)
                return FailConnection($"Failed to get interfaces: {interfacesResult.Error}");

            var interfaces = interfacesResult.Value;
            if (interfaces is null || interfaces.Count == 0)
                return FailConnection("No network interfaces found. Please check network connection.");

            var networkInterface = SelectNetworkInterface(interfaces);
            if (networkInterface is null)
                return FailConnection("No network interface available. Please connect to a network.");

            _selectedInterfaceIp = networkInterface.IpAddress;
            var openIfaceResult = PercipioSDK.OpenInterface(networkInterface.Id);
            if (!openIfaceResult.IsSuccess)
                return FailConnection($"Failed to open interface: {openIfaceResult.Error}");

            _interface = openIfaceResult.Value;

            Result<PercipioDevice> deviceResult;
            if (!string.IsNullOrWhiteSpace(DeviceIP))
            {
                deviceResult = PercipioSDK.OpenDeviceWithIP(_interface!, DeviceIP);
            }
            else
            {
                var devicesResult = PercipioSDK.GetDevices(_interface!);
                if (!devicesResult.IsSuccess)
                    return FailConnection($"Failed to discover devices: {devicesResult.Error}");

                var devices = devicesResult.Value;
                if (devices is null || devices.Count == 0)
                    return FailConnection("No Percipio devices found. Please check camera connection.");

                deviceResult = PercipioSDK.OpenDevice(_interface!, devices[0].Id);
            }

            if (!deviceResult.IsSuccess)
                return FailConnection($"Failed to open device: {deviceResult.Error}");

            _device = deviceResult.Value;
            if (_device is null)
                return FailConnection("Percipio SDK returned an empty device handle.");

            var availableComponentsResult = _device.GetComponentIds();
            if (!availableComponentsResult.IsSuccess)
                return FailConnection($"Failed to get components: {availableComponentsResult.Error}");

            var enabledComponentsResult = _device.GetEnabledComponents();
            if (!enabledComponentsResult.IsSuccess)
                return FailConnection($"Failed to get enabled components: {enabledComponentsResult.Error}");

            var enabledComponents = enabledComponentsResult.Value & ~TY_COMPONENT_ID.DEVICE;
            if (enabledComponents != 0)
            {
                var disableResult = _device.DisableComponent(enabledComponents);
                if (!disableResult.IsSuccess)
                    return FailConnection($"Failed to disable existing components: {disableResult.Error}");
            }

            var availableComponents = availableComponentsResult.Value;
            if (EnableDepth)
            {
                // GenICam SFNC cameras (e.g. GM461-E1) expose no v1 TY_ENUM_IMAGE_MODE entries and
                // stream depth in the device's default mode, so a failed selection is not fatal.
                var imageModeResult = _device.SelectDefaultDepthImageMode();
                if (!imageModeResult.IsSuccess)
                    _connectionWarnings.Add($"未设置深度图像模式，使用相机默认模式：{imageModeResult.Error}");
            }

            var componentsToEnable = (TY_COMPONENT_ID)0;
            if (EnableDepth && availableComponents.HasFlag(TY_COMPONENT_ID.DEPTH_CAM))
                componentsToEnable |= TY_COMPONENT_ID.DEPTH_CAM;
            if (EnableColor && availableComponents.HasFlag(TY_COMPONENT_ID.RGB_CAM_LEFT))
                componentsToEnable |= TY_COMPONENT_ID.RGB_CAM_LEFT;
            if (EnableIR && availableComponents.HasFlag(TY_COMPONENT_ID.IR_CAM_LEFT))
                componentsToEnable |= TY_COMPONENT_ID.IR_CAM_LEFT;
            _device.ComponentConfigurationSummary =
                $"available=0x{(uint)availableComponents:X8}, enabled_before=0x{(uint)enabledComponents:X8}, requested=0x{(uint)componentsToEnable:X8}";
            if (componentsToEnable == 0)
                return FailConnection("No enabled depth, color, or IR component is available on the camera.");

            var enableResult = _device.EnableComponent(componentsToEnable);
            if (!enableResult.IsSuccess)
                return FailConnection($"Failed to enable components: {enableResult.Error}");

            var triggerResult = _device.SetFreeRunMode();
            if (!triggerResult.IsSuccess)
                return FailConnection(triggerResult.Error);

            var exposureResult = _device.SetExposure(ExposureTime);
            if (!exposureResult.IsSuccess)
                _connectionWarnings.Add($"曝光设置失败：{exposureResult.Error}");
            var gainResult = _device.SetGain(Gain);
            if (!gainResult.IsSuccess)
                _connectionWarnings.Add($"增益设置失败：{gainResult.Error}");

            if (EnableDepth)
            {
                _scaleUnitError = null;
                var scaleResult = _device.GetDepthScaleUnit();
                if (scaleResult.IsSuccess)
                    _depthScaleUnit = scaleResult.Value;
                else
                    _scaleUnitError = scaleResult.Error;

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

            var startResult = _device.StartCapture();
            if (!startResult.IsSuccess)
                return FailConnection($"Failed to start capture: {startResult.Error}");

            _connectionEstablished = true;
            return Result.Ok();
        }
        catch (Exception ex)
        {
            return FailConnection($"Percipio SDK connection failed: {ex.Message}");
        }
    }

    private Result FailConnection(string error)
    {
        Disconnect();
        return Result.Fail(error);
    }

    private PercipioInterfaceInfo? SelectNetworkInterface(IReadOnlyList<PercipioInterfaceInfo> interfaces)
    {
        var networkInterfaces = interfaces.Where(static iface => iface.IsNetwork).ToList();
        if (networkInterfaces.Count == 0)
            return null;

        if (!IPAddress.TryParse(DeviceIP, out var deviceAddress))
            return networkInterfaces[0];

        return networkInterfaces.FirstOrDefault(iface =>
        {
            if (!IPAddress.TryParse(iface.IpAddress, out var interfaceAddress))
                return false;
            var deviceBytes = deviceAddress.GetAddressBytes();
            var interfaceBytes = interfaceAddress.GetAddressBytes();
            return deviceBytes.Length == 4 && interfaceBytes.Length == 4 &&
                   deviceBytes[0] == interfaceBytes[0] && deviceBytes[1] == interfaceBytes[1];
        }) ?? networkInterfaces[0];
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
        _selectedInterfaceIp = null;
        _depthScaleUnit = 0.001f;
        _scaleUnitError = null;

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

        await CaptureFrameAsync(context, publisher: null, cancellationToken, continuousCapture: false).ConfigureAwait(false);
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
            var sessionCts = new CancellationTokenSource();
            _continuousCaptureCts = sessionCts;
            Interlocked.Exchange(ref _capturedFrameCount, 0);
            _colorFramePublished = false;
            _colorWarningLogged = false;
            var publisher = context.LivePointCloudSink as ILivePointCloudPublisher;
            var streamStarted = false;
            try
            {
                // Register the external stream before scheduling the loop. ExecuteAsync may return
                // immediately, but the publisher must already accept the first background frame.
                publisher?.BeginExternalPointCloudStream();
                streamStarted = publisher is not null;
                context.LogInfo("Percipio 节点开始连续采集。");
                _continuousCaptureTask = Task.Run(
                    () => RunContinuousCaptureAsync(context, publisher, streamStarted, sessionCts.Token),
                    CancellationToken.None);
            }
            catch
            {
                _continuousCaptureCts = null;
                sessionCts.Dispose();
                if (streamStarted)
                    publisher!.EndExternalPointCloudStream();
                throw;
            }
        }
    }

    private async Task RunContinuousCaptureAsync(
        INodeExecutionContext context,
        ILivePointCloudPublisher? publisher,
        bool streamStarted,
        CancellationToken cancellationToken)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                try
                {
                    if (await CaptureFrameAsync(context, publisher, cancellationToken, continuousCapture: true).ConfigureAwait(false))
                        continue;
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    context.LogError($"Percipio 连续采集异常: {ex.Message}");
                    Disconnect();
                }

                if (cancellationToken.IsCancellationRequested)
                    break;

                await Task.Delay(ContinuousRetryDelayMs, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Cancellation is the normal way to stop a live acquisition session.
        }
        catch (Exception ex)
        {
            context.LogError($"Percipio 连续采集任务异常: {ex.Message}");
            Disconnect();
        }
        finally
        {
            try
            {
                if (streamStarted)
                    publisher!.EndExternalPointCloudStream();
            }
            catch (Exception ex)
            {
                context.LogError($"3D 点云流结束失败: {ex.Message}");
            }

            Disconnect();
            var endReason = cancellationToken.IsCancellationRequested ? "取消请求" : "采集任务退出";
            context.LogInfo($"Percipio 连续采集结束，原因={endReason}，共收到 {Interlocked.Read(ref _capturedFrameCount)} 帧。");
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
        CancellationToken cancellationToken,
        bool continuousCapture)
    {
        if (cancellationToken.IsCancellationRequested)
            return false;

        if (_device == null && !_connectionEstablished)
        {
            context.LogInfo($"正在连接 Percipio 相机，IP={DeviceIP ?? "未指定"}。");
            var connectResult = Connect();
            if (!connectResult.IsSuccess)
            {
                context.LogError($"Percipio 相机连接失败（接口/组件/触发/图像模式/采集阶段）: {connectResult.Error}");
                return false;
            }

            context.LogInfo($"Percipio 相机连接成功，接口 IP={_selectedInterfaceIp ?? "未知"}，设备 IP={DeviceIP ?? "自动发现"}。");
            if (_device?.ComponentConfigurationSummary is { Length: > 0 } componentSummary)
                context.LogInfo($"Percipio 组件配置：{componentSummary}，触发=连续模式，深度图像模式=SDK 默认有效模式。");
            foreach (var warning in _connectionWarnings)
                context.LogWarning($"Percipio 配置告警：{warning}");
            if (_scaleUnitError is not null)
                context.LogWarning($"未读取深度尺度，使用默认 0.001: {_scaleUnitError}");
        }

        Result<PercipioFrame> frameResult;
        try
        {
            frameResult = FetchFrameOverride is not null
                ? await FetchFrameOverride(TimeoutMs, cancellationToken).ConfigureAwait(false)
                : await FetchFrameWithCancellationAsync(_device!, TimeoutMs, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return false;
        }
        catch (Exception ex)
        {
            context.LogError($"Percipio 取帧调用异常: {ex.Message}");
            Disconnect();
            return false;
        }

        if (!frameResult.IsSuccess)
        {
            if (cancellationToken.IsCancellationRequested)
                return false;

            var fetchStage = frameResult.Error.Contains("timeout", StringComparison.OrdinalIgnoreCase)
                ? "FetchFrame 超时"
                : "FetchFrame 失败";
            context.LogError($"Percipio {fetchStage}（阶段=frame.fetch）: {frameResult.Error}");
            Disconnect();
            return false;
        }

        var frame = frameResult.Value;
        if (frame == null)
        {
            context.LogError("Percipio 取帧返回空帧。");
            Disconnect();
            return false;
        }

        if (cancellationToken.IsCancellationRequested)
        {
            frame.Dispose();
            return false;
        }

        try
        {
            // Continuous capture publishes point clouds directly to the live sink. Do not retain
            // cloned image Mats in the one-shot execution store, which has no per-frame owner.
            if (!continuousCapture)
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
            }

            if (publisher is not null && EnableDepth)
            {
                if (!_depthCalibInfo.HasValue)
                {
                    if (_calibrationError is not null && !_calibrationWarningLogged)
                    {
                        context.LogWarning($"Point cloud disabled because calibration failed: {_calibrationError}");
                        _calibrationWarningLogged = true;
                    }
                }
                else if (!frame.HasDepthImage)
                {
                    context.LogWarning($"Percipio 点云阶段：帧没有有效深度图，图像数={frame.ImageCount}。");
                }
                else
                {
                    var depthDimensions = frame.GetDepthDimensions();
                    var depthBuffer = frame.GetDepthBuffer();
                    context.LogInfo($"Percipio 点云输入：深度尺寸={depthDimensions?.Width}x{depthDimensions?.Height}，缓冲={(depthBuffer.HasValue ? "有效" : "空")}。");
                    var pointCloud = GeneratePointCloud(frame, _depthCalibInfo.Value);
                    if (pointCloud is not null)
                    {
                        publisher.PublishExternalPointCloud(pointCloud);
                        context.LogInfo($"Percipio 发布点云成功，点数={pointCloud.Count}。");
                    }
                    else
                        context.LogWarning("Percipio 点云阶段：深度映射失败或返回空点云。");
                }
            }
            else if (_calibrationError is not null && !_calibrationWarningLogged)
            {
                context.LogWarning($"Point cloud disabled because calibration failed: {_calibrationError}");
                _calibrationWarningLogged = true;
            }

            if (continuousCapture && EnableColor)
                PublishLiveColor(context, frame);

            Interlocked.Increment(ref _capturedFrameCount);
            var frameDepthDimensions = frame.GetDepthDimensions();
            context.LogInfo($"Percipio 收到帧，图像数={frame.ImageCount}，深度尺寸={frameDepthDimensions?.Width}x{frameDepthDimensions?.Height}，时间戳={frame.Timestamp}。");
            return true;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return false;
        }
        catch (Exception ex)
        {
            context.LogError($"Percipio 帧处理失败: {ex.Message}");
            Disconnect();
            return false;
        }
        finally
        {
            frame.Dispose();
            if (!frame.BufferReleaseResult.IsSuccess)
            {
                context.LogError($"Percipio 帧缓冲归还失败（阶段=buffer.enqueue）: {frame.BufferReleaseResult.Error}");
                Disconnect();
            }
        }
    }

    /// <summary>
    /// Pushes the frame's color image to the 2D view during continuous capture.
    /// Logs the first published frame and a missing/undecodable color image once per session.
    /// </summary>
    private void PublishLiveColor(INodeExecutionContext context, PercipioFrame frame)
    {
        if (context.LiveFrameSink is not ILiveImagePublisher imagePublisher)
            return;

        var jpeg = frame.GetColorImageJpeg();
        if (jpeg is null)
        {
            if (!_colorWarningLogged)
            {
                context.LogWarning($"Percipio 彩色阶段：帧中没有可解码的彩色图，图像数={frame.ImageCount}。");
                _colorWarningLogged = true;
            }
            return;
        }

        imagePublisher.PublishExternalImage(jpeg);
        if (!_colorFramePublished)
        {
            context.LogInfo($"Percipio 发布首帧彩色图到 2D 视图，大小={jpeg.Length} 字节。");
            _colorFramePublished = true;
        }
    }

    /// <summary>Requests the node-owned continuous capture session to stop without waiting.</summary>
    public void RequestStop()
    {
        lock (_continuousCaptureGate)
            _continuousCaptureCts?.Cancel();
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
    private PointCloud? GeneratePointCloud(PercipioFrame frame, TY_CAMERA_CALIB_INFO calibInfo)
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
            // Use the scale unit reported by the camera (usually millimeters to meters).
            var scaleUnit = _depthScaleUnit > 0f ? _depthScaleUnit : 0.001f;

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

    /// <summary>Requests capture cancellation and releases the device when the background task exits.</summary>
    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        Task? task;
        lock (_continuousCaptureGate)
        {
            task = _continuousCaptureTask;
            _continuousCaptureCts?.Cancel();
        }

        if (task is null || task.IsCompleted)
        {
            Disconnect();
            return;
        }

        // Clear/delete can run on the WPF thread. Continue cleanup after the capture task exits
        // instead of synchronously waiting for an SDK fetch to return.
        _ = task.ContinueWith(
            _ => Disconnect(),
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    #endregion
}
