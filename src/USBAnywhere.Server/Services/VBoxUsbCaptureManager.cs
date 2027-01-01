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
public sealed record VBoxUsbInterfaceInfo(string Path, uint HubNumber, uint PortNumber, string InstanceId = "");

public sealed class VBoxUsbCaptureManager : IDisposable
{
    public static readonly Guid GuidClassVBoxUsb = new("00873FDF-CAFE-80EE-AA5E-00C04FB1720B");

    public const uint CmRemoveUiNotOk = 0x00000001;
    public const uint CmRemoveNoRestart = 0x00000002;
    public const uint CmRemoveFlags = CmRemoveUiNotOk | CmRemoveNoRestart;
    public const uint CmSetupDevnodeReady = 0x00000000;
    internal const int CrSuccess = 0x00000000;
    internal const int CrRemoveVetoed = 0x00000017;
    internal const int CrAccessDenied = 0x00000033;

    private const uint DIGCF_PRESENT = 0x00000002;
    private const uint DIGCF_DEVICEINTERFACE = 0x00000010;
    private const int CapturePollIntervalMs = 100;
    private const int CaptureTimeoutMs = 10000;
    private const int ReleaseTimeoutMs = 3000;
    private const int PortCycleSettleMs = 100;
    private const int VetoAttempts = 3;
    private const int VetoRetryDelayMs = 500;
    private const int VetoRetryWindowMs = 3000;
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
    public static VBoxUsbIoctl.USBFILTER BuildCaptureFilter(NativeUsbDeviceInfo device, UsbHubDeviceDetails? hubDetails = null)
    {
        if (device.PortNumber is 0 or > byte.MaxValue)
            throw new InvalidOperationException($"Device {device.BusId} has no usable physical port number.");

        ushort? bcdDevice = hubDetails?.BcdDevice
            ?? (ushort.TryParse(device.Revision, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ushort rev)
                ? rev
                : null);
        return VBoxUsbFilterBuilder.CreateCaptureFilter(
            device.VendorId,
            device.ProductId,
            bcdDevice: bcdDevice,
            portNumber: (ushort)device.PortNumber,
            deviceClass: hubDetails?.DeviceClass,
            deviceSubClass: hubDetails?.DeviceSubClass,
            deviceProtocol: hubDetails?.DeviceProtocol);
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
                            string instanceId = ReadInstanceId(infoSet, ref devInfo);
                            paths.Add(new VBoxUsbInterfaceInfo(path, hub, port, instanceId));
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
                _monitor = OpenStartingDriver(VBoxUsbMonClient.Open, NativeVBoxDriverInstaller.TryStartVBoxUsbMonService);
            return _monitor;
        }
    }

    /// <summary>
    /// Opens the capture driver. When its device does not exist yet (the driver is installed but stopped, as after
    /// a reboot), starts the driver and tries once more.
    /// </summary>
    public static T OpenStartingDriver<T>(Func<T> open, Func<bool> startDriver)
    {
        const int errorFileNotFound = 2;
        try
        {
            return open();
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == errorFileNotFound && startDriver())
        {
            return open();
        }
    }

    /// <summary>
    /// Only SuperSpeed (USB 3.0+) devices behind xHCI controllers with known U1/U2 idle-drop errata
    /// need an idle keep-alive. Low/Full/High-Speed devices (joysticks, HID, audio, printers) and
    /// Intel/AMD controllers are never touched.
    /// </summary>
    public static bool ShouldEnableSuperSpeedIdleKeepAlive(uint linuxSpeed, string? controllerInstanceId) =>
        linuxSpeed >= 5u && NativeUsbHubQuery.IsLpmErrataHostController(controllerInstanceId);

    /// <summary>
    /// Runs <paramref name="attempt"/> again while Windows vetoes the removal: many programs only hold a device
    /// open for a moment. Any other result is returned at once, and so is a veto that Windows took longer than
    /// <paramref name="windowMs"/> to decide: it already waited for the program, and the client is waiting for us.
    /// </summary>
    public static async Task<int> RetryWhileVetoedAsync(Func<int> attempt, int attempts, int delayMs, CancellationToken ct, int windowMs = VetoRetryWindowMs)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        int result = attempt();
        for (int i = 1; i < attempts && result == CrRemoveVetoed && clock.ElapsedMilliseconds < windowMs; i++)
        {
            await Task.Delay(delayMs, ct).ConfigureAwait(false);
            result = attempt();
        }
        return result;
    }

    /// <exception cref="UsbCaptureException">The device cannot be taken from this PC for a reason the owner can fix.</exception>
    public async Task<IUsbDeviceTransport?> CaptureAndOpenAsync(
        NativeUsbDeviceInfo device,
        CancellationToken ct,
        UsbHubDeviceDetails? hubDetails = null)
    {
        if (!OperatingSystem.IsWindows())
            return null;

        if (!UsbipdService.IsRunningAsAdmin())
        {
            throw new UsbCaptureException(UsbCaptureFailure.NeedsAdministrator,
                $"Cannot capture {device.BusId}: Administrator privileges are required on Windows to switch USB drivers. Click the USER badge to restart as Administrator.");
        }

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

        string? hostControllerId = NativeUsbHubQuery.FindHostControllerInstanceId(device.InstanceId);
        bool useSuperSpeedKeepAlive = ShouldEnableSuperSpeedIdleKeepAlive(hubDetails?.LinuxSpeed ?? 0u, hostControllerId);

        uint devInst = 0;
        string? hubPath = null;
        string? restartErr = null;
        int restart = await RetryWhileVetoedAsync(
            () => BeginDeviceRestart(device.InstanceId, out devInst, out hubPath, out restartErr),
            VetoAttempts, VetoRetryDelayMs, ct).ConfigureAwait(false);
        if (restart != CrSuccess)
        {
            string reason = $"Cannot capture {device.BusId}: {restartErr}";
            if (restart == CrRemoveVetoed)
                throw new UsbCaptureException(UsbCaptureFailure.InUseOnHost, reason);
            _log?.Invoke(reason);
            return null;
        }

        UIntPtr filterId = UIntPtr.Zero;
        try
        {
            try
            {
                filterId = mon.AddFilter(BuildCaptureFilter(device, hubDetails));
            }
            finally
            {
                FinishDeviceRestart(devInst, hubPath, device.PortNumber);
            }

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
                        IUsbDeviceTransport transport = new CapturedVBoxTransport(
                            client,
                            () => Release(mon, filterId, device, match.InstanceId, hubPath));
                        if (useSuperSpeedKeepAlive)
                        {
                            _log?.Invoke($"Enabling SuperSpeed idle keep-alive for {device.BusId} ({hostControllerId}).");
                            transport = new SuperSpeedIdleKeepAliveTransport(transport);
                        }
                        return transport;
                    }
                    catch (Win32Exception) when (DateTime.UtcNow < deadline)
                    {
                        // The interface is still settling after the port was cycled.
                    }
                }
                else if (DateTime.UtcNow >= deadline)
                {
                    _log?.Invoke($"Timed out waiting for VBoxUSB capture of {device.BusId} ({device.VendorId:X4}:{device.ProductId:X4}).");
                    Release(mon, filterId, device, null, hubPath);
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
                Release(mon, filterId, device, null, hubPath);
            return null;
        }
    }

    private static int BeginDeviceRestart(string instanceId, out uint devInst, out string? hubPath, out string? error)
    {
        devInst = 0;
        error = null;
        hubPath = NativeUsbHubQuery.FindHubPath(instanceId);

        int cr = CM_Locate_DevNodeW(out devInst, instanceId, 0);
        if (cr != CrSuccess)
        {
            error = $"CM_Locate_DevNodeW failed (CR=0x{cr:X}).";
            return cr;
        }

        var vetoBuf = new char[260];
        cr = CM_Query_And_Remove_SubTreeW(devInst, out uint vetoType, vetoBuf, (uint)vetoBuf.Length, CmRemoveFlags);
        if (cr == CrRemoveVetoed)
        {
            int nul = Array.IndexOf(vetoBuf, '\0');
            string vetoName = new(vetoBuf, 0, nul >= 0 ? nul : vetoBuf.Length);
            error = $"Device is currently in use on the host (veto type {vetoType}: {vetoName}). Close applications using it and retry.";
            return cr;
        }
        if (cr == CrAccessDenied)
        {
            error = "Administrator privileges are required to capture or release USB devices (CR_ACCESS_DENIED). Restart Server as Administrator.";
            return cr;
        }
        if (cr != CrSuccess)
        {
            error = $"CM_Query_And_Remove_SubTreeW failed (CR=0x{cr:X}).";
        }
        return cr;
    }

    private void FinishDeviceRestart(uint devInst, string? hubPath, uint portNumber)
    {
        Thread.Sleep(PortCycleSettleMs);
        if (!string.IsNullOrEmpty(hubPath) && portNumber > 0)
        {
            if (!NativeUsbHubQuery.TryCyclePort(hubPath, portNumber, out int err))
                _log?.Invoke($"USB hub port cycle returned Win32 error {err} on port {portNumber}.");
        }
        if (devInst != 0)
            _ = CM_Setup_DevNode(devInst, CmSetupDevnodeReady);
    }

    /// <summary>Drops the filter and restarts the device back onto its host driver.</summary>
    private void Release(
        VBoxUsbMonClient mon,
        UIntPtr filterId,
        NativeUsbDeviceInfo device,
        string? capturedInstanceId,
        string? fallbackHubPath)
    {
        string? instId = !string.IsNullOrWhiteSpace(capturedInstanceId)
            ? capturedInstanceId
            : FindInterfaceFor(EnumerateVBoxUsbInterfaces(), device)?.InstanceId;

        if (!string.IsNullOrWhiteSpace(instId) &&
            BeginDeviceRestart(instId, out uint vboxDevInst, out string? vboxHubPath, out _) == CrSuccess)
        {
            try { mon.RemoveFilter(filterId); } catch { }
            finally { FinishDeviceRestart(vboxDevInst, vboxHubPath ?? fallbackHubPath, device.PortNumber); }
        }
        else
        {
            try { mon.RemoveFilter(filterId); } catch { }
            if (!string.IsNullOrEmpty(fallbackHubPath) && device.PortNumber > 0)
            {
                Thread.Sleep(PortCycleSettleMs);
                NativeUsbHubQuery.TryCyclePort(fallbackHubPath, device.PortNumber, out _);
            }
        }

        var deadline = DateTime.UtcNow.AddMilliseconds(ReleaseTimeoutMs);
        while (DateTime.UtcNow < deadline && FindInterfaceFor(EnumerateVBoxUsbInterfaces(), device) != null)
            Thread.Sleep(CapturePollIntervalMs);
    }

    private static string ReadInstanceId(IntPtr infoSet, ref SP_DEVINFO_DATA devInfo)
    {
        var buf = new char[512];
        if (!SetupDiGetDeviceInstanceIdW(infoSet, ref devInfo, buf, buf.Length, out _))
            return string.Empty;
        int nul = Array.IndexOf(buf, '\0');
        return new string(buf, 0, nul >= 0 ? nul : buf.Length);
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

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiGetDeviceInstanceIdW(
        IntPtr deviceInfoSet,
        ref SP_DEVINFO_DATA deviceInfoData,
        char[] deviceInstanceId,
        int deviceInstanceIdSize,
        out int requiredSize);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int CM_Locate_DevNodeW(out uint devInst, string deviceId, uint flags);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int CM_Query_And_Remove_SubTreeW(
        uint devInst,
        out uint vetoType,
        char[] vetoName,
        uint nameLength,
        uint flags);

    [DllImport("cfgmgr32.dll", ExactSpelling = true)]
    private static extern int CM_Setup_DevNode(uint devInst, uint flags);
}

