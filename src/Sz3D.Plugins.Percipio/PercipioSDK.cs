using System.Runtime.InteropServices;
using Sz3D.Core.Infrastructure.Common;
using Sz3D.Plugins.Percipio.Native;

namespace Sz3D.Plugins.Percipio;

/// <summary>
/// Managed wrapper for Percipio SDK providing high-level interface for camera operations.
/// Wraps P/Invoke calls with Result&lt;T&gt; error handling.
/// </summary>
public static class PercipioSDK
{
    private static bool _initialized;

    /// <summary>
    /// Initialize the Percipio SDK. Must be called before any other operations.
    /// </summary>
    public static Result Initialize()
    {
        if (_initialized)
            return Result.Ok();

        var status = TYApi.TYInitLib();
        if (status != TY_STATUS.OK)
            return Result.Fail($"Failed to initialize Percipio SDK: {TYApi.GetErrorString(status)}");

        _initialized = true;
        return Result.Ok();
    }

    /// <summary>
    /// Deinitialize the Percipio SDK. Call before application exit.
    /// </summary>
    public static Result Deinitialize()
    {
        if (!_initialized)
            return Result.Ok();

        var status = TYApi.TYDeinitLib();
        _initialized = false;

        return status == TY_STATUS.OK
            ? Result.Ok()
            : Result.Fail($"Failed to deinitialize Percipio SDK: {TYApi.GetErrorString(status)}");
    }

    /// <summary>
    /// Update the list of available interfaces.
    /// </summary>
    public static Result UpdateInterfaceList()
    {
        EnsureInitialized();

        var status = TYApi.TYUpdateInterfaceList();
        return status == TY_STATUS.OK
            ? Result.Ok()
            : Result.Fail($"Failed to update interface list: {TYApi.GetErrorString(status)}");
    }

    /// <summary>
    /// Get all available interfaces.
    /// </summary>
    public static Result<IReadOnlyList<PercipioInterfaceInfo>> GetInterfaces()
    {
        EnsureInitialized();

        // First update interface list
        var updateStatus = TYApi.TYUpdateInterfaceList();
        if (updateStatus != TY_STATUS.OK)
            return Result<IReadOnlyList<PercipioInterfaceInfo>>.Fail(TYApi.GetErrorString(updateStatus));

        // Get count
        var status = TYApi.TYGetInterfaceNumber(out uint count);
        if (status != TY_STATUS.OK)
            return Result<IReadOnlyList<PercipioInterfaceInfo>>.Fail(TYApi.GetErrorString(status));

        if (count == 0)
            return Result<IReadOnlyList<PercipioInterfaceInfo>>.Ok(Array.Empty<PercipioInterfaceInfo>());

        // Get interface list
        var buffer = new TY_INTERFACE_INFO[count];
        status = TYApi.TYGetInterfaceList(buffer, count, out uint filled);
        if (status != TY_STATUS.OK)
            return Result<IReadOnlyList<PercipioInterfaceInfo>>.Fail(TYApi.GetErrorString(status));

        var result = new List<PercipioInterfaceInfo>((int)filled);
        for (int i = 0; i < filled; i++)
        {
            result.Add(new PercipioInterfaceInfo(buffer[i]));
        }

        return Result<IReadOnlyList<PercipioInterfaceInfo>>.Ok(result);
    }

    /// <summary>
    /// Open an interface by ID.
    /// </summary>
    public static Result<PercipioInterface> OpenInterface(string interfaceId)
    {
        EnsureInitialized();

        var status = TYApi.TYOpenInterface(interfaceId, out var handle);
        if (status != TY_STATUS.OK)
            return Result<PercipioInterface>.Fail($"Failed to open interface '{interfaceId}': {TYApi.GetErrorString(status)}");

        return Result<PercipioInterface>.Ok(new PercipioInterface(handle, interfaceId));
    }

    /// <summary>
    /// Get all devices on an interface.
    /// </summary>
    public static Result<IReadOnlyList<PercipioDeviceInfo>> GetDevices(PercipioInterface iface)
    {
        ArgumentNullException.ThrowIfNull(iface);

        var status = TYApi.TYUpdateDeviceList(iface.Handle);
        if (status != TY_STATUS.OK)
            return Result<IReadOnlyList<PercipioDeviceInfo>>.Fail(TYApi.GetErrorString(status));

        status = TYApi.TYGetDeviceNumber(iface.Handle, out uint count);
        if (status != TY_STATUS.OK)
            return Result<IReadOnlyList<PercipioDeviceInfo>>.Fail(TYApi.GetErrorString(status));

        if (count == 0)
            return Result<IReadOnlyList<PercipioDeviceInfo>>.Ok(Array.Empty<PercipioDeviceInfo>());

        var buffer = new TY_DEVICE_BASE_INFO[count];
        status = TYApi.TYGetDeviceList(iface.Handle, buffer, count, out uint filled);
        if (status != TY_STATUS.OK)
            return Result<IReadOnlyList<PercipioDeviceInfo>>.Fail(TYApi.GetErrorString(status));

        var result = new List<PercipioDeviceInfo>((int)filled);
        for (int i = 0; i < filled; i++)
        {
            result.Add(new PercipioDeviceInfo(buffer[i]));
        }

        return Result<IReadOnlyList<PercipioDeviceInfo>>.Ok(result);
    }

