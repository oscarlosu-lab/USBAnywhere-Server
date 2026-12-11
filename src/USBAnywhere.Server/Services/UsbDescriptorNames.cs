// ─────────────────────────────────────────────────────────────────────────────
// USBAnywhere Server - USB string descriptor names for the Control API (LIST)
// Copyright (c) 2025-2026 oscarlosu-lab - https://github.com/oscarlosu-lab/USBAnywhere-Server
// Licensed under GPL v3
// ─────────────────────────────────────────────────────────────────────────────

using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace USBAnywhere.Server.Services;

/// <summary>
/// Reads the product string (iProduct) that each USB device reports about itself.
/// Windows keeps it as DEVPKEY_Device_BusReportedDeviceDesc. The LIST reply carries it
/// in the optional "descriptor_names" map, and clients use it only when the VID:PID
/// is missing from usb.ids and usb.ids.extra. Older clients ignore the key.
/// </summary>
public static class UsbDescriptorNames
{
    public const int MaxLength = 126;

    private static readonly Regex UsbInstanceRegex = new(
        @"^USB\\VID_([0-9A-F]{4})&PID_([0-9A-F]{4})\\",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>Maps "VVVV:PPPP" (upper-case) to the bus-reported product string of present USB devices.</summary>
    public static IReadOnlyDictionary<string, string> ReadBusReportedProducts()
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (!OperatingSystem.IsWindows()) return result;
        try
        {
            foreach (var (instanceId, description) in EnumeratePresentUsbDevices())
            {
                var key = VidPidFromInstanceId(instanceId);
                var name = Sanitize(description);
                if (key != null && name != null) result.TryAdd(key, name);
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or ExternalException)
        {
            // Descriptor names are only a naming hint: LIST must never fail because of them.
        }
        return result;
    }

    /// <summary>
    /// Builds the "descriptor_names" payload: busid -> { "product": ... }.
    /// Devices without a known product string are left out.
    /// </summary>
    public static Dictionary<string, Dictionary<string, string>> Build(
        IEnumerable<(string BusId, string VidPid)> devices,
        IReadOnlyDictionary<string, string> productsByVidPid)
    {
        var map = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);
        foreach (var (busId, vidPid) in devices)
        {
            if (string.IsNullOrWhiteSpace(busId) || string.IsNullOrWhiteSpace(vidPid)) continue;
            if (!productsByVidPid.TryGetValue(vidPid.Trim(), out var product)) continue;
            var clean = Sanitize(product);
            if (clean == null) continue;
            map[busId.Trim()] = new Dictionary<string, string>(StringComparer.Ordinal) { ["product"] = clean };
        }
        return map;
    }

    /// <summary>"USB\VID_046D&amp;PID_C52B\..." -> "046D:C52B". Interface nodes (&amp;MI_xx) are skipped.</summary>
    public static string? VidPidFromInstanceId(string? instanceId)
    {
        if (string.IsNullOrEmpty(instanceId)) return null;
        var m = UsbInstanceRegex.Match(instanceId);
        if (!m.Success) return null;
        if (instanceId.IndexOf("&MI_", StringComparison.OrdinalIgnoreCase) >= 0) return null;
        return $"{m.Groups[1].Value.ToUpperInvariant()}:{m.Groups[2].Value.ToUpperInvariant()}";
    }

    /// <summary>Removes control characters, collapses whitespace and caps the length.</summary>
    public static string? Sanitize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var sb = new StringBuilder(value.Length);
        var lastSpace = true;
        foreach (var ch in value)
        {
            if (char.IsWhiteSpace(ch))
            {
                if (!lastSpace) sb.Append(' ');
                lastSpace = true;
            }
            else if (!char.IsControl(ch) && ch != '�')
            {
                sb.Append(ch);
                lastSpace = false;
            }
        }
        var text = sb.ToString().Trim();
        if (text.Length > MaxLength) text = text[..MaxLength].TrimEnd();
        return text.Length == 0 ? null : text;
    }

    // ── SetupAPI ────────────────────────────────────────────────────────────

    private const int DIGCF_PRESENT = 0x02;
    private const int DIGCF_ALLCLASSES = 0x04;
    private const int ERROR_INSUFFICIENT_BUFFER = 122;
    private const uint DEVPROP_TYPE_STRING = 0x12;

    // DEVPKEY_Device_BusReportedDeviceDesc {540b947e-8b40-45bc-a8a2-6a0b894cbda2}, 4
    private static readonly DEVPROPKEY BusReportedDeviceDesc = new()
    {
        fmtid = new Guid(0x540b947e, 0x8b40, 0x45bc, 0xa8, 0xa2, 0x6a, 0x0b, 0x89, 0x4c, 0xbd, 0xa2),
        pid = 4,
    };

    [StructLayout(LayoutKind.Sequential)]
    private struct DEVPROPKEY
    {
        public Guid fmtid;
        public uint pid;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SP_DEVINFO_DATA
    {
        public int cbSize;
        public Guid ClassGuid;
        public uint DevInst;
        public IntPtr Reserved;
    }

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr SetupDiGetClassDevsW(IntPtr classGuid, string enumerator, IntPtr hwndParent, int flags);

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiEnumDeviceInfo(IntPtr set, uint index, ref SP_DEVINFO_DATA data);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool SetupDiGetDeviceInstanceIdW(IntPtr set, ref SP_DEVINFO_DATA data, char[] buffer, int size, out int required);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool SetupDiGetDevicePropertyW(IntPtr set, ref SP_DEVINFO_DATA data, ref DEVPROPKEY key,
        out uint propertyType, byte[]? buffer, int bufferSize, out int requiredSize, int flags);

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);

    private static IEnumerable<(string InstanceId, string Description)> EnumeratePresentUsbDevices()
    {
        var found = new List<(string, string)>();
        var set = SetupDiGetClassDevsW(IntPtr.Zero, "USB", IntPtr.Zero, DIGCF_PRESENT | DIGCF_ALLCLASSES);
        if (set == IntPtr.Zero || set == new IntPtr(-1)) return found;
        try
        {
            var data = new SP_DEVINFO_DATA { cbSize = Marshal.SizeOf<SP_DEVINFO_DATA>() };
            var idBuffer = new char[512];
            for (uint i = 0; SetupDiEnumDeviceInfo(set, i, ref data) && i < 4096; i++)
            {
                if (!SetupDiGetDeviceInstanceIdW(set, ref data, idBuffer, idBuffer.Length, out _)) continue;
                var instanceId = new string(idBuffer, 0, Array.IndexOf(idBuffer, '\0') is var n && n >= 0 ? n : idBuffer.Length);
                if (VidPidFromInstanceId(instanceId) == null) continue;

                var key = BusReportedDeviceDesc;
                SetupDiGetDevicePropertyW(set, ref data, ref key, out _, null, 0, out var required, 0);
                if (Marshal.GetLastWin32Error() != ERROR_INSUFFICIENT_BUFFER || required <= 2 || required > 4096) continue;
                var buffer = new byte[required];
                if (!SetupDiGetDevicePropertyW(set, ref data, ref key, out var type, buffer, buffer.Length, out _, 0)) continue;
                if (type != DEVPROP_TYPE_STRING) continue;
                var text = Encoding.Unicode.GetString(buffer).TrimEnd('\0');
                if (!string.IsNullOrWhiteSpace(text)) found.Add((instanceId, text));
            }
        }
        finally
        {
            SetupDiDestroyDeviceInfoList(set);
        }
        return found;
    }
}
