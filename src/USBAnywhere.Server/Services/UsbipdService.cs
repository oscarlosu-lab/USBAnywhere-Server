// ─────────────────────────────────────────────────────────────────────────────
// USBAnywhere Server - Copyright (c) 2025-2026 oscarlosu-lab
// Source: https://github.com/oscarlosu-lab/USBAnywhere-Server
// Licensed under GPL v3
// ─────────────────────────────────────────────────────────────────────────────

using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Security.Principal;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using USBAnywhere.Server.Models;

namespace USBAnywhere.Server.Services;

/// <summary>
/// Industrial wrapper for usbipd.exe commands
/// </summary>
public class UsbipdService : IDisposable
{
    private string _usbipdPath = "usbipd.exe";
    private Dictionary<string, string> _wmiDeviceCache = new();
    private Dictionary<string, string> _wmiRevCache = new();
    private Dictionary<string, IReadOnlyList<string>> _gameControllerNameCache = new(StringComparer.OrdinalIgnoreCase);
    private DateTime _lastWmiCacheUpdate = DateTime.MinValue;
    private readonly object _wmiCacheLock = new();

    public void InvalidateWmiCache()
    {
        lock (_wmiCacheLock)
        {
            _lastWmiCacheUpdate = DateTime.MinValue;
        }
    }

    public static string ExtractRevisionFromDeviceId(string? deviceId)
    {
        if (string.IsNullOrWhiteSpace(deviceId)) return "";
        var m = Regex.Match(deviceId, @"REV_([0-9A-Fa-f]{4})");
        return m.Success ? m.Groups[1].Value.ToUpperInvariant() : "";
    }

    public event EventHandler<string>? LogMessage;
    public bool IsUsbipdAvailable { get; private set; }

    public UsbipdService()
    {
        Initialize();
    }

    private void Initialize()
    {
        var installedPath = DriverInstaller.GetInstalledUsbipdPath();
        var bundledPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "drivers", "usbipd.exe");

