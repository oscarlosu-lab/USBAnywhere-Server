// USBAnywhere Server - Pure Win32 SetupAPI + CfgMgr32 USB device enumerator (zero usbipd.exe)
// Copyright (c) 2025-2026 oscarlosu-lab - https://github.com/oscarlosu-lab/USBAnywhere-Server
// Licensed under GPL v3

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace USBAnywhere.Server.Services;

public sealed record UsbInterfaceDescriptor(
    byte InterfaceClass,
    byte InterfaceSubClass,
    byte InterfaceProtocol);

public sealed record ExportedUsbDescriptor(
    string Path,
    string BusId,
    uint BusNum,
    uint DevNum,
    uint Speed,
    ushort VendorId,
    ushort ProductId,
    ushort BcdDevice,
    byte DeviceClass,
    byte DeviceSubClass,
    byte DeviceProtocol,
    byte ConfigurationValue,
    byte NumConfigurations,
    UsbInterfaceDescriptor[] Interfaces);

public sealed record NativeUsbDeviceInfo(
    string BusId,
    uint BusNumber,
    uint DeviceAddress,
    ushort VendorId,
    ushort ProductId,
    string Revision,
    string Serial,
    string InstanceId,
    string DevicePath,
    string FriendlyName,
    UsbDeviceCategory Category,
    uint PortNumber = 0);

public static class NativeUsbEnumerator
{
    private const uint DIGCF_PRESENT = 0x00000002;
    private const uint DIGCF_ALLCLASSES = 0x00000004;
    private const uint SPDRP_SERVICE = 0x00000004;
    private const uint SPDRP_ADDRESS = 0x0000001C;
    private const uint SPDRP_LOCATION_INFORMATION = 0x0000000D;
    private const uint SPDRP_DEVICEDESC = 0x00000000;
    private const uint SPDRP_FRIENDLYNAME = 0x0000000C;
    private const uint SPDRP_HARDWAREID = 0x00000001;

