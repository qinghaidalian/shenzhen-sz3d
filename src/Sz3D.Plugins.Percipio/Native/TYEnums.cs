namespace Sz3D.Plugins.Percipio.Native;

/// <summary>
/// API call return status codes from Percipio SDK.
/// </summary>
public enum TY_STATUS : int
{
    OK = 0,
    ERROR = -1001,
    NOT_INITED = -1002,
    NOT_IMPLEMENTED = -1003,
    NOT_PERMITTED = -1004,
    DEVICE_ERROR = -1005,
    INVALID_PARAMETER = -1006,
    INVALID_HANDLE = -1007,
    INVALID_COMPONENT = -1008,
    INVALID_FEATURE = -1009,
    WRONG_TYPE = -1010,
    WRONG_SIZE = -1011,
    OUT_OF_MEMORY = -1012,
    OUT_OF_RANGE = -1013,
    TIMEOUT = -1014,
    WRONG_MODE = -1015,
    BUSY = -1016,
    IDLE = -1017,
    NO_DATA = -1018,
    NO_BUFFER = -1019,
    NULL_POINTER = -1020,
    READONLY_FEATURE = -1021,
    INVALID_DESCRIPTOR = -1022,
    INVALID_INTERFACE = -1023,
    FIRMWARE_ERROR = -1024,
    ERROR_XML = -1025,

    // Return codes from remote device
    DEV_EPERM = -1,
    DEV_EIO = -5,
    DEV_ENOMEM = -12,
    DEV_EBUSY = -16,
    DEV_EINVAL = -22,
}

/// <summary>
/// Device component IDs - each component can be controlled independently.
/// </summary>
[Flags]
public enum TY_COMPONENT_ID : uint
{
    DEVICE = 0x80000000,
    DEPTH_CAM = 0x00010000,
    IR_CAM_LEFT = 0x00040000,
    IR_CAM_RIGHT = 0x00080000,
    RGB_CAM_LEFT = 0x00100000,
    RGB_CAM_RIGHT = 0x00200000,
    LASER = 0x00400000,
    IMU = 0x00800000,
    BRIGHT_HISTO = 0x01000000,
    STORAGE = 0x02000000,
    RGB_CAM = RGB_CAM_LEFT,  // Alias for single RGB camera
}

/// <summary>
/// Pixel format definitions for image data.
/// </summary>
public enum TY_PIXEL_FORMAT : uint
{
    UNDEFINED = 0,
    MONO = 0x10000000,
    BAYER8GB = 0x11000000,
    BAYER8BG = 0x12000000,
    BAYER8GR = 0x13000000,
    BAYER8RG = 0x14000000,

    DEPTH16 = 0x20000000,
    YVYU = 0x21000000,
    YUYV = 0x22000000,
    MONO16 = 0x23000000,
    TOF_IR_MONO16 = 0xa4000000,

    RGB = 0x30000000,
    BGR = 0x31000000,
    JPEG = 0x32000000,
    MJPG = 0x33000000,

    RGB48 = 0x80000000,
    BGR48 = 0x81000000,
    XYZ48 = 0x82000000,

    // GenICam SFNC pixel formats (TYPixFmtList in TYDefs.h), reported by SFNC cameras such as GM461-E1.
    SFNC_MONO8 = 0x01080001,
    SFNC_MONO16 = 0x01100007,
    SFNC_BAYER_GRBG8 = 0x01080008,
    SFNC_BAYER_RGGB8 = 0x01080009,
    SFNC_BAYER_GBRG8 = 0x0108000A,
    SFNC_BAYER_BGGR8 = 0x0108000B,
    SFNC_COORD3D_C16 = 0x011000B8,
    SFNC_RGB8 = 0x02180014,
    SFNC_BGR8 = 0x02180015,
    SFNC_YUV422_8 = 0x02100032,
    SFNC_YUV422_8_UYVY = 0x0210001F,
    SFNC_JPEG = 0x82180015,
}

/// <summary>
/// Interface type definitions.
/// </summary>
public enum TY_INTERFACE_TYPE : uint
{
    UNKNOWN = 0,
    RAW = 1,
    USB = 2,
    ETHERNET = 4,
    IEEE80211 = 8,
    ALL = 0xffff,
}

