using System.Runtime.InteropServices;

namespace Sz3D.Plugins.Percipio.Native;

/// <summary>
/// SafeHandle derivative for Percipio interface handles.
/// </summary>
public sealed class PercipioInterfaceHandle : SafeHandle
{
    public PercipioInterfaceHandle() : base(IntPtr.Zero, true) { }

    public override bool IsInvalid => handle == IntPtr.Zero;

    protected override bool ReleaseHandle()
    {
        if (handle != IntPtr.Zero)
        {
            var status = TYCloseInterface(handle);
            return status == TY_STATUS.OK;
        }
        return true;
    }

    [DllImport("tycam.dll", CallingConvention = CallingConvention.StdCall, CharSet = CharSet.Ansi)]
    private static extern TY_STATUS TYCloseInterface(IntPtr ifaceHandle);
}

/// <summary>
/// SafeHandle derivative for Percipio device handles.
/// </summary>
public sealed class PercipioDeviceHandle : SafeHandle
{
    public PercipioDeviceHandle() : base(IntPtr.Zero, true) { }

    public override bool IsInvalid => handle == IntPtr.Zero;

    protected override bool ReleaseHandle()
    {
        if (handle != IntPtr.Zero)
        {
            var status = TYCloseDevice(handle, false);
            return status == TY_STATUS.OK;
        }
        return true;
    }

    [DllImport("tycam.dll", CallingConvention = CallingConvention.StdCall, CharSet = CharSet.Ansi)]
    private static extern TY_STATUS TYCloseDevice(IntPtr hDevice, [MarshalAs(UnmanagedType.U1)] bool reboot);
}

/// <summary>
/// P/Invoke declarations for Percipio camport4 SDK (tycam.dll).
/// All functions use StdCall convention and ANSI charset for string marshaling.
/// </summary>
public static class TYApi
{
    private const string DllName = "tycam.dll";
    private const string ImageProcDllName = "tyimgproc.dll";

    #region Library Initialization

    /// <summary>
    /// Initialize the Percipio SDK library. Must be called before any other API.
    /// </summary>
    [DllImport(DllName, EntryPoint = "_TYInitLib", CallingConvention = CallingConvention.StdCall, CharSet = CharSet.Ansi)]
    public static extern TY_STATUS TYInitLib();

    /// <summary>
    /// Deinitialize the Percipio SDK library. Call before application exit.
    /// </summary>
    [DllImport(DllName, CallingConvention = CallingConvention.StdCall, CharSet = CharSet.Ansi)]
    public static extern TY_STATUS TYDeinitLib();

    /// <summary>
    /// Get the SDK library version.
    /// </summary>
    [DllImport(DllName, CallingConvention = CallingConvention.StdCall, CharSet = CharSet.Ansi)]
    public static extern TY_STATUS TYLibVersion(out TY_VERSION_INFO version);

    /// <summary>
    /// Get error string for a given status code.
    /// </summary>
    [DllImport(DllName, CallingConvention = CallingConvention.StdCall, CharSet = CharSet.Ansi)]
    public static extern IntPtr TYErrorString(TY_STATUS errorID);

    /// <summary>
    /// Set log level.
    /// </summary>
    [DllImport(DllName, CallingConvention = CallingConvention.StdCall, CharSet = CharSet.Ansi)]
    public static extern TY_STATUS TYSetLogLevel(TY_LOG_TYPE type, TY_LOG_LEVEL lvl);

    #endregion

    #region Interface Management

    /// <summary>
    /// Update the list of available interfaces. Call before TYGetInterfaceList.
    /// </summary>
    [DllImport(DllName, CallingConvention = CallingConvention.StdCall, CharSet = CharSet.Ansi)]
    public static extern TY_STATUS TYUpdateInterfaceList();

    /// <summary>
    /// Get the number of available interfaces.
    /// </summary>
    [DllImport(DllName, CallingConvention = CallingConvention.StdCall, CharSet = CharSet.Ansi)]
    public static extern TY_STATUS TYGetInterfaceNumber(out uint pNumIfaces);