    private static readonly Regex VidPidRevRegex = new(
        @"VID_([0-9A-F]{4})&PID_([0-9A-F]{4})(?:&REV_([0-9A-F]{4}))?",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex PortRegex = new(
        @"^Port_#(\d+)\.Hub_#(\d+)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static string BuildBusId(uint busNumber, IReadOnlyList<uint> portChain)
    {
        if (busNumber == 0) busNumber = 1;
        if (portChain == null || portChain.Count == 0)
            return $"{busNumber}-1";
        return $"{busNumber}-{string.Join('.', portChain)}";
    }

    /// <summary>Parses the "Port_#0004.Hub_#0005" location that identifies a physical USB port.</summary>
    public static bool TryParseLocation(string? location, out uint hub, out uint port)
    {
        hub = 0;
        port = 0;
        if (string.IsNullOrWhiteSpace(location)) return false;
        var m = PortRegex.Match(location.Trim());
        return m.Success &&
               uint.TryParse(m.Groups[1].Value, out port) &&
               uint.TryParse(m.Groups[2].Value, out hub) &&
               port > 0 && hub > 0;
    }

    public static bool TryParseVidPidRev(string? text, out ushort vid, out ushort pid, out string revision)
    {
        vid = 0;
        pid = 0;
        revision = string.Empty;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var m = VidPidRevRegex.Match(text);
        if (!m.Success) return false;
        vid = ushort.Parse(m.Groups[1].Value, System.Globalization.NumberStyles.HexNumber);
        pid = ushort.Parse(m.Groups[2].Value, System.Globalization.NumberStyles.HexNumber);
        if (m.Groups[3].Success) revision = m.Groups[3].Value.ToUpperInvariant();
        return true;
    }

    public static string ExtractSerialFromInstanceId(string? instanceId)
    {
        if (string.IsNullOrWhiteSpace(instanceId)) return string.Empty;
        int lastSlash = instanceId.LastIndexOf('\\');
        if (lastSlash < 0 || lastSlash + 1 >= instanceId.Length) return string.Empty;
        string tail = instanceId[(lastSlash + 1)..].Trim();
        // Windows prefixes auto-generated container instance IDs with '&'
        return tail.Contains('&') ? string.Empty : tail;
    }

    public static List<NativeUsbDeviceInfo> EnumerateDevices()
    {
        var results = new List<NativeUsbDeviceInfo>();
        if (!OperatingSystem.IsWindows())
            return results;

        var hwMetadata = UsbDescriptorNames.ReadHardwareMetadata();
        IntPtr devInfoSet = SetupDiGetClassDevsW(IntPtr.Zero, "USB", IntPtr.Zero, DIGCF_PRESENT | DIGCF_ALLCLASSES);
        if (devInfoSet == IntPtr.Zero || devInfoSet == new IntPtr(-1))
            return results;

        try
        {
            var seenBusIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var idBuf = new char[512];
            for (uint i = 0; i < 1024; i++)
            {
                var devInfoData = new SP_DEVINFO_DATA { cbSize = Marshal.SizeOf<SP_DEVINFO_DATA>() };
                if (!SetupDiEnumDeviceInfo(devInfoSet, i, ref devInfoData))
                    break;

                if (!SetupDiGetDeviceInstanceIdW(devInfoSet, ref devInfoData, idBuf, idBuf.Length, out _))
                    continue;
                int nul = Array.IndexOf(idBuf, '\0');
                string instanceId = new(idBuf, 0, nul >= 0 ? nul : idBuf.Length);

                // Skip root hubs and composite child interfaces (&MI_xx)
                if (instanceId.Contains("ROOT_HUB", StringComparison.OrdinalIgnoreCase) ||
                    instanceId.Contains("&MI_", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (!TryParseVidPidRev(instanceId, out ushort vid, out ushort pid, out string rev))
                    continue;

                string vidPidKey = $"{vid:X4}:{pid:X4}";
                hwMetadata.TryGetValue(vidPidKey, out var meta);
                string? service = ReadStringProperty(devInfoSet, ref devInfoData, SPDRP_SERVICE);
                if (meta?.UsbClassCategory == UsbDeviceCategory.Hub ||
                    string.Equals(service, "USBHUB", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(service, "USBHUB3", StringComparison.OrdinalIgnoreCase))
                    continue;

                if (rev.Length == 0)
                {
                    string? hwIds = ReadStringProperty(devInfoSet, ref devInfoData, SPDRP_HARDWAREID);
                    if (hwIds != null && TryParseVidPidRev(hwIds, out _, out _, out string hwRev))
                        rev = hwRev;
                }

                uint addr = ReadDwordProperty(devInfoSet, ref devInfoData, SPDRP_ADDRESS);
                string? location = ReadStringProperty(devInfoSet, ref devInfoData, SPDRP_LOCATION_INFORMATION);
                uint busNum = 1;
                uint rootPort = addr > 0 ? addr : i + 1;
                uint physicalPort = 0;
                if (string.IsNullOrEmpty(location))
                    continue;
                if (TryParseLocation(location, out uint parsedHub, out uint parsedPort))
                {
                    rootPort = parsedPort;
                    busNum = parsedHub;
                    physicalPort = parsedPort;
                }

                string busId = BuildBusId(busNum, new[] { rootPort });
                int suffix = 1;
                while (!seenBusIds.Add(busId) && suffix < 128)
                    busId = BuildBusId(busNum, new[] { rootPort, (uint)suffix++ });

                string serial = ExtractSerialFromInstanceId(instanceId);
                string fallbackName = ReadStringProperty(devInfoSet, ref devInfoData, SPDRP_FRIENDLYNAME)
                    ?? ReadStringProperty(devInfoSet, ref devInfoData, SPDRP_DEVICEDESC)
                    ?? vidPidKey;

                string resolvedName = UsbipdService.ResolveUniversalDeviceName(
                    fallbackName, meta, null, vid, pid, ServerUsbIdsService.Shared);

                results.Add(new NativeUsbDeviceInfo(
                    BusId: busId,
                    BusNumber: busNum,
                    DeviceAddress: addr,
                    VendorId: vid,
                    ProductId: pid,
                    Revision: !string.IsNullOrEmpty(meta?.Revision) ? meta.Revision : rev,
                    Serial: serial,
                    InstanceId: instanceId,
                    DevicePath: instanceId,
                    FriendlyName: resolvedName,
                    Category: meta?.UsbClassCategory ?? UsbDeviceCategory.Unknown,
                    PortNumber: physicalPort));
            }
        }
        finally
        {
            SetupDiDestroyDeviceInfoList(devInfoSet);
        }

        results.Sort((a, b) =>
        {
            int cmp = a.BusNumber.CompareTo(b.BusNumber);
            return cmp != 0 ? cmp : a.DeviceAddress.CompareTo(b.DeviceAddress);
        });
        return results;
    }

    /// <summary>Uses the details read from the hub; the category-based guess is only a last resort.</summary>
    public static ExportedUsbDescriptor BuildExportedDescriptor(NativeUsbDeviceInfo dev, UsbHubDeviceDetails? live = null)
    {
        if (live != null)
        {
            return new ExportedUsbDescriptor(
                Path: $"/sys/devices/usb/{dev.BusId}",
                BusId: dev.BusId,
                BusNum: dev.BusNumber,
                DevNum: dev.PortNumber,
                Speed: live.LinuxSpeed,
                VendorId: live.VendorId,
                ProductId: live.ProductId,
                BcdDevice: live.BcdDevice,
                DeviceClass: live.DeviceClass,
                DeviceSubClass: live.DeviceSubClass,
                DeviceProtocol: live.DeviceProtocol,
                ConfigurationValue: live.ConfigurationValue,
                NumConfigurations: live.NumConfigurations,
                Interfaces: live.Interfaces);
        }

        ushort bcdDevice = 0x0100;
        if (!string.IsNullOrWhiteSpace(dev.Revision) &&
            ushort.TryParse(dev.Revision, System.Globalization.NumberStyles.HexNumber, null, out ushort parsedBcd))
        {
            bcdDevice = parsedBcd;
        }

        uint devNum = dev.DeviceAddress > 0 ? dev.DeviceAddress : 1u;
        UsbInterfaceDescriptor iface = dev.Category switch
        {
            UsbDeviceCategory.Keyboard => new(0x03, 0x01, 0x01),
            UsbDeviceCategory.Mouse => new(0x03, 0x01, 0x02),
            UsbDeviceCategory.Hid => new(0x03, 0x00, 0x00),
            UsbDeviceCategory.Audio or UsbDeviceCategory.Headset or UsbDeviceCategory.Microphone => new(0x01, 0x00, 0x00),
            UsbDeviceCategory.Camera => new(0x0E, 0x00, 0x00),
            UsbDeviceCategory.Storage => new(0x08, 0x06, 0x50),
            UsbDeviceCategory.Printer => new(0x07, 0x01, 0x02),
            UsbDeviceCategory.Bluetooth => new(0xE0, 0x01, 0x01),
            UsbDeviceCategory.Serial => new(0x02, 0x02, 0x01),
            _ => new(0xFF, 0x00, 0x00)
        };

        return new ExportedUsbDescriptor(
            Path: $"/sys/devices/usb/{dev.BusId}",
            BusId: dev.BusId,
            BusNum: dev.BusNumber > 0 ? dev.BusNumber : 1u,
            DevNum: devNum,
            Speed: 3u, // High-Speed fallback
            VendorId: dev.VendorId,
            ProductId: dev.ProductId,
            BcdDevice: bcdDevice,
            DeviceClass: 0x00,
            DeviceSubClass: 0x00,
            DeviceProtocol: 0x00,
            ConfigurationValue: 1,
            NumConfigurations: 1,
            Interfaces: new[] { iface });
    }

    private static uint ReadDwordProperty(IntPtr set, ref SP_DEVINFO_DATA data, uint property)
    {
        var buf = new byte[4];
        return SetupDiGetDeviceRegistryPropertyW(set, ref data, property, out _, buf, (uint)buf.Length, out _)
            ? BitConverter.ToUInt32(buf, 0)
            : 0u;
    }

    private static string? ReadStringProperty(IntPtr set, ref SP_DEVINFO_DATA data, uint property)
    {
        SetupDiGetDeviceRegistryPropertyW(set, ref data, property, out _, null, 0, out uint required);
        if (required <= 2 || required > 8192) return null;
        var buf = new byte[required];
        if (!SetupDiGetDeviceRegistryPropertyW(set, ref data, property, out _, buf, required, out _))
            return null;
        string text = Encoding.Unicode.GetString(buf);
        int end = text.IndexOf('\0');
        return end >= 0 ? text[..end] : text;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SP_DEVINFO_DATA
    {
        public int cbSize;
        public Guid ClassGuid;
        public uint DevInst;
        public IntPtr Reserved;
    }

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    private static extern IntPtr SetupDiGetClassDevsW(IntPtr classGuid, string? enumerator, IntPtr hwndParent, uint flags);

    [DllImport("setupapi.dll", SetLastError = true, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiEnumDeviceInfo(IntPtr deviceInfoSet, uint memberIndex, ref SP_DEVINFO_DATA deviceInfoData);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiGetDeviceInstanceIdW(
        IntPtr deviceInfoSet,
        ref SP_DEVINFO_DATA deviceInfoData,
        char[] deviceInstanceId,
        int deviceInstanceIdSize,
        out int requiredSize);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiGetDeviceRegistryPropertyW(
        IntPtr deviceInfoSet,
        ref SP_DEVINFO_DATA deviceInfoData,
        uint property,
        out uint propertyRegDataType,
        byte[]? propertyBuffer,
        uint propertyBufferSize,
        out uint requiredSize);

    [DllImport("setupapi.dll", SetLastError = true, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiDestroyDeviceInfoList(IntPtr deviceInfoSet);
}