        if (installedPath != null)
        {
            _usbipdPath = installedPath;
            IsUsbipdAvailable = true;
        }
        else if (IsUsbipdRegistryPresent() && CheckUsbipdInPath())
        {
            _usbipdPath = "usbipd.exe";
            IsUsbipdAvailable = true;
        }
        else if (IsUsbipdRegistryPresent() && File.Exists(bundledPath))
        {
            _usbipdPath = bundledPath;
            IsUsbipdAvailable = CheckExecutable(bundledPath);
        }
        else
        {
            _usbipdPath = "usbipd.exe";
            IsUsbipdAvailable = false;
        }
    }

    private static bool IsUsbipdRegistryPresent()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\usbipd-win");
            using var devices = key?.OpenSubKey("Devices");
            return devices != null;
        }
        catch
        {
            return false;
        }
    }

    public void Reinitialize() => Initialize();

    private static bool CheckUsbipdInPath() => CheckExecutable("usbipd.exe");

    private static bool CheckExecutable(string fileName)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = fileName,
                Arguments = "--version",
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            using var process = Process.Start(psi);
            if (process != null)
            {
                process.WaitForExit(3000);
                return process.ExitCode == 0;
            }
        }
        catch { }
        return false;
    }

    /// <summary>
    /// Get list of USB devices using usbipd list + WMI enrichment (Async)
    /// </summary>
    public async Task<List<LocalUsbDevice>> GetDevicesAsync()
    {
        var devices = new List<LocalUsbDevice>();
        if (!IsUsbipdAvailable) return devices;

        try
        {
            var output = await RunCommandAsync("list");
            if (string.IsNullOrEmpty(output)) return devices;

            var stateMap = await GetUsbipdStateMapAsync();
            await UpdateWmiCacheIfNeededAsync();

            var lines = output.Split('\n', StringSplitOptions.RemoveEmptyEntries);
            var dataStarted = false;

            foreach (var rawLine in lines)
            {
                var line = rawLine.Trim();
                if (string.IsNullOrWhiteSpace(line)) continue;

                // Stop parsing when entering Persisted (offline) section
                if (line.StartsWith("Persisted:", StringComparison.OrdinalIgnoreCase))
                {
                    break;
                }

                if (line.Contains("BUSID", StringComparison.OrdinalIgnoreCase) &&
                    line.Contains("STATE", StringComparison.OrdinalIgnoreCase))
                {
                    dataStarted = true;
                    continue;
                }

                if (!dataStarted) continue;

                // Match usbipd-win output including "Shared (forced)" and "Attached"
                var match = Regex.Match(
                    line,
                    @"^(\d+-[\d.]+)\s+([0-9a-fA-F]{4}):([0-9a-fA-F]{4})\s+(.+?)\s{2,}(Not shared|Shared(?:\s*\(forced\))?|Attached.*)$",
                    RegexOptions.IgnoreCase);

                if (match.Success)
                {
                    var vid = int.Parse(match.Groups[2].Value, System.Globalization.NumberStyles.HexNumber);
                    var pid = int.Parse(match.Groups[3].Value, System.Globalization.NumberStyles.HexNumber);
                    var baseName = match.Groups[4].Value.Trim();
                    var rawState = match.Groups[5].Value.Trim();

                    var vidPidKey = $"{vid:X4}:{pid:X4}";
                    string enrichedName = baseName;
                    string rev = "";
                    lock (_wmiCacheLock)
                    {
                        if (_wmiDeviceCache.TryGetValue(vidPidKey, out var wmiName))
                        {
                            enrichedName = wmiName;
                        }
                        if (_wmiRevCache.TryGetValue(vidPidKey, out var wmiRev))
                        {
                            rev = wmiRev;
                        }
                    }

                    bool isNotShared = rawState.StartsWith("Not shared", StringComparison.OrdinalIgnoreCase);
                    bool isExported = !isNotShared; // Both "Shared", "Shared (forced)", and "Attached" can be stopped/unbound

                    var busId = match.Groups[1].Value;
                    stateMap.TryGetValue(busId, out var stateInfo);
                    var serial = stateInfo.Serial ?? "";
                    var clientIp = stateInfo.ClientIp ?? "";
                    var nickname = DeviceOccupancyService.ResolveNickname(
                        SettingsService.Current.DeviceNicknames,
                        vidPidKey,
                        serial,
                        busId);

                    var device = new LocalUsbDevice
                    {
                        BusId = busId,
                        VendorId = vid,
                        ProductId = pid,
                        Revision = rev,
                        Serial = serial,
                        ClientIp = clientIp,
                        Nickname = nickname,
                        Name = enrichedName,
                        Description = baseName,
                        Status = rawState,
                        IsExported = isExported,
                        IsNotShared = isNotShared
                    };

                    devices.Add(device);
                }
            }

            Dictionary<string, IReadOnlyList<string>> controllerCacheSnapshot;
            lock (_wmiCacheLock)
            {
                controllerCacheSnapshot = _gameControllerNameCache;
            }

            GameControllerNameService.Apply(devices, controllerCacheSnapshot);
        }
        catch (Exception ex)
        {
            Log($"⚠️ Error: {ex.Message}");
        }

        return devices;
    }

    private async Task<Dictionary<string, (string? ClientIp, string Serial)>> GetUsbipdStateMapAsync()
    {
        var map = new Dictionary<string, (string? ClientIp, string Serial)>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var json = await RunCommandAsync("state");
            if (string.IsNullOrWhiteSpace(json))
                return map;

            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("Devices", out var devs) || devs.ValueKind != JsonValueKind.Array)
                return map;

            foreach (var item in devs.EnumerateArray())
            {
                if (!item.TryGetProperty("BusId", out var bProp) || bProp.ValueKind != JsonValueKind.String)
                    continue;
                var busId = bProp.GetString()?.Trim();
                if (string.IsNullOrEmpty(busId))
                    continue;

                string? clientIp = item.TryGetProperty("ClientIPAddress", out var cProp) && cProp.ValueKind == JsonValueKind.String
                    ? cProp.GetString()?.Trim()
                    : null;
                string instanceId = item.TryGetProperty("InstanceId", out var iProp) && iProp.ValueKind == JsonValueKind.String
                    ? (iProp.GetString() ?? string.Empty)
                    : string.Empty;

                map[busId] = (clientIp, DeviceOccupancyService.ExtractUsbSerialFromInstanceId(instanceId));
            }
        }
        catch
        {
            // Older usbipd-win builds may not expose JSON state
        }

        return map;
    }

    private async Task UpdateWmiCacheIfNeededAsync()
    {
        var cacheSeconds = Math.Clamp(SettingsService.Current.WmiCacheDurationSeconds, 5, 300);
        lock (_wmiCacheLock)
        {
            if (DateTime.Now - _lastWmiCacheUpdate < TimeSpan.FromSeconds(cacheSeconds) && _wmiDeviceCache.Count > 0)
            {
                return;
            }
        }

        await Task.Run(() =>
        {
            try
            {
                var newCache = new Dictionary<string, string>();
                var newRevCache = new Dictionary<string, string>();
                using var searcher = new System.Management.ManagementObjectSearcher(
                    "SELECT DeviceID, Name, Caption FROM Win32_PnPEntity WHERE DeviceID LIKE 'USB%'");

                foreach (var obj in searcher.Get())
                {
                    var deviceId = obj["DeviceID"]?.ToString() ?? "";
                    var name = obj["Name"]?.ToString() ?? obj["Caption"]?.ToString() ?? "";

                    var vidMatch = Regex.Match(deviceId, @"VID_([0-9A-Fa-f]{4})");
                    var pidMatch = Regex.Match(deviceId, @"PID_([0-9A-Fa-f]{4})");

                    if (vidMatch.Success && pidMatch.Success)
                    {
                        var key = $"{vidMatch.Groups[1].Value.ToUpperInvariant()}:{pidMatch.Groups[1].Value.ToUpperInvariant()}";
                        if (!string.IsNullOrWhiteSpace(name) && (!newCache.ContainsKey(key) || name.Length > newCache[key].Length))
                        {
                            newCache[key] = name;
                        }
                        var rev = ExtractRevisionFromDeviceId(deviceId);
                        if (!string.IsNullOrEmpty(rev) && !newRevCache.ContainsKey(key))
                        {
                            newRevCache[key] = rev;
                        }
                    }
                }

                var newControllerNames = GameControllerNameService.LoadRegistryOemNames();

                lock (_wmiCacheLock)
                {
                    _wmiDeviceCache = newCache;
                    _wmiRevCache = newRevCache;
                    _gameControllerNameCache = newControllerNames;
                    _lastWmiCacheUpdate = DateTime.Now;
                }
            }
            catch { }
        });
    }

    /// <summary>
    /// Share a device (bind)
    /// </summary>
    public async Task<bool> BindDeviceAsync(string busId)
    {
        if (!SecurityHelper.IsValidBusId(busId))
        {
            Log($"❌ Invalid Bus ID format: {busId}");
            return false;
        }

        var sanitizedBusId = SecurityHelper.SanitizeArgument(busId);
        Log($"📤 Sharing device {sanitizedBusId}...");

        bool result = await RunAdminCommandAsync($"bind --busid={sanitizedBusId} --force");

        if (result)
        {
            Log($"✅ Device {sanitizedBusId} is now shared");
        }
        return result;
    }

    /// <summary>
    /// Stop sharing a device (unbind)
    /// </summary>
    public async Task<bool> UnbindDeviceAsync(string busId)
    {
        if (!SecurityHelper.IsValidBusId(busId))
        {
            Log($"❌ Invalid Bus ID format: {busId}");
            return false;
        }

        var sanitizedBusId = SecurityHelper.SanitizeArgument(busId);
        Log($"🚫 Stopping share for {sanitizedBusId}...");

        bool result = await RunAdminCommandAsync($"unbind --busid={sanitizedBusId}");

        if (result)
        {
            Log($"✅ Device {sanitizedBusId} is no longer shared");
        }
        return result;
    }

    private async Task<string> RunCommandAsync(string args)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = _usbipdPath,
                Arguments = args,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };

            using var process = new Process { StartInfo = psi };
            process.Start();

            var outputTask = process.StandardOutput.ReadToEndAsync();
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            try
            {
                await process.WaitForExitAsync(cts.Token);
            }
            catch (OperationCanceledException)
            {
                try { process.Kill(entireProcessTree: true); } catch { }
                return "";
            }

            return await outputTask;
        }
        catch
        {
            return "";
        }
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

    private async Task<bool> RunAdminCommandAsync(string args)
    {
        try
        {
            bool isAdmin = IsRunningAsAdmin();
            var psi = BuildAdminCommandStartInfo(_usbipdPath, args, isAdmin);

            using var process = Process.Start(psi);
            if (process == null) return false;

            Task<string>? errTask = isAdmin ? process.StandardError.ReadToEndAsync() : null;
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(isAdmin ? 15 : 60));
            try
            {
                await process.WaitForExitAsync(cts.Token);
            }
            catch (OperationCanceledException)
            {
                try { process.Kill(entireProcessTree: true); } catch { }
                Log("⚠️ usbipd command timed out");
                return false;
            }

            if (process.ExitCode != 0)
            {
                if (errTask != null)
                {
                    var err = (await errTask).Trim();
                    if (!string.IsNullOrEmpty(err))
                    {
                        Log($"⚠️ usbipd: {err}");
                    }
                }
                return false;
            }

            return true;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            Log("⚠️ Administrator elevation cancelled by user");
            return false;
        }
        catch (Exception ex)
        {
            Log($"❌ Error: {ex.Message}");
            return false;
        }
    }

    private void Log(string message) =>
        LogMessage?.Invoke(this, message);

    public void Dispose() { }
}