/// <summary>
/// Feature type definitions.
/// </summary>
public enum TY_FEATURE_TYPE : uint
{
    INT = 0x1000,
    FLOAT = 0x2000,
    ENUM = 0x3000,
    BOOL = 0x4000,
    STRING = 0x5000,
    BYTEARRAY = 0x6000,
    STRUCT = 0x7000,
}

/// <summary>
/// Trigger mode definitions.
/// </summary>
public enum TY_TRIGGER_MODE : short
{
    OFF = 0,
    SLAVE = 1,
    M_SIG = 2,
    M_PER = 3,
    SIG_PASS = 18,
    PER_PASS = 19,
    TIMER_LIST = 20,
    TIMER_PERIOD = 21,
    MODE28 = 28,
    MODE29 = 29,
    PER_PASS2 = 30,
    WORK_MODE31 = 31,
    SIG_LASER = 34,
}

/// <summary>
/// Trigger polarity definitions.
/// </summary>
public enum TY_TRIGGER_POL : uint
{
    FALLINGEDGE = 0,
    RISINGEDGE = 1,
}

/// <summary>
/// Feature ID definitions for device properties.
/// </summary>
public enum TY_FEATURE_ID : uint
{
    // Struct features
    STRUCT_CAM_INTRINSIC = 0x0000 | TY_FEATURE_TYPE.STRUCT,
    STRUCT_EXTRINSIC_TO_DEPTH = 0x0001 | TY_FEATURE_TYPE.STRUCT,
    STRUCT_CAM_DISTORTION = 0x0006 | TY_FEATURE_TYPE.STRUCT,
    STRUCT_CAM_CALIB_DATA = 0x0007 | TY_FEATURE_TYPE.STRUCT,

    // Integer features
    INT_WIDTH = 0x0104 | TY_FEATURE_TYPE.INT,
    INT_HEIGHT = 0x0105 | TY_FEATURE_TYPE.INT,
    INT_OFFSET_X = 0x0102 | TY_FEATURE_TYPE.INT,
    INT_OFFSET_Y = 0x0103 | TY_FEATURE_TYPE.INT,
    INT_EXPOSURE_TIME = 0x0301 | TY_FEATURE_TYPE.INT,
    INT_GAIN = 0x0303 | TY_FEATURE_TYPE.INT,
    INT_LASER_POWER = 0x0500 | TY_FEATURE_TYPE.INT,

    // Float features
    FLOAT_SCALE_UNIT = 0x010a | TY_FEATURE_TYPE.FLOAT,
    FLOAT_EXPOSURE_TIME_US = 0x0308 | TY_FEATURE_TYPE.FLOAT,

    // Bool features
    BOOL_AUTO_EXPOSURE = 0x0300 | TY_FEATURE_TYPE.BOOL,
    BOOL_AUTO_GAIN = 0x0302 | TY_FEATURE_TYPE.BOOL,
    BOOL_UNDISTORTION = 0x0510 | TY_FEATURE_TYPE.BOOL,
    BOOL_DEPTH_POSTPROC = 0x0512 | TY_FEATURE_TYPE.BOOL,
    BOOL_HDR = 0x0525 | TY_FEATURE_TYPE.BOOL,

    // Enum features
    ENUM_IMAGE_MODE = 0x0109 | TY_FEATURE_TYPE.ENUM,
    ENUM_TRIGGER_POL = 0x0201 | TY_FEATURE_TYPE.ENUM,

    // Struct features
    STRUCT_TRIGGER_PARAM = 0x0523 | TY_FEATURE_TYPE.STRUCT,
    STRUCT_TRIGGER_PARAM_EX = 0x0525 | TY_FEATURE_TYPE.STRUCT,
    ENUM_TRIGGER_MODE = STRUCT_TRIGGER_PARAM,
}

/// <summary>
/// Access mode for features.
/// </summary>
[Flags]
public enum TY_ACCESS_MODE : byte
{
    READABLE = 0x1,
    WRITABLE = 0x2,
}

/// <summary>
/// Log level definitions.
/// </summary>
public enum TY_LOG_LEVEL : int
{
    VERBOSE = 1,
    DEBUG = 2,
    INFO = 3,
    WARNING = 4,
    ERROR = 5,
    NEVER = 9,
}

/// <summary>
/// Log type definitions.
/// </summary>
public enum TY_LOG_TYPE : int
{
    STD = 0,
    FILE = 1,
    SERVER = 2,
}