    /// <summary>
    /// Get the list of available interfaces.
    /// </summary>
    [DllImport(DllName, CallingConvention = CallingConvention.StdCall, CharSet = CharSet.Ansi)]
    public static extern TY_STATUS TYGetInterfaceList(
        [Out] TY_INTERFACE_INFO[] pIfaceInfos,
        uint bufferCount,
        out uint filledCount);

    /// <summary>
    /// Check if an interface exists.
    /// </summary>
    [DllImport(DllName, CallingConvention = CallingConvention.StdCall, CharSet = CharSet.Ansi)]
    public static extern TY_STATUS TYHasInterface(
        [MarshalAs(UnmanagedType.LPStr)] string ifaceID,
        [MarshalAs(UnmanagedType.U1)] out bool value);

    /// <summary>
    /// Open an interface by ID.
    /// </summary>
    [DllImport(DllName, CallingConvention = CallingConvention.StdCall, CharSet = CharSet.Ansi)]
    public static extern TY_STATUS TYOpenInterface(
        [MarshalAs(UnmanagedType.LPStr)] string ifaceID,
        out PercipioInterfaceHandle outHandle);

    #endregion

    #region Device Management

    /// <summary>
    /// Update device list for an interface.
    /// </summary>
    [DllImport(DllName, CallingConvention = CallingConvention.StdCall, CharSet = CharSet.Ansi)]
    public static extern TY_STATUS TYUpdateDeviceList(PercipioInterfaceHandle ifaceHandle);

    /// <summary>
    /// Update device list for all interfaces.
    /// </summary>
    [DllImport(DllName, CallingConvention = CallingConvention.StdCall, CharSet = CharSet.Ansi)]
    public static extern TY_STATUS TYUpdateAllDeviceList();

    /// <summary>
    /// Get the number of devices on an interface.
    /// </summary>
    [DllImport(DllName, CallingConvention = CallingConvention.StdCall, CharSet = CharSet.Ansi)]
    public static extern TY_STATUS TYGetDeviceNumber(
        PercipioInterfaceHandle ifaceHandle,
        out uint deviceNumber);

    /// <summary>
    /// Get the list of devices on an interface.
    /// </summary>
    [DllImport(DllName, CallingConvention = CallingConvention.StdCall, CharSet = CharSet.Ansi)]
    public static extern TY_STATUS TYGetDeviceList(
        PercipioInterfaceHandle ifaceHandle,
        [Out] TY_DEVICE_BASE_INFO[] deviceInfos,
        uint bufferCount,
        out uint filledDeviceCount);

    /// <summary>
    /// Check if a device exists on an interface.
    /// </summary>
    [DllImport(DllName, CallingConvention = CallingConvention.StdCall, CharSet = CharSet.Ansi)]
    public static extern TY_STATUS TYHasDevice(
        PercipioInterfaceHandle ifaceHandle,
        [MarshalAs(UnmanagedType.LPStr)] string deviceID,
        [MarshalAs(UnmanagedType.U1)] out bool value);

    /// <summary>
    /// Open a device by device ID.
    /// </summary>
    [DllImport(DllName, CallingConvention = CallingConvention.StdCall, CharSet = CharSet.Ansi)]
    public static extern TY_STATUS TYOpenDevice(
        PercipioInterfaceHandle ifaceHandle,
        [MarshalAs(UnmanagedType.LPStr)] string deviceID,
        out PercipioDeviceHandle outDeviceHandle,
        out uint outFwErrorcode);

    /// <summary>
    /// Open a device by IP address.
    /// </summary>
    [DllImport(DllName, CallingConvention = CallingConvention.StdCall, CharSet = CharSet.Ansi)]
    public static extern TY_STATUS TYOpenDeviceWithIP(
        PercipioInterfaceHandle ifaceHandle,
        [MarshalAs(UnmanagedType.LPStr)] string IP,
        out PercipioDeviceHandle deviceHandle);

    /// <summary>
    /// Get device information.
    /// </summary>
    [DllImport(DllName, CallingConvention = CallingConvention.StdCall, CharSet = CharSet.Ansi)]
    public static extern TY_STATUS TYGetDeviceInfo(
        PercipioDeviceHandle hDevice,
        out TY_DEVICE_BASE_INFO info);