/// <summary>
/// Sends a read-only GET_STATUS(DEVICE) on EP0 while idle after SET_CONFIGURATION(&gt;=1) so legacy xHCI
/// controllers with U1/U2 idle-drop errata do not drop SuperSpeed links during host-driver delays.
/// Never touches Bulk/Interrupt/Iso paths and never leaks synthetic replies onto the TCP wire.
/// </summary>
public sealed class SuperSpeedIdleKeepAliveTransport : IUsbDeviceTransport
{
    public const int DefaultIdleThresholdMs = 45;
    public const int DefaultPollIntervalMs = 15;
    private const int DisposeWaitMs = 200;
    private const int ErrNoDevice = -19;

    private static readonly byte[] GetDeviceStatusSetup = { 0x80, 0x00, 0x00, 0x00, 0x00, 0x00, 0x02, 0x00 };

    private readonly IUsbDeviceTransport _inner;
    private readonly int _idleThresholdMs;
    private readonly object _kaLock = new();
    private readonly CancellationTokenSource _kaCts = new();
    private readonly System.Threading.Timer _timer;
    private long _lastActivityTick;
    private bool _configured;
    private int _ep0InFlight;
    private Task? _kaInFlight;
    private int _disposed;

    public SuperSpeedIdleKeepAliveTransport(
        IUsbDeviceTransport inner,
        int idleThresholdMs = DefaultIdleThresholdMs,
        int pollIntervalMs = DefaultPollIntervalMs)
    {
        ArgumentNullException.ThrowIfNull(inner);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(idleThresholdMs);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pollIntervalMs);

