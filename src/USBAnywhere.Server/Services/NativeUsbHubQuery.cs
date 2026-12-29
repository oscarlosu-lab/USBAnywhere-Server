// USBAnywhere Server - Live USB device details read from the parent hub
// Copyright (c) 2025-2026 oscarlosu-lab - https://github.com/oscarlosu-lab/USBAnywhere-Server
// Licensed under GPL v3

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace USBAnywhere.Server.Services;

public sealed record UsbHubDeviceDetails(
    uint LinuxSpeed,
    ushort VendorId,
    ushort ProductId,
    ushort BcdDevice,
    byte DeviceClass,
    byte DeviceSubClass,
    byte DeviceProtocol,
    byte ConfigurationValue,
    byte NumConfigurations,
    UsbInterfaceDescriptor[] Interfaces);

/// <summary>
/// Asks the parent hub for the real bus speed and descriptors of a device. The client plugs its virtual device
/// at the advertised speed, so guessing it breaks low/full-speed devices. Read-only; needs no elevation.
/// </summary>
public static class NativeUsbHubQuery
{
    public const uint IOCTL_USB_HUB_CYCLE_PORT = 0x00220444;
    private const uint IOCTL_USB_GET_DESCRIPTOR_FROM_NODE_CONNECTION = 0x00220410;
    private const uint IOCTL_USB_GET_NODE_CONNECTION_INFORMATION_EX = 0x00220448;
    private const uint IOCTL_USB_GET_NODE_CONNECTION_INFORMATION_EX_V2 = 0x0022045C;
    private const int ConnectionInfoSize = 35;
    private const int MaxPipes = 32;
    private const int PipeInfoSize = 11;
    private const int DescriptorRequestSize = 12;
    private static readonly Guid HubInterfaceGuid = new("F18A0E88-C30C-11D0-8815-00A0C906BED8");

    /// <summary>Windows USB_DEVICE_SPEED plus the EX_V2 SuperSpeed flag, as Linux usb_device_speed.</summary>
    public static uint ToLinuxSpeed(byte windowsSpeed, bool superSpeed) => superSpeed ? 5u : windowsSpeed switch
    {
        0 => 1u,
        1 => 2u,
        2 => 3u,
        3 => 5u,
        _ => 0u
    };

    public static UsbInterfaceDescriptor[] ParseInterfaces(ReadOnlySpan<byte> config)
    {
        var result = new List<UsbInterfaceDescriptor>();
        for (int pos = 0; pos + 2 <= config.Length;)
        {
            int length = config[pos];
            if (length < 2 || pos + length > config.Length) break;
            if (config[pos + 1] == 0x04 && length >= 9 && config[pos + 3] == 0)
                result.Add(new UsbInterfaceDescriptor(config[pos + 5], config[pos + 6], config[pos + 7]));
            pos += length;
        }
        return result.ToArray();
    }

    /// <summary>Returns null when the device is gone, captured, or its hub cannot be queried.</summary>
    public static UsbHubDeviceDetails? TryQuery(NativeUsbDeviceInfo device)
    {
        if (!OperatingSystem.IsWindows() || device.PortNumber == 0)
            return null;
        try
        {
            string? hubPath = FindHubPath(device.InstanceId);
            if (hubPath == null) return null;
            using var hub = VBoxUsbWin32.CreateFileW(
                hubPath,
                VBoxUsbWin32.GENERIC_WRITE,
                VBoxUsbWin32.FILE_SHARE_READ | VBoxUsbWin32.FILE_SHARE_WRITE,
                IntPtr.Zero,
                VBoxUsbWin32.OPEN_EXISTING,
                0,
                IntPtr.Zero);
            return hub.IsInvalid ? null : Query(hub, device);
        }
        catch
        {
            return null;
        }
    }

