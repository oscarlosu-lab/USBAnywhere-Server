// ─────────────────────────────────────────────────────────────────────────────
// USBAnywhere Server - Copyright (c) 2025-2026 oscarlosu-lab
// Source: https://github.com/oscarlosu-lab/USBAnywhere-Server
// Licensed under GPL v3
// ─────────────────────────────────────────────────────────────────────────────

using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Principal;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using USBAnywhere.Server.Models;

namespace USBAnywhere.Server.Services;

/// <summary>
/// Pure native C# USB/IP server & SetupAPI enumerator backed by untouched signed VBoxUSB drivers.
/// Zero usbipd.exe dependency.
/// </summary>
public class UsbipdService : IRemoteUnbindTarget, IDisposable
{
    private readonly VBoxUsbCaptureManager _captureManager;
    private const ushort CapturedVendorId = 0x80EE;
    private const ushort CapturedProductId = 0xCAFE;
    private readonly SharedDeviceRegistry _shared;
    private readonly ConcurrentDictionary<string, NativeUsbDeviceInfo> _captured = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, UsbHubDeviceDetails> _hubDetails = new(StringComparer.OrdinalIgnoreCase);
    private readonly OwnerDisconnectRegistry _ownerDisconnects = new();
    private readonly ConcurrentDictionary<string, string> _attachedClientIps = new(StringComparer.OrdinalIgnoreCase);
    private NativeUsbipTcpServer? _tcpServer;
    private Dictionary<string, NativeUsbDeviceInfo> _lastDevices = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _devicesLock = new();
    private readonly object _serverLock = new();
    private bool _disposed;

    public void InvalidateWmiCache()
    {
        lock (_devicesLock)
        {
            _lastDevices.Clear();
        }
    }

    public static string ExtractRevisionFromDeviceId(string? deviceId)
    {
        if (string.IsNullOrWhiteSpace(deviceId)) return "";
        var m = Regex.Match(deviceId, @"REV_([0-9A-Fa-f]{4})");
        return m.Success ? m.Groups[1].Value.ToUpperInvariant() : "";
    }

    public static string ExtractRevisionFromHardwareIds(IEnumerable<string>? hardwareIds)
    {
        if (hardwareIds == null) return "";
        foreach (var id in hardwareIds)
        {
            var rev = ExtractRevisionFromDeviceId(id);
            if (!string.IsNullOrEmpty(rev))
                return rev;
        }
        return "";
    }

    /// <summary>
    /// Removes generic OS/USB placeholder segments from a comma-separated usbipd description,
    /// deduplicates, and collapses redundant child names (e.g. "Cam V3, Cam V3 Mic" -> "Cam V3").
    /// </summary>
    public static string CleanUsbipdDescription(string? rawDescription)
    {
        if (string.IsNullOrWhiteSpace(rawDescription)) return "";

        var kept = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var part in rawDescription.Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            var trimmed = part.Trim();
            if (trimmed.Length == 0 || UsbDescriptorNames.IsGenericUsbName(trimmed))
                continue;
            if (seen.Add(trimmed))
                kept.Add(trimmed);
        }

        if (kept.Count <= 1)
            return kept.Count == 1 ? kept[0] : "";

        var collapsed = kept
            .Where(item => !kept.Any(other =>
                !ReferenceEquals(other, item) &&
                item.Length > other.Length &&
                item.StartsWith(other, StringComparison.OrdinalIgnoreCase) &&
                char.IsWhiteSpace(item[other.Length])))
            .ToList();