        _inner = inner;
        _idleThresholdMs = idleThresholdMs;
        Volatile.Write(ref _lastActivityTick, Environment.TickCount64);
        _timer = new System.Threading.Timer(OnTimerTick, null, pollIntervalMs, pollIntervalMs);
    }

    public async Task<UsbUrbResult> SubmitUrbAsync(UsbUrbRequest request, CancellationToken ct)
    {
        Volatile.Write(ref _lastActivityTick, Environment.TickCount64);
        bool isEp0 = request.TransferType == UsbTransferType.Control || (request.EndpointAddress & 0x0F) == 0;
        if (!isEp0)
        {
            var nonEp0Result = await _inner.SubmitUrbAsync(request, ct).ConfigureAwait(false);
            Volatile.Write(ref _lastActivityTick, Environment.TickCount64);
            return nonEp0Result;
        }

        Task? pendingKa;
        lock (_kaLock)
        {
            _ep0InFlight++;
            pendingKa = _kaInFlight;
        }

        try
        {
            if (pendingKa != null)
            {
                try { await pendingKa.WaitAsync(ct).ConfigureAwait(false); }
                catch when (!ct.IsCancellationRequested) { }
            }

            var result = await _inner.SubmitUrbAsync(request, ct).ConfigureAwait(false);
            Volatile.Write(ref _lastActivityTick, Environment.TickCount64);

            lock (_kaLock)
            {
                if (result.Status == 0 && request.SetupPacket is { Length: >= 3 } s && s[0] == 0x00 && s[1] == 0x09)
                    _configured = s[2] != 0;
                else if (result.Status == ErrNoDevice)
                    _configured = false;
            }
            return result;
        }
        finally
        {
            lock (_kaLock)
            {
                _ep0InFlight--;
            }
        }
    }

    public Task<bool> CancelEndpointAsync(byte endpointAddress, CancellationToken ct)
    {
        Volatile.Write(ref _lastActivityTick, Environment.TickCount64);
        return _inner.CancelEndpointAsync(endpointAddress, ct);
    }

    public async Task<bool> SetConfigurationAsync(byte configurationValue, CancellationToken ct)
    {
        Task? pendingKa;
        lock (_kaLock)
        {
            _ep0InFlight++;
            pendingKa = _kaInFlight;
        }
        try
        {
            if (pendingKa != null)
            {
                try { await pendingKa.WaitAsync(ct).ConfigureAwait(false); }
                catch when (!ct.IsCancellationRequested) { }
            }
            bool ok = await _inner.SetConfigurationAsync(configurationValue, ct).ConfigureAwait(false);
            Volatile.Write(ref _lastActivityTick, Environment.TickCount64);
            if (ok)
            {
                lock (_kaLock)
                {
                    _configured = configurationValue != 0;
                }
            }
            return ok;
        }
        finally
        {
            lock (_kaLock)
            {
                _ep0InFlight--;
            }
        }
    }

    public async Task<bool> SelectInterfaceAsync(byte interfaceNumber, byte alternateSetting, CancellationToken ct)
    {
        Task? pendingKa;
        lock (_kaLock)
        {
            _ep0InFlight++;
            pendingKa = _kaInFlight;
        }
        try
        {
            if (pendingKa != null)
            {
                try { await pendingKa.WaitAsync(ct).ConfigureAwait(false); }
                catch when (!ct.IsCancellationRequested) { }
            }
            bool ok = await _inner.SelectInterfaceAsync(interfaceNumber, alternateSetting, ct).ConfigureAwait(false);
            Volatile.Write(ref _lastActivityTick, Environment.TickCount64);
            return ok;
        }
        finally
        {
            lock (_kaLock)
            {
                _ep0InFlight--;
            }
        }
    }

    public async Task<bool> ClearEndpointHaltAsync(byte endpointAddress, CancellationToken ct)
    {
        Task? pendingKa;
        lock (_kaLock)
        {
            _ep0InFlight++;
            pendingKa = _kaInFlight;
        }
        try
        {
            if (pendingKa != null)
            {
                try { await pendingKa.WaitAsync(ct).ConfigureAwait(false); }
                catch when (!ct.IsCancellationRequested) { }
            }
            bool ok = await _inner.ClearEndpointHaltAsync(endpointAddress, ct).ConfigureAwait(false);
            Volatile.Write(ref _lastActivityTick, Environment.TickCount64);
            return ok;
        }
        finally
        {
            lock (_kaLock)
            {
                _ep0InFlight--;
            }
        }
    }

    public async Task<bool> ResetDeviceAsync(CancellationToken ct)
    {
        Task? pendingKa;
        lock (_kaLock)
        {
            _ep0InFlight++;
            _configured = false;
            pendingKa = _kaInFlight;
        }
        try
        {
            if (pendingKa != null)
            {
                try { await pendingKa.WaitAsync(ct).ConfigureAwait(false); }
                catch when (!ct.IsCancellationRequested) { }
            }
            bool ok = await _inner.ResetDeviceAsync(ct).ConfigureAwait(false);
            Volatile.Write(ref _lastActivityTick, Environment.TickCount64);
            return ok;
        }
        finally
        {
            lock (_kaLock)
            {
                _ep0InFlight--;
            }
        }
    }

    private void OnTimerTick(object? state)
    {
        lock (_kaLock)
        {
            if (Volatile.Read(ref _disposed) != 0 || !_configured || _ep0InFlight > 0 || _kaInFlight != null)
                return;
            if ((Environment.TickCount64 - Volatile.Read(ref _lastActivityTick)) < _idleThresholdMs)
                return;

            var req = new UsbUrbRequest
            {
                SeqNum = 0,
                TransferType = UsbTransferType.Control,
                EndpointAddress = 0x80,
                IsIn = true,
                TransferFlags = 0x200u,
                TransferBufferLength = 2,
                SetupPacket = GetDeviceStatusSetup
            };
            _kaInFlight = RunKeepAliveAsync(req);
        }
    }

    private async Task RunKeepAliveAsync(UsbUrbRequest req)
    {
        try
        {
            var res = await _inner.SubmitUrbAsync(req, _kaCts.Token).ConfigureAwait(false);
            Volatile.Write(ref _lastActivityTick, Environment.TickCount64);
            if (res.Status == ErrNoDevice)
            {
                lock (_kaLock)
                {
                    _configured = false;
                }
            }
        }
        catch
        {
            // Keep-alive cancellation or teardown.
        }
        finally
        {
            lock (_kaLock)
            {
                _kaInFlight = null;
            }
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;
        try { _timer.Dispose(); } catch { }
        try { _kaCts.Cancel(); } catch { }

        Task? pending;
        lock (_kaLock)
        {
            _configured = false;
            pending = _kaInFlight;
        }
        if (pending != null)
        {
            try { pending.Wait(DisposeWaitMs); } catch { }
        }
        try { _kaCts.Dispose(); } catch { }
        _inner.Dispose();
    }
}