    private static UsbHubDeviceDetails? Query(SafeFileHandle hub, NativeUsbDeviceInfo device)
    {
        var info = new byte[ConnectionInfoSize + (MaxPipes * PipeInfoSize)];
        BinaryPrimitives.WriteUInt32LittleEndian(info, device.PortNumber);
        if (!Ioctl(hub, IOCTL_USB_GET_NODE_CONNECTION_INFORMATION_EX, info))
            return null;

        var descriptor = info.AsSpan(4, 18);
        ushort vid = BinaryPrimitives.ReadUInt16LittleEndian(descriptor.Slice(8, 2));
        ushort pid = BinaryPrimitives.ReadUInt16LittleEndian(descriptor.Slice(10, 2));
        if (vid != device.VendorId || pid != device.ProductId)
            return null; // another device took over the port in the meantime

        var v2 = new byte[16];
        BinaryPrimitives.WriteUInt32LittleEndian(v2, device.PortNumber);
        BinaryPrimitives.WriteUInt32LittleEndian(v2.AsSpan(4), 16u);
        BinaryPrimitives.WriteUInt32LittleEndian(v2.AsSpan(8), 7u); // USB 1.1 | 2.0 | 3.0
        bool superSpeed = Ioctl(hub, IOCTL_USB_GET_NODE_CONNECTION_INFORMATION_EX_V2, v2)
            && (v2[8] & 0x04) != 0
            && (v2[12] & 0x05) != 0; // operating at SuperSpeed or SuperSpeedPlus

        return new UsbHubDeviceDetails(
            ToLinuxSpeed(info[23], superSpeed),
            vid,
            pid,
            BinaryPrimitives.ReadUInt16LittleEndian(descriptor.Slice(12, 2)),
            descriptor[4],
            descriptor[5],
            descriptor[6],
            info[22],
            descriptor[17],
            ReadInterfaces(hub, device.PortNumber));
    }

    private static UsbInterfaceDescriptor[] ReadInterfaces(SafeFileHandle hub, uint port)
    {
        var head = ReadConfiguration(hub, port, 9);
        if (head == null) return Array.Empty<UsbInterfaceDescriptor>();
        ushort total = BinaryPrimitives.ReadUInt16LittleEndian(head.AsSpan(2, 2));
        var full = total > 9 ? ReadConfiguration(hub, port, total) : null;
        return full == null ? Array.Empty<UsbInterfaceDescriptor>() : ParseInterfaces(full);
    }

    private static byte[]? ReadConfiguration(SafeFileHandle hub, uint port, ushort length)
    {
        var buf = new byte[DescriptorRequestSize + length];
        BinaryPrimitives.WriteUInt32LittleEndian(buf, port);
        buf[4] = 0x80;
        buf[5] = 0x06;
        BinaryPrimitives.WriteUInt16LittleEndian(buf.AsSpan(6), 0x0200);
        BinaryPrimitives.WriteUInt16LittleEndian(buf.AsSpan(10), length);
        return Ioctl(hub, IOCTL_USB_GET_DESCRIPTOR_FROM_NODE_CONNECTION, buf) ? buf[DescriptorRequestSize..] : null;
    }

    private static bool Ioctl(SafeFileHandle handle, uint code, byte[] buffer)
    {
        var pin = GCHandle.Alloc(buffer, GCHandleType.Pinned);
        try
        {
            IntPtr ptr = pin.AddrOfPinnedObject();
            return VBoxUsbWin32.DeviceIoControl(
                handle, code, ptr, (uint)buffer.Length, ptr, (uint)buffer.Length, out _, IntPtr.Zero);
        }
        finally
        {
            pin.Free();
        }
    }

    internal static bool TryCyclePort(string hubPath, uint portNumber, out int win32Error)
    {
        if (!OperatingSystem.IsWindows() || string.IsNullOrWhiteSpace(hubPath) || portNumber == 0)
        {
            win32Error = 87;
            return false;
        }
        using var hub = VBoxUsbWin32.CreateFileW(
            hubPath,
            VBoxUsbWin32.GENERIC_WRITE,
            VBoxUsbWin32.FILE_SHARE_READ | VBoxUsbWin32.FILE_SHARE_WRITE,
            IntPtr.Zero,
            VBoxUsbWin32.OPEN_EXISTING,
            0,
            IntPtr.Zero);
        if (hub.IsInvalid)
        {
            win32Error = Marshal.GetLastWin32Error();
            return false;
        }
        // USB_CYCLE_PORT_PARAMS is { ULONG ConnectionIndex; ULONG StatusReturned; } (8 bytes on Windows).
        var buf = new byte[8];
        BinaryPrimitives.WriteUInt32LittleEndian(buf, portNumber);
        bool ok = Ioctl(hub, IOCTL_USB_HUB_CYCLE_PORT, buf);
        win32Error = ok ? 0 : Marshal.GetLastWin32Error();
        return ok;
    }