    /// <summary>
    /// Get interface handle from device handle.
    /// </summary>
    [DllImport(DllName, CallingConvention = CallingConvention.StdCall, CharSet = CharSet.Ansi)]
    public static extern TY_STATUS TYGetDeviceInterface(
        PercipioDeviceHandle hDevice,
        out PercipioInterfaceHandle pIface);

    #endregion

    #region Component Management

    /// <summary>
    /// Get all component IDs available on a device.
    /// </summary>
    [DllImport(DllName, CallingConvention = CallingConvention.StdCall, CharSet = CharSet.Ansi)]
    public static extern TY_STATUS TYGetComponentIDs(
        PercipioDeviceHandle hDevice,
        out TY_COMPONENT_ID componentIDs);

    /// <summary>
    /// Get enabled component IDs.
    /// </summary>
    [DllImport(DllName, CallingConvention = CallingConvention.StdCall, CharSet = CharSet.Ansi)]
    public static extern TY_STATUS TYGetEnabledComponents(
        PercipioDeviceHandle hDevice,
        out TY_COMPONENT_ID componentIDs);

    /// <summary>
    /// Enable components by ID bitmask.
    /// </summary>
    [DllImport(DllName, CallingConvention = CallingConvention.StdCall, CharSet = CharSet.Ansi)]
    public static extern TY_STATUS TYEnableComponents(
        PercipioDeviceHandle hDevice,
        TY_COMPONENT_ID componentIDs);

    /// <summary>
    /// Disable components by ID bitmask.
    /// </summary>
    [DllImport(DllName, CallingConvention = CallingConvention.StdCall, CharSet = CharSet.Ansi)]
    public static extern TY_STATUS TYDisableComponents(
        PercipioDeviceHandle hDevice,
        TY_COMPONENT_ID componentIDs);

    #endregion

    #region Feature Access

    /// <summary>
    /// Get feature information.
    /// </summary>
    [DllImport(DllName, CallingConvention = CallingConvention.StdCall, CharSet = CharSet.Ansi)]
    public static extern TY_STATUS TYGetFeatureInfo(
        PercipioDeviceHandle hDevice,
        TY_COMPONENT_ID componentID,
        TY_FEATURE_ID featureID,
        out TY_FEATURE_INFO info);

    /// <summary>
    /// Get a boolean feature value.
    /// </summary>
    [DllImport(DllName, CallingConvention = CallingConvention.StdCall, CharSet = CharSet.Ansi)]
    public static extern TY_STATUS TYGetBool(
        PercipioDeviceHandle hDevice,
        TY_COMPONENT_ID componentID,
        TY_FEATURE_ID featureID,
        [MarshalAs(UnmanagedType.U1)] out bool value);

    /// <summary>
    /// Set a boolean feature value.
    /// </summary>
    [DllImport(DllName, CallingConvention = CallingConvention.StdCall, CharSet = CharSet.Ansi)]
    public static extern TY_STATUS TYSetBool(
        PercipioDeviceHandle hDevice,
        TY_COMPONENT_ID componentID,
        TY_FEATURE_ID featureID,
        [MarshalAs(UnmanagedType.U1)] bool value);

    /// <summary>
    /// Get an integer feature value.
    /// </summary>
    [DllImport(DllName, CallingConvention = CallingConvention.StdCall, CharSet = CharSet.Ansi)]
    public static extern TY_STATUS TYGetInt(
        PercipioDeviceHandle hDevice,
        TY_COMPONENT_ID componentID,
        TY_FEATURE_ID featureID,
        out int value);

    /// <summary>
    /// Set an integer feature value.
    /// </summary>
    [DllImport(DllName, CallingConvention = CallingConvention.StdCall, CharSet = CharSet.Ansi)]
    public static extern TY_STATUS TYSetInt(
        PercipioDeviceHandle hDevice,
        TY_COMPONENT_ID componentID,
        TY_FEATURE_ID featureID,
        int value);

