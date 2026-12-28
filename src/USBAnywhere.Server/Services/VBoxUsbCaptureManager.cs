// USBAnywhere Server - Native VBoxUSBMon capture & VBoxUSB interface lifecycle manager
// Copyright (c) 2025-2026 oscarlosu-lab - https://github.com/oscarlosu-lab/USBAnywhere-Server
// Licensed under GPL v3

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace USBAnywhere.Server.Services;

/// <summary>A device currently owned by VBoxUSB.sys, located by the physical port it is plugged into.</summary>
public sealed record VBoxUsbInterfaceInfo(string Path, uint HubNumber, uint PortNumber);

public sealed class VBoxUsbCaptureManager : IDisposable
{
    public static readonly Guid GuidClassVBoxUsb = new("00873FDF-CAFE-80EE-AA5E-00C04FB1720B");

    private const uint DIGCF_PRESENT = 0x00000002;
    private const uint DIGCF_DEVICEINTERFACE = 0x00000010;
    private const int CapturePollIntervalMs = 100;
    private const int CaptureTimeoutMs = 10000;
    private const int ReleaseTimeoutMs = 3000;
    private const uint SPDRP_LOCATION_INFORMATION = 0x0000000D;

    private readonly object _lock = new();
    private readonly Action<string>? _log;
    private VBoxUsbMonClient? _monitor;
    private bool _disposed;

    public VBoxUsbCaptureManager(Action<string>? log = null)
    {
        _log = log;
    }

    /// <summary>
    /// Builds the capture filter for one physical port. The port keeps an identical twin device from being
    /// captured too. The Windows instance serial is deliberately not used: Windows upper-cases it, while the
    /// driver compares it case-sensitively with the raw USB string descriptor.
    /// </summary>
    public static VBoxUsbIoctl.USBFILTER BuildCaptureFilter(NativeUsbDeviceInfo device)
    {
        if (device.PortNumber is 0 or > byte.MaxValue)
            throw new InvalidOperationException($"Device {device.BusId} has no usable physical port number.");

        ushort? bcdDevice = ushort.TryParse(device.Revision, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ushort rev)
            ? rev
            : null;
        return VBoxUsbFilterBuilder.CreateCaptureFilter(
            device.VendorId,
            device.ProductId,
            bcdDevice: bcdDevice,
            portNumber: (ushort)device.PortNumber);
    }

    /// <summary>
    /// Finds the captured interface on the device's own port. Captured devices enumerate as 80EE:CAFE, so
    /// their original VID/PID can never be used to tell them apart.
    /// </summary>
    public static VBoxUsbInterfaceInfo? FindInterfaceFor(IEnumerable<VBoxUsbInterfaceInfo> interfaces, NativeUsbDeviceInfo device) =>
        interfaces.FirstOrDefault(i => i.HubNumber == device.BusNumber && i.PortNumber == device.PortNumber);