    private static readonly string[] LpmErrataControllerTokens =
    {
        "VEN_1912&DEV_0013", // Renesas uPD720200
        "VEN_1912&DEV_0014", // Renesas uPD720201
        "VEN_1912&DEV_0015", // Renesas uPD720202
        "VEN_1B6F&DEV_7023", // Etron EJ168
        "VEN_1B6F&DEV_7052", // Etron EJ188
        "VEN_1B73&DEV_1000", // Fresco Logic FL1000
        "VEN_1B73&DEV_1100", // Fresco Logic FL1100
        "VEN_1106&DEV_3432", // VIA VL800
        "VEN_1106&DEV_3483", // VIA VL805
        "VEN_1B21&DEV_1042"  // ASMedia ASM1042
    };

    /// <summary>
    /// Walks the PnP device tree upward to find the PCI USB host controller instance ID.
    /// Read-only; returns null on non-Windows or if the ancestor chain has no PCI node.
    /// </summary>
    public static string? FindHostControllerInstanceId(string instanceId)
    {
        if (!OperatingSystem.IsWindows() || string.IsNullOrWhiteSpace(instanceId))
            return null;
        if (CM_Locate_DevNodeW(out uint node, instanceId, 0) != 0)
            return null;

        var idBuf = new char[400];
        for (int depth = 0; depth < 8; depth++)
        {
            if (CM_Get_Parent(out uint parent, node, 0) != 0)
                return null;
            if (CM_Get_Device_IDW(parent, idBuf, idBuf.Length, 0) != 0)
                return null;
            string parentId = ReadZ(idBuf);
            if (parentId.StartsWith("PCI\\", StringComparison.OrdinalIgnoreCase))
                return parentId;
            node = parent;
        }
        return null;
    }

    /// <summary>
    /// Identifies legacy/add-in xHCI controllers known to drop SuperSpeed links on U1/U2 idle timeouts under USBHUB3.
    /// Intel and AMD integrated controllers return false.
    /// </summary>
    public static bool IsLpmErrataHostController(string? controllerInstanceId)
    {
        if (string.IsNullOrWhiteSpace(controllerInstanceId) ||
            !controllerInstanceId.StartsWith("PCI\\", StringComparison.OrdinalIgnoreCase))
            return false;

        foreach (string token in LpmErrataControllerTokens)
        {
            if (controllerInstanceId.Contains(token, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    internal static string? FindHubPath(string instanceId)
    {
        if (CM_Locate_DevNodeW(out uint node, instanceId, 0) != 0 || CM_Get_Parent(out uint parent, node, 0) != 0)
            return null;
        var id = new char[400];
        if (CM_Get_Device_IDW(parent, id, id.Length, 0) != 0)
            return null;
        Guid guid = HubInterfaceGuid;
        var list = new char[2048];
        if (CM_Get_Device_Interface_ListW(ref guid, ReadZ(id), list, list.Length, 0) != 0)
            return null;
        string path = ReadZ(list);
        return path.Length == 0 ? null : path;
    }

    private static string ReadZ(char[] buffer)
    {
        int end = Array.IndexOf(buffer, '\0');
        return new string(buffer, 0, end >= 0 ? end : buffer.Length);
    }

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int CM_Locate_DevNodeW(out uint devInst, string deviceId, uint flags);

    [DllImport("cfgmgr32.dll", ExactSpelling = true)]
    private static extern int CM_Get_Parent(out uint parent, uint devInst, uint flags);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int CM_Get_Device_IDW(uint devInst, [Out] char[] buffer, int length, uint flags);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int CM_Get_Device_Interface_ListW(
        ref Guid interfaceClass, string deviceId, [Out] char[] buffer, int length, uint flags);
}