    /// <summary>
    /// Get a float feature value.
    /// </summary>
    [DllImport(DllName, CallingConvention = CallingConvention.StdCall, CharSet = CharSet.Ansi)]
    public static extern TY_STATUS TYGetFloat(
        PercipioDeviceHandle hDevice,
        TY_COMPONENT_ID componentID,
        TY_FEATURE_ID featureID,
        out float value);

    /// <summary>
    /// Set a float feature value.
    /// </summary>
    [DllImport(DllName, CallingConvention = CallingConvention.StdCall, CharSet = CharSet.Ansi)]
    public static extern TY_STATUS TYSetFloat(
        PercipioDeviceHandle hDevice,
        TY_COMPONENT_ID componentID,
        TY_FEATURE_ID featureID,
        float value);

    /// <summary>
    /// Get integer range for a feature.
    /// </summary>
    [DllImport(DllName, CallingConvention = CallingConvention.StdCall, CharSet = CharSet.Ansi)]
    public static extern TY_STATUS TYGetIntRange(
        PercipioDeviceHandle hDevice,
        TY_COMPONENT_ID componentID,
        TY_FEATURE_ID featureID,
        out TY_INT_RANGE range);

    /// <summary>
    /// Get float range for a feature.
    /// </summary>
    [DllImport(DllName, CallingConvention = CallingConvention.StdCall, CharSet = CharSet.Ansi)]
    public static extern TY_STATUS TYGetFloatRange(
        PercipioDeviceHandle hDevice,
        TY_COMPONENT_ID componentID,
        TY_FEATURE_ID featureID,
        out TY_FLOAT_RANGE range);

    /// <summary>
    /// Check if a feature exists.
    /// </summary>
    [DllImport(DllName, CallingConvention = CallingConvention.StdCall, CharSet = CharSet.Ansi)]
    public static extern TY_STATUS TYHasFeature(
        PercipioDeviceHandle hDevice,
        TY_COMPONENT_ID componentID,
        TY_FEATURE_ID featureID,
        [MarshalAs(UnmanagedType.U1)] out bool value);

    /// <summary>
    /// Get the number of entries for an enum feature.
    /// </summary>
    [DllImport(DllName, CallingConvention = CallingConvention.StdCall, CharSet = CharSet.Ansi)]
    public static extern TY_STATUS TYGetEnumEntryCount(
        PercipioDeviceHandle hDevice,
        TY_COMPONENT_ID componentID,
        TY_FEATURE_ID featureID,
        out uint entryCount);

    /// <summary>
    /// Get the entries for an enum feature.
    /// </summary>
    [DllImport(DllName, CallingConvention = CallingConvention.StdCall, CharSet = CharSet.Ansi)]
    public static extern TY_STATUS TYGetEnumEntryInfo(
        PercipioDeviceHandle hDevice,
        TY_COMPONENT_ID componentID,
        TY_FEATURE_ID featureID,
        [Out] TY_ENUM_ENTRY[] entries,
        uint entryCount,
        out uint filledEntryCount);

    /// <summary>
    /// Set an enum feature value.
    /// </summary>
    [DllImport(DllName, CallingConvention = CallingConvention.StdCall, CharSet = CharSet.Ansi)]
    public static extern TY_STATUS TYSetEnum(
        PercipioDeviceHandle hDevice,
        TY_COMPONENT_ID componentID,
        TY_FEATURE_ID featureID,
        uint value);

    #endregion

    #region Capture Control

    /// <summary>
    /// Get the frame buffer size for current configuration.
    /// </summary>
    [DllImport(DllName, CallingConvention = CallingConvention.StdCall, CharSet = CharSet.Ansi)]
    public static extern TY_STATUS TYGetFrameBufferSize(
        PercipioDeviceHandle hDevice,
        out uint bufferSize);

    /// <summary>
    /// Enqueue a user-allocated buffer for frame capture.
    /// </summary>
    [DllImport(DllName, CallingConvention = CallingConvention.StdCall, CharSet = CharSet.Ansi)]
    public static extern TY_STATUS TYEnqueueBuffer(
        PercipioDeviceHandle hDevice,
        IntPtr buffer,
        uint bufferSize);

