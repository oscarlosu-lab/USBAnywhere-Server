// ─────────────────────────────────────────────────────────────────────────────
// USBAnywhere Server - Game Controller OEM Name Resolver
// Copyright (c) 2025-2026 oscarlosu-lab - https://github.com/oscarlosu-lab/USBAnywhere-Server
// Licensed under GPL v3
// ─────────────────────────────────────────────────────────────────────────────

using System.Text.RegularExpressions;
using Microsoft.Win32;
using USBAnywhere.Server.Models;

namespace USBAnywhere.Server.Services;

/// <summary>
/// Resolves friendly game controller / sim-rig OEM names from the Windows Joystick OEM registry
/// so wheels, pedals, throttles, and HOTAS sticks do not show up as generic USB input devices.
/// </summary>
public static class GameControllerNameService
{
    private const int MaxNamesPerDevice = 3;

    private static readonly string JoystickOemSubkey =
        @"System\CurrentControlSet\Control\MediaProperties\PrivateProperties\Joystick\OEM";

    private static readonly Regex VidPidKeyRegex =
        new(@"^VID_([0-9A-Fa-f]{4})&PID_([0-9A-Fa-f]{4})(?:$|&)", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly HashSet<string> GenericNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "usb input device",
        "dispositivo de entrada usb",
        "usb composite device",
        "dispositivo compuesto usb",
        "hid-compliant game controller",
        "controlador de juego compatible con hid",
        "generic usb joystick",
        "joystick usb genérico",
        "dispositivo de entrada bluetooth",
        "bluetooth le xinput"
    };

    public static string? TryExtractVidPidKey(string? subkeyName)
    {
        if (string.IsNullOrWhiteSpace(subkeyName))
        {
            return null;
        }

        var match = VidPidKeyRegex.Match(subkeyName.Trim());
        if (!match.Success)
        {
            return null;
        }

        return $"{match.Groups[1].Value.ToUpperInvariant()}:{match.Groups[2].Value.ToUpperInvariant()}";
    }

    public static bool IsGenericControllerName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return true;
        }

        return GenericNames.Contains(name.Trim());
    }

    public static Dictionary<string, IReadOnlyList<string>> LoadRegistryOemNames()
    {
        var result = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);

        if (!OperatingSystem.IsWindows())
        {
            return new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);
        }

        ReadHive(Registry.CurrentUser, JoystickOemSubkey, result);
        ReadHive(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control\MediaProperties\PrivateProperties\Joystick\OEM", result);

        var finalized = new Dictionary<string, IReadOnlyList<string>>(result.Count, StringComparer.OrdinalIgnoreCase);
        foreach (var kvp in result)
        {
            finalized[kvp.Key] = kvp.Value;
        }

        return finalized;
    }

    public static void Apply(IList<LocalUsbDevice> devices)
    {
        if (devices == null || devices.Count == 0)
        {
            return;
        }

        Apply(devices, LoadRegistryOemNames());
    }

    public static void Apply(
        IList<LocalUsbDevice> devices,
        IReadOnlyDictionary<string, IReadOnlyList<string>> oemNamesByVidPid)
    {
        if (devices == null || devices.Count == 0 || oemNamesByVidPid == null || oemNamesByVidPid.Count == 0)
        {
            return;
        }

        foreach (var device in devices)
        {
            if (device == null)
            {
                continue;
            }

            string key = $"{device.VendorId:X4}:{device.ProductId:X4}";
            if (!oemNamesByVidPid.TryGetValue(key, out var rawNames) || rawNames == null || rawNames.Count == 0)
            {
                continue;
            }

            var cleanNames = new List<string>(MaxNamesPerDevice);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var raw in rawNames)
            {
                if (IsGenericControllerName(raw))
                {
                    continue;
                }

                var trimmed = raw.Trim();
                if (seen.Add(trimmed))
                {
                    cleanNames.Add(trimmed);
                    if (cleanNames.Count >= MaxNamesPerDevice)
                    {
                        break;
                    }
                }
            }

            if (cleanNames.Count > 0)
            {
                device.Name = string.Join(" / ", cleanNames);
            }
        }
    }

    private static void ReadHive(
        RegistryKey root,
        string subkeyPath,
        Dictionary<string, List<string>> target)
    {
        try
        {
            using var oemRoot = root.OpenSubKey(subkeyPath);
            if (oemRoot == null)
            {
                return;
            }

            foreach (var subName in oemRoot.GetSubKeyNames())
            {
                var vidPidKey = TryExtractVidPidKey(subName);
                if (vidPidKey == null)
                {
                    continue;
                }

                try
                {
                    using var devKey = oemRoot.OpenSubKey(subName);
                    if (devKey?.GetValue("OEMName") is not string oemName || IsGenericControllerName(oemName))
                    {
                        continue;
                    }

                    var trimmed = oemName.Trim();
                    if (!target.TryGetValue(vidPidKey, out var list))
                    {
                        list = new List<string>();
                        target[vidPidKey] = list;
                    }

                    if (!list.Contains(trimmed, StringComparer.OrdinalIgnoreCase) && list.Count < MaxNamesPerDevice)
                    {
                        list.Add(trimmed);
                    }
                }
                catch
                {
                    // Ignore per-key registry permission issues
                }
            }
        }
        catch
        {
            // Ignore hive-level registry access issues
        }
    }
}