    /// <summary>
    /// Open a device by device ID.
    /// </summary>
    public static Result<PercipioDevice> OpenDevice(PercipioInterface iface, string deviceId)
    {
        ArgumentNullException.ThrowIfNull(iface);

        var status = TYApi.TYOpenDevice(iface.Handle, deviceId, out var handle, out uint fwError);
        if (status != TY_STATUS.OK)
            return Result<PercipioDevice>.Fail($"Failed to open device '{deviceId}': {TYApi.GetErrorString(status)}");

        if (fwError != 0)
            return Result<PercipioDevice>.Fail($"Device opened with firmware error code: 0x{fwError:X8}");

        return Result<PercipioDevice>.Ok(new PercipioDevice(handle, deviceId));
    }

    /// <summary>
    /// Open a device by IP address (for network cameras).
    /// </summary>
    public static Result<PercipioDevice> OpenDeviceWithIP(PercipioInterface iface, string ipAddress)
    {
        ArgumentNullException.ThrowIfNull(iface);
        ArgumentException.ThrowIfNullOrWhiteSpace(ipAddress);

        // GigE (GenTL) devices are only openable after the interface's device list has been
        // refreshed; otherwise the SDK fails with TY_STATUS_INVALID_HANDLE (-1007).
        var updateStatus = TYApi.TYUpdateDeviceList(iface.Handle);
        if (updateStatus != TY_STATUS.OK)
            return Result<PercipioDevice>.Fail($"Failed to update device list before opening '{ipAddress}': {TYApi.GetErrorString(updateStatus)}");

        var status = TYApi.TYOpenDeviceWithIP(iface.Handle, ipAddress, out var handle);
        if (status != TY_STATUS.OK)
            return Result<PercipioDevice>.Fail($"Failed to open device at '{ipAddress}': {TYApi.GetErrorString(status)}");

        return Result<PercipioDevice>.Ok(new PercipioDevice(handle, ipAddress));
    }

    private static void EnsureInitialized()
    {
        if (!_initialized)
            throw new InvalidOperationException("Percipio SDK not initialized. Call Initialize() first.");
    }
}

/// <summary>
/// Represents information about a Percipio interface.
/// </summary>
public sealed class PercipioInterfaceInfo
{
    internal PercipioInterfaceInfo(TY_INTERFACE_INFO info)
    {
        Name = info.name;
        Id = info.id;
        Type = info.type;
        MacAddress = info.netInfo.mac;
        IpAddress = info.netInfo.ip;
    }

    public string Name { get; }
    public string Id { get; }
    public TY_INTERFACE_TYPE Type { get; }
    public string MacAddress { get; }
    public string IpAddress { get; }

    public bool IsNetwork => Type == TY_INTERFACE_TYPE.ETHERNET || Type == TY_INTERFACE_TYPE.IEEE80211;

    public override string ToString() => $"{Name} ({Id}) - {Type}";
}

/// <summary>
/// Represents an opened Percipio interface.
/// </summary>
public sealed class PercipioInterface : IDisposable
{
    internal PercipioInterface(PercipioInterfaceHandle handle, string id)
    {
        Handle = handle;
        Id = id;
    }

    internal PercipioInterfaceHandle Handle { get; }
    public string Id { get; }

    private bool _disposed;

    public void Dispose()
    {
        if (_disposed) return;
        Handle?.Dispose();
        _disposed = true;
    }

    public override string ToString() => $"Interface: {Id}";
}

/// <summary>
/// Represents information about a Percipio device.
/// </summary>
public sealed class PercipioDeviceInfo
{
    internal PercipioDeviceInfo(TY_DEVICE_BASE_INFO info)
    {
        Id = info.id;
        VendorName = info.vendorName;
        UserDefinedName = info.userDefinedName;
        ModelName = info.modelName;
        FirmwareVersion = $"{info.firmwareVersion.major}.{info.firmwareVersion.minor}.{info.firmwareVersion.patch}";
    }

    public string Id { get; }
    public string VendorName { get; }
    public string UserDefinedName { get; }
    public string ModelName { get; }
    public string FirmwareVersion { get; }

    public override string ToString() => $"{ModelName} ({Id})";
}
