using System.Runtime.InteropServices;

namespace Sz3D.Plugins.Percipio.Native;

/// <summary>
/// Version information structure.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct TY_VERSION_INFO
{
    public int major;
    public int minor;
    public int patch;
    public int reserved;
}

/// <summary>
/// Device network information.
/// </summary>
[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi)]
public struct TY_DEVICE_NET_INFO
{
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
    public string mac;

    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
    public string ip;

    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
    public string netmask;

    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
    public string gateway;

    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
    public string broadcast;

    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
    public string tlversion;

    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
    public string reserved;
}

/// <summary>
/// Device USB information.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct TY_DEVICE_USB_INFO
{
    public int bus;
    public int addr;

    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
    public string tlversion;

    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 216)]
    public string reserved;
}

/// <summary>
/// Interface information structure.
/// </summary>
[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi)]
public struct TY_INTERFACE_INFO
{
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
    public string name;

    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
    public string id;

    public TY_INTERFACE_TYPE type;

    [MarshalAs(UnmanagedType.ByValArray, SizeConst = 4)]
    public byte[] reserved;

    public TY_DEVICE_NET_INFO netInfo;
}

/// <summary>
/// Device base information structure.
/// </summary>
[StructLayout(LayoutKind.Explicit, CharSet = CharSet.Ansi)]
public struct TY_DEVICE_BASE_INFO
{
    [FieldOffset(0)]
    public TY_INTERFACE_INFO iface;

    [FieldOffset(224)]
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
    public string id;  // device serial number

    [FieldOffset(256)]
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
    public string vendorName;

    [FieldOffset(288)]
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
    public string userDefinedName;

    [FieldOffset(320)]
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
    public string modelName;

    [FieldOffset(352)]
    public TY_VERSION_INFO hardwareVersion;

    [FieldOffset(368)]
    public TY_VERSION_INFO firmwareVersion;

    // The native struct is a union of netInfo and usbInfo at offset 384. The CLR rejects
    // overlapping string-marshaled fields, so only netInfo (the network-camera case) is mapped.
    [FieldOffset(384)]
    public TY_DEVICE_NET_INFO netInfo;

    [FieldOffset(640)]
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
    public string buildHash;

    [FieldOffset(896)]
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
    public string configVersion;

    [FieldOffset(1152)]
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
    public string reserved;
}

/// <summary>
/// Feature information structure.
/// </summary>
[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi)]
public struct TY_FEATURE_INFO
{
    [MarshalAs(UnmanagedType.U1)]
    public bool isValid;

    public TY_ACCESS_MODE accessMode;

    [MarshalAs(UnmanagedType.U1)]
    public bool writableAtRun;

    [MarshalAs(UnmanagedType.U1)]
    public byte reserved0;

    public TY_COMPONENT_ID componentID;
    public TY_FEATURE_ID featureID;

    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
    public string name;

    public TY_COMPONENT_ID bindComponentID;
    public TY_FEATURE_ID bindFeatureID;
    public int visibility;

    [MarshalAs(UnmanagedType.ByValArray, SizeConst = 248)]
    public byte[] reserved;
}

/// <summary>
/// Integer range structure.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct TY_INT_RANGE
{
    public int min;
    public int max;
    public int inc;
    public int reserved;
}

/// <summary>
/// Float range structure.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct TY_FLOAT_RANGE
{
    public float min;
    public float max;
    public float inc;
    public float reserved;
}

/// <summary>
/// Enum feature entry returned by camport4.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 1, CharSet = CharSet.Ansi)]
public struct TY_ENUM_ENTRY
{
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
    public string description;

    public uint value;

    [MarshalAs(UnmanagedType.ByValArray, SizeConst = 3)]
    public uint[] reserved;
}

/// <summary>
/// Image data structure - represents a single image in a frame.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 1)]
public struct TY_IMAGE_DATA
{
    public ulong timestamp;
    public int imageIndex;
    public int status;
    public TY_COMPONENT_ID componentID;
    public int size;
    public IntPtr buffer;
    public int width;
    public int height;
    public uint pixelFormat;

    [MarshalAs(UnmanagedType.ByValArray, SizeConst = 9)]
    public int[] reserved;
}

/// <summary>
/// Frame data structure - contains multiple images from a single capture.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 1)]
public struct TY_FRAME_DATA
{
    public IntPtr userBuffer;
    public int bufferSize;
    public int validCount;

    [MarshalAs(UnmanagedType.ByValArray, SizeConst = 6)]
    public int[] reserved;

    [MarshalAs(UnmanagedType.ByValArray, SizeConst = 10)]
    public TY_IMAGE_DATA[] image;
}

/// <summary>
/// Event information structure.
/// </summary>
[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi)]
public struct TY_EVENT_INFO
{
    public int eventId;

    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 124)]
    public string message;
}

/// <summary>
/// Camera intrinsic matrix (3x3).
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct TY_CAMERA_INTRINSIC
{
    [MarshalAs(UnmanagedType.ByValArray, SizeConst = 9)]
    public float[] data;
}

/// <summary>
/// Camera extrinsic matrix (4x4).
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct TY_CAMERA_EXTRINSIC
{
    [MarshalAs(UnmanagedType.ByValArray, SizeConst = 16)]
    public float[] data;
}

/// <summary>
/// Camera distortion parameters (12 values).
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct TY_CAMERA_DISTORTION
{
    [MarshalAs(UnmanagedType.ByValArray, SizeConst = 12)]
    public float[] data;
}

/// <summary>
/// Trigger parameter structure.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct TY_TRIGGER_PARAM
{
    public TY_TRIGGER_MODE mode;
    public sbyte fps;
    public sbyte rsvd;
}

/// <summary>
/// Extended trigger parameters used by the camport4 SDK.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 1)]
public struct TY_TRIGGER_PARAM_EX
{
    public TY_TRIGGER_MODE mode;

    // TYDefs.h uses #pragma pack(1): the 128-byte union follows the 2-byte mode.
    [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)]
    public int[] reserved;
}

/// <summary>
/// 3D vector with float components (x, y, z).
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct TY_VECT_3F
{
    public float x;
    public float y;
    public float z;
}

/// <summary>
/// Camera calibration information structure.
/// Contains intrinsic, extrinsic, and distortion parameters.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct TY_CAMERA_CALIB_INFO
{
    public int intrinsicWidth;
    public int intrinsicHeight;
    public TY_CAMERA_INTRINSIC intrinsic;
    public TY_CAMERA_EXTRINSIC extrinsic;
    public TY_CAMERA_DISTORTION distortion;
}