    /// <summary>
    /// Clear the internal buffer queue.
    /// </summary>
    [DllImport(DllName, CallingConvention = CallingConvention.StdCall, CharSet = CharSet.Ansi)]
    public static extern TY_STATUS TYClearBufferQueue(PercipioDeviceHandle hDevice);

    /// <summary>
    /// Start capturing frames.
    /// </summary>
    [DllImport(DllName, CallingConvention = CallingConvention.StdCall, CharSet = CharSet.Ansi)]
    public static extern TY_STATUS TYStartCapture(PercipioDeviceHandle hDevice);

    /// <summary>
    /// Stop capturing frames.
    /// </summary>
    [DllImport(DllName, CallingConvention = CallingConvention.StdCall, CharSet = CharSet.Ansi)]
    public static extern TY_STATUS TYStopCapture(PercipioDeviceHandle hDevice);

    /// <summary>
    /// Send a software trigger signal.
    /// </summary>
    [DllImport(DllName, CallingConvention = CallingConvention.StdCall, CharSet = CharSet.Ansi)]
    public static extern TY_STATUS TYSendSoftTrigger(PercipioDeviceHandle hDevice);

    /// <summary>
    /// Fetch a frame from the device.
    /// </summary>
    [DllImport(DllName, CallingConvention = CallingConvention.StdCall, CharSet = CharSet.Ansi)]
    public static extern TY_STATUS TYFetchFrame(
        PercipioDeviceHandle hDevice,
        out TY_FRAME_DATA frame,
        int timeout);

    #endregion

    #region Helper Methods

    /// <summary>
    /// Convert a TY_STATUS code to a human-readable error message.
    /// </summary>
    public static string GetErrorString(TY_STATUS status)
    {
        if (status == TY_STATUS.OK)
            return "Success";

        var ptr = TYErrorString(status);
        return ptr != IntPtr.Zero ? Marshal.PtrToStringAnsi(ptr) ?? status.ToString() : status.ToString();
    }

    #endregion

    #region Struct Feature Access

    /// <summary>
    /// Get a struct feature value.
    /// </summary>
    [DllImport(DllName, CallingConvention = CallingConvention.StdCall, CharSet = CharSet.Ansi)]
    public static extern TY_STATUS TYGetStruct(
        PercipioDeviceHandle hDevice,
        TY_COMPONENT_ID componentID,
        TY_FEATURE_ID featureID,
        IntPtr pStruct,
        uint structSize);

    /// <summary>
    /// Set a struct feature value.
    /// </summary>
    [DllImport(DllName, CallingConvention = CallingConvention.StdCall, CharSet = CharSet.Ansi)]
    public static extern TY_STATUS TYSetStruct(
        PercipioDeviceHandle hDevice,
        TY_COMPONENT_ID componentID,
        TY_FEATURE_ID featureID,
        IntPtr pStruct,
        uint structSize);

    #endregion

    #region Coordinate Mapping

    /// <summary>
    /// Map depth image to 3D points. 0 depth pixels maps to (NAN, NAN, NAN).
    /// </summary>
    /// <param name="srcCalib">Depth image's calibration data.</param>
    /// <param name="imageW">Width of depth image.</param>
    /// <param name="imageH">Height of depth image.</param>
    /// <param name="depth">Depth image buffer.</param>
    /// <param name="point3d">Output point3D buffer.</param>
    /// <param name="scaleUnit">Scale unit (default 1.0f, use 0.001f for mm to meter conversion).</param>
    /// <remarks>camport4 exports the coordinate mapper from tyimgproc.dll, not tycam.dll.</remarks>
    [DllImport(ImageProcDllName, CallingConvention = CallingConvention.StdCall, CharSet = CharSet.Ansi)]
    public static extern TY_STATUS TYMapDepthImageToPoint3d(
        ref TY_CAMERA_CALIB_INFO srcCalib,
        int imageW,
        int imageH,
        IntPtr depth,
        IntPtr point3d,
        float scaleUnit);

    #endregion
}