    public static List<VBoxUsbInterfaceInfo> EnumerateVBoxUsbInterfaces()
    {
        var paths = new List<VBoxUsbInterfaceInfo>();
        if (!OperatingSystem.IsWindows())
            return paths;

        Guid classGuid = GuidClassVBoxUsb;
        IntPtr infoSet = SetupDiGetClassDevsW(ref classGuid, null, IntPtr.Zero, DIGCF_PRESENT | DIGCF_DEVICEINTERFACE);
        if (infoSet == IntPtr.Zero || infoSet == new IntPtr(-1))
            return paths;

        try
        {
            for (uint index = 0; index < 256; index++)
            {
                var ifData = new SP_DEVICE_INTERFACE_DATA { cbSize = Marshal.SizeOf<SP_DEVICE_INTERFACE_DATA>() };
                if (!SetupDiEnumDeviceInterfaces(infoSet, IntPtr.Zero, ref classGuid, index, ref ifData))
                    break;

                SetupDiGetDeviceInterfaceDetailW(infoSet, ref ifData, IntPtr.Zero, 0, out uint required, IntPtr.Zero);
                if (required < 8 || required > 4096)
                    continue;

                IntPtr detailPtr = Marshal.AllocHGlobal((int)required);
                try
                {
                    Marshal.WriteInt32(detailPtr, IntPtr.Size == 8 ? 8 : 6);
                    var devInfo = new SP_DEVINFO_DATA { cbSize = Marshal.SizeOf<SP_DEVINFO_DATA>() };
                    if (SetupDiGetDeviceInterfaceDetailW(infoSet, ref ifData, detailPtr, required, out _, ref devInfo))
                    {
                        string? path = Marshal.PtrToStringUni(detailPtr + 4);
                        if (!string.IsNullOrWhiteSpace(path) &&
                            NativeUsbEnumerator.TryParseLocation(ReadLocation(infoSet, ref devInfo), out uint hub, out uint port))
                        {
                            paths.Add(new VBoxUsbInterfaceInfo(path, hub, port));
                        }
                    }
                }
                finally
                {
                    Marshal.FreeHGlobal(detailPtr);
                }
            }
        }
        finally
        {
            SetupDiDestroyDeviceInfoList(infoSet);
        }

        return paths;
    }