        return string.Join(", ", collapsed);
    }

    /// <summary>
    /// Universal 6-layer, language-independent device name resolver:
    ///   1. SetupAPI FriendlyName (only set by drivers/devices with real product names)
    ///   2. OEM third-party driver package DeviceDesc (oem*.inf)
    ///   3. USB firmware iProduct string descriptor (DEVPKEY_Device_BusReportedDeviceDesc)
    ///   4. (Applied afterward) DirectInput / Joystick OEM registry names
    ///   5. Offline usb.ids / usb.ids.extra database (28,000+ VID:PID entries)
    ///   6. Cleaned usbipd text / non-generic WMI / USB-IF class label fallback
    /// </summary>
    public static string ResolveUniversalDeviceName(
        string baseName,
        UsbHardwareMetadata? hardwareMetadata,
        string? wmiName,
        int vendorId,
        int productId,
        ServerUsbIdsService? usbIds)
    {
        if (!string.IsNullOrWhiteSpace(hardwareMetadata?.FriendlyName) &&
            !UsbDescriptorNames.IsGenericUsbName(hardwareMetadata.FriendlyName))
        {
            return hardwareMetadata.FriendlyName.Trim();
        }

        if (!string.IsNullOrWhiteSpace(hardwareMetadata?.OemDriverName) &&
            !UsbDescriptorNames.IsGenericUsbName(hardwareMetadata.OemDriverName))
        {
            return hardwareMetadata.OemDriverName.Trim();
        }

        if (!string.IsNullOrWhiteSpace(hardwareMetadata?.BusReportedName) &&
            !UsbDescriptorNames.IsGenericUsbName(hardwareMetadata.BusReportedName))
        {
            return hardwareMetadata.BusReportedName.Trim();
        }

        var classCategory = hardwareMetadata?.UsbClassCategory ?? UsbDeviceCategory.Unknown;
        var dbName = usbIds?.ResolveName(vendorId, productId, classCategory);
        if (!string.IsNullOrWhiteSpace(dbName))
        {
            return dbName;
        }

        var cleanedBase = CleanUsbipdDescription(baseName);
        if (!string.IsNullOrEmpty(cleanedBase))
            return cleanedBase;

        if (!string.IsNullOrWhiteSpace(wmiName) && !UsbDescriptorNames.IsGenericUsbName(wmiName))
            return wmiName.Trim();

        if (classCategory != UsbDeviceCategory.Unknown && classCategory != UsbDeviceCategory.Hid)
            return $"USB {UsbDescriptorNames.GetCategoryLabel(classCategory, "en")} ({vendorId:X4}:{productId:X4})";

        return (baseName ?? "").Trim();
    }

    /// <summary>
    /// Picks the most descriptive non-generic name from usbipd output, USB bus-reported iProduct, and WMI.
    /// </summary>
    public static string ResolveBestDeviceName(string baseName, string? busReportedName, string? wmiName)
    {
        var cleanedBase = CleanUsbipdDescription(baseName);
        if (!string.IsNullOrEmpty(cleanedBase))
            return cleanedBase;

        if (!string.IsNullOrWhiteSpace(busReportedName) && !UsbDescriptorNames.IsGenericUsbName(busReportedName))
            return busReportedName.Trim();

        if (!string.IsNullOrWhiteSpace(wmiName) && !UsbDescriptorNames.IsGenericUsbName(wmiName))
            return wmiName.Trim();

        return (baseName ?? "").Trim();
    }

    public event EventHandler<string>? LogMessage;
    public bool IsUsbipdAvailable { get; private set; }
    public int BoundPort => _tcpServer?.BoundPort ?? 0;

    public UsbipdService()
    {
        _captureManager = new VBoxUsbCaptureManager(Log);
        _shared = new SharedDeviceRegistry(SettingsService.Current.SharedDeviceInstanceIds, ids =>
        {
            SettingsService.Current.SharedDeviceInstanceIds = ids;
            SettingsService.Save();
        });
        ImportUsbipdWinShares();
        Initialize();
    }

    private void Initialize()
    {
        IsUsbipdAvailable =
            NativeVBoxDriverInstaller.IsVBoxUsbMonServiceInstalled() ||
            NativeVBoxDriverInstaller.IsVBoxUsbMonReachable();

        if (IsUsbipdAvailable)
            StartOrRestartNativeServer();
    }

    /// <summary>False while another program holds the port or the server could not start.</summary>
    public bool IsServerRunning
    {
        get { lock (_serverLock) return _tcpServer is { IsRunning: true }; }
    }

    public void Reinitialize() => Initialize();

    public void RestartNativeServer() => StartOrRestartNativeServer();

    private void StartOrRestartNativeServer()
    {
        lock (_serverLock)
        {
            if (_disposed) return;
            try { _tcpServer?.StopAsync().GetAwaiter().GetResult(); } catch { }
            try { _tcpServer?.Dispose(); } catch { }
            _tcpServer = null;

            if (!OperatingSystem.IsWindows())
                return;

            var settings = SettingsService.Current;
            IPAddress bindAddr = SecurityHelper.ResolveBindAddress(settings.BindAddress);
            int port = settings.UsbipPort is >= 1024 and <= 65535 ? settings.UsbipPort : 3240;

            var server = new NativeUsbipTcpServer(
                listExported: GetExportedSharedDescriptors,
                openTransport: OpenCapturedTransportAsync,
                log: Log,
                authorizeClient: AuthorizeRemoteClient,
                onDeviceAttachmentChanged: OnAttachmentChanged);

            try
            {
                server.Start(bindAddr, port);
                _tcpServer = server;
            }
            catch (SocketException ex)
            {
                server.Dispose();
                Log($"⚠️ Could not bind native USB/IP server on {bindAddr}:{port}: {ex.Message}");
            }
            catch (Exception ex)
            {
                server.Dispose();
                Log($"⚠️ Native USB/IP server failed to start: {ex.Message}");
            }
        }
    }

    /// <summary>Keeps what the user had shared with usbipd-win, once, when upgrading from it.</summary>
    private void ImportUsbipdWinShares()
    {
        if (SettingsService.Current.UsbipdWinSharesImported || !OperatingSystem.IsWindows())
            return;
        try
        {
            using var devices = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\usbipd-win\Devices");
            if (devices == null) return;
            var ids = devices.GetSubKeyNames()
                .Select(name =>
                {
                    using var key = devices.OpenSubKey(name);
                    return key?.GetValue("InstanceId") as string ?? "";
                })
                .Where(id => id.Length > 0)
                .ToArray();
            SettingsService.Current.UsbipdWinSharesImported = true;
            _shared.Add(ids);
            SettingsService.Save();
        }
        catch (Exception ex)
        {
            Log($"⚠️ Could not import usbipd-win shares: {ex.Message}");
        }
    }

    /// <summary>
    /// While captured, Windows lists a device as 80EE:CAFE. Put its real identity back, so it keeps its name,
    /// its VID/PID and its share while a client is using it.
    /// </summary>
    public static List<NativeUsbDeviceInfo> RestoreCapturedIdentities(
        IEnumerable<NativeUsbDeviceInfo> devices,
        IReadOnlyDictionary<string, NativeUsbDeviceInfo> captured) =>
        devices.Select(d =>
            d.VendorId == CapturedVendorId && d.ProductId == CapturedProductId &&
            captured.TryGetValue(d.BusId, out var original)
                ? original
                : d).ToList();

    private List<NativeUsbDeviceInfo> EnumerateDevices()
    {
        var devices = RestoreCapturedIdentities(NativeUsbEnumerator.EnumerateDevices(), _captured);
        lock (_devicesLock)
        {
            _lastDevices = devices.ToDictionary(d => d.BusId, StringComparer.OrdinalIgnoreCase);
        }
        return devices;
    }

    private NativeUsbDeviceInfo? FindDevice(string busId) =>
        EnumerateDevices().FirstOrDefault(d => string.Equals(d.BusId, busId, StringComparison.OrdinalIgnoreCase));

    private ExportedUsbDescriptor Describe(NativeUsbDeviceInfo device)
    {
        // The hub cannot resolve the original instance once captured: reuse what it said before that.
        var live = NativeUsbHubQuery.TryQuery(device);
        if (live != null)
            _hubDetails[device.InstanceId] = live;
        else
            _hubDetails.TryGetValue(device.InstanceId, out live);
        return NativeUsbEnumerator.BuildExportedDescriptor(device, live);
    }

    private IReadOnlyList<ExportedUsbDescriptor> GetExportedSharedDescriptors()
    {
        List<NativeUsbDeviceInfo> snapshot;
        lock (_devicesLock)
        {
            snapshot = _lastDevices.Values.ToList();
        }
        if (snapshot.Count == 0)
            snapshot = EnumerateDevices();

        return snapshot
            .Where(d => _shared.IsShared(d.InstanceId))
            .Select(Describe)
            .ToList();
    }

    /// <summary>A client asked for a shared device (bus ID, name) that this PC could not hand over.</summary>
    public event Action<string, string, UsbCaptureFailure>? CaptureFailed;

    private async Task<IUsbDeviceTransport?> OpenCapturedTransportAsync(string busId, CancellationToken ct)
    {
        // Enumerate again: the cached list may still show a device that was swapped a moment ago.
        var target = FindDevice(busId);
        if (target == null || !_shared.IsShared(target.InstanceId))
            return null;

        _captured[busId] = target;
        if (!_hubDetails.TryGetValue(target.InstanceId, out var details))
        {
            details = NativeUsbHubQuery.TryQuery(target);
            if (details != null)
                _hubDetails[target.InstanceId] = details;
        }
        IUsbDeviceTransport? transport;
        try
        {
            transport = await _captureManager.CaptureAndOpenAsync(target, ct, details).ConfigureAwait(false);
        }
        catch (UsbCaptureException ex)
        {
            _captured.TryRemove(busId, out _);
            LogService.Warn(ex.Message); // the owner reads the translated notice instead
            CaptureFailed?.Invoke(busId, target.FriendlyName, ex.Failure);
            throw;
        }
        if (transport == null)
            _captured.TryRemove(busId, out _);
        return transport;
    }

    private bool AuthorizeRemoteClient(IPEndPoint? remoteEp, string? busId)
        => SecurityHelper.IsRemoteClientAllowed(remoteEp) &&
           (busId == null || !IsBlockedByOwner(busId, remoteEp?.Address));

    private void OnAttachmentChanged(string busId, string? clientIp)
    {
        if (string.IsNullOrWhiteSpace(clientIp))
        {
            _attachedClientIps.TryRemove(busId, out _);
            _captured.TryRemove(busId, out _);
            Log($"🔌 Client detached from {busId}");
        }
        else
        {
            _attachedClientIps[busId] = clientIp;
            _ownerDisconnects.OnAttached(busId, clientIp);
            Log($"🔗 Client {clientIp} attached to {busId}");
        }
    }

    /// <summary>
    /// Enumerates local USB devices natively via SetupAPI + 6-layer universal resolver (zero usbipd.exe).
    /// </summary>
    public async Task<List<LocalUsbDevice>> GetDevicesAsync()
    {
        var devices = new List<LocalUsbDevice>();
        try
        {
            var nativeList = await Task.Run(EnumerateDevices);
            var controllerNames = await Task.Run(() => GameControllerNameService.LoadRegistryOemNames());

            foreach (var nd in nativeList)
            {
                string vidPidKey = $"{nd.VendorId:X4}:{nd.ProductId:X4}";
                bool isAttached = _attachedClientIps.TryGetValue(nd.BusId, out var clientIp);
                bool isShared = _shared.IsShared(nd.InstanceId);
                string rawState = isAttached ? "Attached" : (isShared ? "Shared" : "Not shared");
                bool isNotShared = !isAttached && !isShared;

                var nickname = DeviceOccupancyService.ResolveNickname(
                    SettingsService.Current.DeviceNicknames,
                    vidPidKey,
                    nd.Serial,
                    nd.BusId);

                devices.Add(new LocalUsbDevice
                {
                    BusId = nd.BusId,
                    VendorId = nd.VendorId,
                    ProductId = nd.ProductId,
                    Revision = nd.Revision,
                    Serial = nd.Serial,
                    ClientIp = clientIp ?? string.Empty,
                    Nickname = nickname,
                    UsbClassCategory = nd.Category,
                    Name = nd.FriendlyName,
                    Description = nd.FriendlyName,
                    Status = rawState,
                    IsExported = !isNotShared,
                    IsNotShared = isNotShared
                });
            }

            GameControllerNameService.Apply(devices, controllerNames);
        }
        catch (Exception ex)
        {
            Log($"⚠️ Error: {ex.Message}");
        }

        return devices;
    }

    /// <summary>
    /// Share a device natively (adds to exported set; no external CLI or UAC needed).
    /// </summary>
    public async Task<bool> BindDeviceAsync(string busId)
    {
        if (!SecurityHelper.IsValidBusId(busId))
        {
            Log($"❌ Invalid Bus ID format: {busId}");
            return false;
        }

        string cleanBusId = SecurityHelper.SanitizeArgument(busId);
        var device = await Task.Run(() => FindDevice(cleanBusId));
        if (device == null || device.PortNumber == 0)
        {
            Log($"❌ Device {cleanBusId} is not connected to a shareable USB port");
            return false;
        }

        _shared.Add(device.InstanceId);
        Log($"✅ Device {cleanBusId} is now shared");
        return true;
    }

    public string? GetAttachedClientIp(string busId) =>
        _attachedClientIps.TryGetValue(busId, out var ip) ? ip : null;

    /// <summary>Ends the client session but keeps the device shared for the next client.</summary>
    public bool DisconnectClient(string busId) => _tcpServer?.DisconnectBusId(busId) == true;

    public bool IsBlockedByOwner(string busId, IPAddress? client) => _ownerDisconnects.IsBlocked(busId, client);

    /// <summary>The owner frees a device that is in use: it stays shared, for somebody else.</summary>
    public bool HandOverDevice(string busId)
    {
        _ownerDisconnects.HandOver(busId, GetAttachedClientIp(busId));
        return DisconnectClient(busId);
    }

    /// <summary>The owner freed the device and no client has taken it since: it has to stay shared.</summary>
    public bool WasHandedOver(string busId) => _ownerDisconnects.WasHandedOver(busId);

    /// <summary>The owner shares a device: nobody stays blocked.</summary>
    public Task<bool> ShareByOwnerAsync(string busId)
    {
        _ownerDisconnects.Clear(busId);
        return BindDeviceAsync(busId);
    }

    /// <summary>The owner stops sharing a device: the client using it may not share it again by itself.</summary>
    public Task<bool> StopSharingByOwnerAsync(string busId)
    {
        _ownerDisconnects.StopSharing(busId, GetAttachedClientIp(busId));
        return UnbindDeviceAsync(busId);
    }

    /// <summary>
    /// Stop sharing a device natively (disconnects any active client and restores host driver).
    /// </summary>
    public async Task<bool> UnbindDeviceAsync(string busId)
    {
        if (!SecurityHelper.IsValidBusId(busId))
        {
            Log($"❌ Invalid Bus ID format: {busId}");
            return false;
        }

        string cleanBusId = SecurityHelper.SanitizeArgument(busId);
        var device = _captured.TryGetValue(cleanBusId, out var captured)
            ? captured
            : await Task.Run(() => FindDevice(cleanBusId));
        if (device != null)
            _shared.Remove(device.InstanceId);
        _tcpServer?.DisconnectBusId(cleanBusId);
        _attachedClientIps.TryRemove(cleanBusId, out _);
        Log($"✅ Device {cleanBusId} is no longer shared");
        return true;
    }

    public static bool IsRunningAsAdmin()
    {
        using var identity = WindowsIdentity.GetCurrent();
        var principal = new WindowsPrincipal(identity);
        return principal.IsInRole(WindowsBuiltInRole.Administrator);
    }

    public static ProcessStartInfo BuildAdminCommandStartInfo(string usbipdPath, string args, bool isAdmin)
    {
        if (isAdmin)
        {
            return new ProcessStartInfo
            {
                FileName = usbipdPath,
                Arguments = args,
                UseShellExecute = false,
                RedirectStandardOutput = false,
                RedirectStandardError = true,
                CreateNoWindow = true,
                Verb = ""
            };
        }

        return new ProcessStartInfo
        {
            FileName = usbipdPath,
            Arguments = args,
            UseShellExecute = true,
            Verb = "runas",
            WindowStyle = ProcessWindowStyle.Hidden,
            RedirectStandardOutput = false,
            RedirectStandardError = false,
            CreateNoWindow = false
        };
    }

    private void Log(string message)
    {
        LogService.Info(message);
        LogMessage?.Invoke(this, message);
    }

    public void Dispose()
    {
        lock (_serverLock)
        {
            if (_disposed) return;
            _disposed = true;
            try { _tcpServer?.StopAsync().GetAwaiter().GetResult(); } catch { }
            try { _tcpServer?.Dispose(); } catch { }
            _tcpServer = null;
        }
        _captureManager.Dispose();
    }
}