    private VBoxUsbMonClient GetOrOpenMonitor()
    {
        lock (_lock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_monitor == null)
                _monitor = VBoxUsbMonClient.Open();
            return _monitor;
        }
    }

    public async Task<IUsbDeviceTransport?> CaptureAndOpenAsync(NativeUsbDeviceInfo device, CancellationToken ct)
    {
        if (!OperatingSystem.IsWindows())
            return null;

        VBoxUsbMonClient mon;
        try
        {
            mon = GetOrOpenMonitor();
        }
        catch (Exception ex)
        {
            _log?.Invoke($"Failed to open VBoxUSBMon monitor: {ex.Message}");
            return null;
        }

        UIntPtr filterId = UIntPtr.Zero;
        try
        {
            filterId = mon.AddFilter(BuildCaptureFilter(device));
            mon.RunFilters();

            var deadline = DateTime.UtcNow.AddMilliseconds(CaptureTimeoutMs);
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                var match = FindInterfaceFor(EnumerateVBoxUsbInterfaces(), device);
                if (match != null)
                {
                    try
                    {
                        var client = VBoxUsbDeviceClient.Open(match.Path);
                        return new CapturedVBoxTransport(client, () => Release(mon, filterId, device));
                    }
                    catch (Win32Exception) when (DateTime.UtcNow < deadline)
                    {
                        // The interface is still settling after the port was cycled.
                    }
                }
                else if (DateTime.UtcNow >= deadline)
                {
                    _log?.Invoke($"Timed out waiting for VBoxUSB capture of {device.BusId} ({device.VendorId:X4}:{device.ProductId:X4}).");
                    Release(mon, filterId, device);
                    return null;
                }

                await Task.Delay(CapturePollIntervalMs, ct).ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            if (ex is not OperationCanceledException)
                _log?.Invoke($"VBoxUSB capture error for {device.BusId}: {ex.Message}");
            if (filterId != UIntPtr.Zero)
                Release(mon, filterId, device);
            return null;
        }
    }

    /// <summary>Drops the filter and waits until the port is back with its host driver, so a re-attach starts clean.</summary>
    private static void Release(VBoxUsbMonClient mon, UIntPtr filterId, NativeUsbDeviceInfo device)
    {
        ReleaseFilterQuietly(mon, filterId);
        var deadline = DateTime.UtcNow.AddMilliseconds(ReleaseTimeoutMs);
        while (DateTime.UtcNow < deadline && FindInterfaceFor(EnumerateVBoxUsbInterfaces(), device) != null)
            Thread.Sleep(CapturePollIntervalMs);
    }

    private static string? ReadLocation(IntPtr infoSet, ref SP_DEVINFO_DATA devInfo)
    {
        var buf = new byte[512];
        if (!SetupDiGetDeviceRegistryPropertyW(infoSet, ref devInfo, SPDRP_LOCATION_INFORMATION, out _, buf, (uint)buf.Length, out _))
            return null;
        string text = Encoding.Unicode.GetString(buf);
        int end = text.IndexOf('\0');
        return end >= 0 ? text[..end] : text;
    }

    private static void ReleaseFilterQuietly(VBoxUsbMonClient mon, UIntPtr filterId)
    {
        try { mon.RemoveFilter(filterId); } catch { }
        try { mon.RunFilters(); } catch { }
    }

    public void Dispose()
    {
        VBoxUsbMonClient? mon;
        lock (_lock)
        {
            if (_disposed) return;
            _disposed = true;
            mon = _monitor;
            _monitor = null;
        }
        try { mon?.Dispose(); } catch { }
    }

    private sealed class CapturedVBoxTransport : IUsbDeviceTransport
    {
        private readonly VBoxUsbDeviceClient _client;
        private readonly Action _release;
        private int _disposed;

        public CapturedVBoxTransport(VBoxUsbDeviceClient client, Action release)
        {
            _client = client;
            _release = release;
        }

        public Task<UsbUrbResult> SubmitUrbAsync(UsbUrbRequest request, CancellationToken ct) =>
            _client.SubmitUrbAsync(request, ct);

        public Task<bool> CancelEndpointAsync(byte endpointAddress, CancellationToken ct) =>
            _client.CancelEndpointAsync(endpointAddress, ct);

        public Task<bool> SetConfigurationAsync(byte configurationValue, CancellationToken ct) =>
            _client.SetConfigurationAsync(configurationValue, ct);

        public Task<bool> SelectInterfaceAsync(byte interfaceNumber, byte alternateSetting, CancellationToken ct) =>
            _client.SelectInterfaceAsync(interfaceNumber, alternateSetting, ct);

        public Task<bool> ClearEndpointHaltAsync(byte endpointAddress, CancellationToken ct) =>
            _client.ClearEndpointHaltAsync(endpointAddress, ct);

        public Task<bool> ResetDeviceAsync(CancellationToken ct) =>
            _client.ResetDeviceAsync(ct);

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
                return;
            try { _client.Dispose(); } catch { }
            _release();
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SP_DEVICE_INTERFACE_DATA
    {
        public int cbSize;
        public Guid InterfaceClassGuid;
        public uint Flags;
        public IntPtr Reserved;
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
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiGetDeviceInterfaceDetailW(
        IntPtr deviceInfoSet,
        ref SP_DEVICE_INTERFACE_DATA deviceInterfaceData,
        IntPtr deviceInterfaceDetailData,
        uint deviceInterfaceDetailDataSize,
        out uint requiredSize,
        ref SP_DEVINFO_DATA deviceInfoData);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiGetDeviceRegistryPropertyW(
        IntPtr deviceInfoSet,
        ref SP_DEVINFO_DATA deviceInfoData,
        uint property,
        out uint propertyRegDataType,
        byte[] propertyBuffer,
        uint propertyBufferSize,
        out uint requiredSize);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    private static extern IntPtr SetupDiGetClassDevsW(
        ref Guid classGuid,
        string? enumerator,
        IntPtr hwndParent,
        uint flags);

    [DllImport("setupapi.dll", SetLastError = true, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiEnumDeviceInterfaces(
        IntPtr deviceInfoSet,
        IntPtr deviceInfoData,
        ref Guid interfaceClassGuid,
        uint memberIndex,
        ref SP_DEVICE_INTERFACE_DATA deviceInterfaceData);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiGetDeviceInterfaceDetailW(
        IntPtr deviceInfoSet,
        ref SP_DEVICE_INTERFACE_DATA deviceInterfaceData,
        IntPtr deviceInterfaceDetailData,
        uint deviceInterfaceDetailDataSize,
        out uint requiredSize,
        IntPtr deviceInfoData);

    [DllImport("setupapi.dll", SetLastError = true, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiDestroyDeviceInfoList(IntPtr deviceInfoSet);
}
