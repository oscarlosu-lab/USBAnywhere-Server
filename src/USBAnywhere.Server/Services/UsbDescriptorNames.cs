// ─────────────────────────────────────────────────────────────────────────────
// USBAnywhere Server - USB hardware metadata & string descriptor names
// Copyright (c) 2025-2026 oscarlosu-lab - https://github.com/oscarlosu-lab/USBAnywhere-Server
// Licensed under GPL v3
// ─────────────────────────────────────────────────────────────────────────────

using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace USBAnywhere.Server.Services;

/// <summary>
/// Language-independent USB device category derived from USB-IF class/subclass/protocol
/// codes (DEVPKEY_Device_CompatibleIds) or enriched product descriptors.
/// </summary>
public enum UsbDeviceCategory
{
    Unknown = 0,
    Hid,
    Hub,
    SmartCard,
    Audio,
    Network,
    Serial,
    Storage,
    Printer,
    Mouse,
    Keyboard,
    Bluetooth,
    Camera,
    Display,
    Headset,
    Microphone,
    GameController,
    RgbLighting,
    Mobile
}

/// <summary>
/// Hardware-level metadata extracted from Windows SetupAPI without depending on localized OS names.
/// </summary>
public sealed record UsbHardwareMetadata(
    string? FriendlyName,
    string? OemDriverName,
    string? BusReportedName,
    string Revision,
    UsbDeviceCategory UsbClassCategory);

/// <summary>
/// Reads hardware-level USB properties via SetupAPI (FriendlyName, OEM driver DeviceDesc,
/// bus-reported iProduct, HardwareID REV, and USB-IF CompatibleIds class codes).
/// Also builds the optional "descriptor_names" map returned by the Control API LIST command.
/// </summary>
public static class UsbDescriptorNames
{
    public const int MaxLength = 126;

    private static readonly Regex UsbInstanceRegex = new(
        @"^USB\\VID_([0-9A-F]{4})&PID_([0-9A-F]{4})(?:[\\&]|$)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex OemInfRegex = new(
        @"^oem\d+\.inf$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex RevisionRegex = new(
        @"REV_([0-9A-Fa-f]{4})",
        RegexOptions.CultureInvariant);

    private static readonly HashSet<string> GenericUsbNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "USB Input Device",
        "USB Composite Device",
        "Composite USB Device",
        "Generic USB Hub",
        "USB Root Hub",
        "USB Root Hub (USB 3.0)",
        "USB Mass Storage Device",
        "USB Audio Device",
        "USB Video Device",
        "USB Serial Device",
        "USB Printing Support",
        "USB Device",
        "Unknown USB Device",
        "HID-compliant device",
        "HID-compliant consumer control device",
        "HID-compliant system controller",
        "HID-compliant vendor-defined device",
        "HID-compliant game controller",
        "HID-compliant mouse",
        "HID-compliant keyboard",
        "HID Keyboard Device",
        "HID-compliant touch screen",
        "Dispositivo de entrada USB",
        "Dispositivo compuesto USB",
        "Concentrador USB genérico",
        "Concentrador raíz USB",
        "Dispositivo de almacenamiento masivo USB",
        "Dispositivo de audio USB",
        "Dispositivo de vídeo USB",
        "Dispositivo de video USB",
        "Dispositivo serie USB",
        "Compatibilidad con impresoras USB",
        "Dispositivo compatible con HID",
        "Dispositivo de control del consumidor compatible con HID",
        "Dispositivo definido por el proveedor compatible con HID",
        "Controlador de juego compatible con HID",
        "Dispositivo USB",
        "Dispositivo USB desconocido",
        "USB-Eingabegerät",
        "USB-Verbundgerät",
        "Generischer USB-Hub",
        "USB-Massenspeichergerät",
        "USB-Audiogerät",
        "USB-Videogerät",
        "Serielles USB-Gerät",
        "Périphérique d'entrée USB",
        "Périphérique USB composite",
        "Concentrateur USB générique",
        "Périphérique de stockage de masse USB",
        "Périphérique audio USB",
        "Périphérique vidéo USB",
        "Périphérique série USB",
        "Dispositivo de Entrada USB",
        "Dispositivo Composto USB",
        "Hub USB Genérico",
        "Dispositivo de Áudio USB",
        "Dispositivo Serial USB",
        "Dispositivo di input USB",
        "Dispositivo USB composito",
        "Hub USB generico",
        "Dispositivo di archiviazione di massa USB",
        "Устройство ввода USB",
        "Составное USB устройство",
        "Urządzenie wejściowe USB",
        "Urządzenie kompozytowe USB",
        "USB Giriş Aygıtı",
        "USB Bileşik Aygıt",
        "USB-invoerapparaat",
        "Samengesteld USB-apparaat",
        "USB 输入设备",
        "USB 复合设备",
        "USB 入力デバイス",
        "USB 複合デバイス",
        "USB 입력 장치",
        "USB 복합 장치"
    };

    /// <summary>
    /// Returns true when the string is empty or a generic OS/USB placeholder label rather than a real product name.
    /// </summary>
    public static bool IsGenericUsbName(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return true;
        var trimmed = value.Trim();
        if (GenericUsbNames.Contains(trimmed)) return true;
        return trimmed.StartsWith("HID-compliant ", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("Dispositivo compatible con HID", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("USB Root Hub", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("Concentrador raíz USB", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Returns true when an INF filename is a third-party vendor package (e.g. oem49.inf).</summary>
    public static bool IsOemInfPath(string? infPath)
    {
        if (string.IsNullOrWhiteSpace(infPath)) return false;
        var fileName = Path.GetFileName(infPath.Trim());
        return OemInfRegex.IsMatch(fileName);
    }

    /// <summary>
    /// Sanitizes, strips generic OS placeholders, deduplicates, and collapses redundant child
    /// interface names (e.g. "Cam Sync V3" + "Cam Sync V3 Mic" -> "Cam Sync V3").
    /// </summary>
    public static string CollapseDistinctNames(IEnumerable<string?>? candidates)
    {
        if (candidates == null) return string.Empty;

        var kept = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in candidates)
        {
            var clean = Sanitize(raw);
            if (clean == null || IsGenericUsbName(clean)) continue;
            if (seen.Add(clean))
                kept.Add(clean);
        }

        if (kept.Count <= 1)
            return kept.Count == 1 ? kept[0] : string.Empty;

        var collapsed = kept
            .Where(item => !kept.Any(other =>
                !ReferenceEquals(other, item) &&
                item.Length > other.Length &&
                item.StartsWith(other, StringComparison.OrdinalIgnoreCase) &&
                char.IsWhiteSpace(item[other.Length])))
            .ToList();

        return string.Join(", ", collapsed);
    }

    /// <summary>Returns the specificity rank for choosing the most informative USB-IF category.</summary>
    public static int GetCategoryRank(UsbDeviceCategory category) => category switch
    {
        UsbDeviceCategory.Keyboard or UsbDeviceCategory.Mouse => 95,
        UsbDeviceCategory.Camera or UsbDeviceCategory.Bluetooth => 90,
        UsbDeviceCategory.Printer or UsbDeviceCategory.Storage => 85,
        UsbDeviceCategory.Serial or UsbDeviceCategory.Network => 80,
        UsbDeviceCategory.Display or UsbDeviceCategory.Headset or UsbDeviceCategory.Microphone or
        UsbDeviceCategory.GameController or UsbDeviceCategory.RgbLighting or UsbDeviceCategory.Mobile => 75,
        UsbDeviceCategory.Audio => 70,
        UsbDeviceCategory.SmartCard => 65,
        UsbDeviceCategory.Hub => 40,
        UsbDeviceCategory.Hid => 20,
        _ => 0
    };

    public static UsbDeviceCategory PickMoreSpecificCategory(UsbDeviceCategory a, UsbDeviceCategory b) =>
        GetCategoryRank(b) > GetCategoryRank(a) ? b : a;

    /// <summary>Classifies a device using USB-IF class/subclass/protocol compatible IDs.</summary>
    public static UsbDeviceCategory ClassifyCompatibleIds(IEnumerable<string>? compatibleIds)
    {
        var best = UsbDeviceCategory.Unknown;
        if (compatibleIds == null) return best;

        foreach (var raw in compatibleIds)
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;
            var upper = raw.Trim().ToUpperInvariant();
            if (!upper.StartsWith(@"USB\CLASS_", StringComparison.Ordinal)) continue;

            UsbDeviceCategory candidate;
            if (upper.StartsWith(@"USB\CLASS_03&SUBCLASS_01&PROT_01", StringComparison.Ordinal))
                candidate = UsbDeviceCategory.Keyboard;
            else if (upper.StartsWith(@"USB\CLASS_03&SUBCLASS_01&PROT_02", StringComparison.Ordinal))
                candidate = UsbDeviceCategory.Mouse;
            else if (upper.StartsWith(@"USB\CLASS_0E", StringComparison.Ordinal) || upper.StartsWith(@"USB\CLASS_06", StringComparison.Ordinal))
                candidate = UsbDeviceCategory.Camera;
            else if (upper.StartsWith(@"USB\CLASS_E0&SUBCLASS_01&PROT_01", StringComparison.Ordinal))
                candidate = UsbDeviceCategory.Bluetooth;
            else if (upper.StartsWith(@"USB\CLASS_07", StringComparison.Ordinal))
                candidate = UsbDeviceCategory.Printer;
            else if (upper.StartsWith(@"USB\CLASS_08", StringComparison.Ordinal))
                candidate = UsbDeviceCategory.Storage;
            else if (upper.StartsWith(@"USB\CLASS_02&SUBCLASS_06", StringComparison.Ordinal) ||
                     upper.StartsWith(@"USB\CLASS_02&SUBCLASS_0D", StringComparison.Ordinal) ||
                     upper.StartsWith(@"USB\CLASS_E0", StringComparison.Ordinal))
                candidate = UsbDeviceCategory.Network;
            else if (upper.StartsWith(@"USB\CLASS_02", StringComparison.Ordinal))
                candidate = UsbDeviceCategory.Serial;
            else if (upper.StartsWith(@"USB\CLASS_01", StringComparison.Ordinal))
                candidate = UsbDeviceCategory.Audio;
            else if (upper.StartsWith(@"USB\CLASS_0B", StringComparison.Ordinal))
                candidate = UsbDeviceCategory.SmartCard;
            else if (upper.StartsWith(@"USB\CLASS_09", StringComparison.Ordinal))
                candidate = UsbDeviceCategory.Hub;
            else if (upper.StartsWith(@"USB\CLASS_03", StringComparison.Ordinal))
                candidate = UsbDeviceCategory.Hid;
            else
                candidate = UsbDeviceCategory.Unknown;

            best = PickMoreSpecificCategory(best, candidate);
        }

        return best;
    }

    public static string GetCategoryLabel(UsbDeviceCategory category, string language = "en")
    {
        bool isEs = string.Equals(language, "es", StringComparison.OrdinalIgnoreCase);
        return category switch
        {
            UsbDeviceCategory.RgbLighting => isEs ? "Iluminación RGB" : "RGB / LED",
            UsbDeviceCategory.Keyboard => isEs ? "Teclado" : "Keyboard",
            UsbDeviceCategory.Mouse => isEs ? "Ratón" : "Mouse",
            UsbDeviceCategory.GameController => isEs ? "Mando / Juego" : "Game Controller",
            UsbDeviceCategory.Headset => isEs ? "Auriculares" : "Headset",
            UsbDeviceCategory.Camera => isEs ? "Cámara / Webcam" : "Camera",
            UsbDeviceCategory.Microphone => isEs ? "Micrófono" : "Microphone",
            UsbDeviceCategory.Display => isEs ? "Pantalla" : "Display",
            UsbDeviceCategory.Storage => isEs ? "Almacenamiento" : "Storage",
            UsbDeviceCategory.Hub => isEs ? "Hub USB" : "USB Hub",
            UsbDeviceCategory.Bluetooth => "Bluetooth",
            UsbDeviceCategory.Printer => isEs ? "Impresora" : "Printer",
            UsbDeviceCategory.Mobile => isEs ? "Móvil / Tablet" : "Mobile Device",
            UsbDeviceCategory.Audio => isEs ? "Dispositivo de Audio" : "Audio Device",
            UsbDeviceCategory.Network => isEs ? "Red / Ethernet" : "Network",
            UsbDeviceCategory.Serial => isEs ? "Serie / UART" : "Serial / UART",
            UsbDeviceCategory.SmartCard => isEs ? "Tarjeta inteligente" : "Smart Card",
            _ => isEs ? "Dispositivo USB" : "USB Device"
        };
    }

    /// <summary>
    /// Reads full hardware metadata for all present USB devices in a single SetupAPI pass.
    /// </summary>
    public static IReadOnlyDictionary<string, UsbHardwareMetadata> ReadHardwareMetadata()
    {
        var result = new Dictionary<string, UsbHardwareMetadata>(StringComparer.OrdinalIgnoreCase);
        if (!OperatingSystem.IsWindows()) return result;

        try
        {
            var accumulators = new Dictionary<string, MetadataAccumulator>(StringComparer.OrdinalIgnoreCase);
            foreach (var node in EnumeratePresentUsbNodes())
            {
                var parsed = ParseUsbInstanceId(node.InstanceId);
                if (parsed == null) continue;

                var (vidPid, isInterface) = parsed.Value;
                if (!accumulators.TryGetValue(vidPid, out var acc))
                {
                    acc = new MetadataAccumulator();
                    accumulators[vidPid] = acc;
                }

                if (!string.IsNullOrWhiteSpace(node.FriendlyName))
                {
                    if (isInterface) acc.FriendlyInterface.Add(node.FriendlyName);
                    else acc.FriendlyRoot.Add(node.FriendlyName);
                }

                if (IsOemInfPath(node.DriverInfPath) && !string.IsNullOrWhiteSpace(node.DeviceDesc))
                {
                    if (isInterface) acc.OemDescInterface.Add(node.DeviceDesc);
                    else acc.OemDescRoot.Add(node.DeviceDesc);
                }

                if (!string.IsNullOrWhiteSpace(node.BusReportedDesc))
                {
                    if (isInterface) acc.BusReportedInterface.Add(node.BusReportedDesc);
                    else acc.BusReportedRoot.Add(node.BusReportedDesc);
                }

                if (acc.Revision.Length == 0)
                {
                    acc.Revision = ExtractFirstRevision(node.InstanceId, node.HardwareIds);
                }

                var nodeClass = ClassifyCompatibleIds(node.CompatibleIds);
                acc.Category = PickMoreSpecificCategory(acc.Category, nodeClass);
            }

            foreach (var (vidPid, acc) in accumulators)
            {
                var friendly = CollapseDistinctNames(acc.FriendlyRoot);
                if (friendly.Length == 0) friendly = CollapseDistinctNames(acc.FriendlyInterface);

                var oemDesc = CollapseDistinctNames(acc.OemDescRoot);
                if (oemDesc.Length == 0) oemDesc = CollapseDistinctNames(acc.OemDescInterface);

                var busReported = CollapseDistinctNames(acc.BusReportedRoot);
                if (busReported.Length == 0) busReported = CollapseDistinctNames(acc.BusReportedInterface);

                result[vidPid] = new UsbHardwareMetadata(
                    friendly.Length > 0 ? friendly : null,
                    oemDesc.Length > 0 ? oemDesc : null,
                    busReported.Length > 0 ? busReported : null,
                    acc.Revision,
                    acc.Category);
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or ExternalException)
        {
            // Metadata enrichment is best-effort and must never break device listing.
        }

        return result;
    }

    /// <summary>Maps "VVVV:PPPP" (upper-case) to the best non-generic hardware product string of present USB devices.</summary>
    public static IReadOnlyDictionary<string, string> ReadBusReportedProducts()
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (vidPid, meta) in ReadHardwareMetadata())
        {
            var best = !string.IsNullOrWhiteSpace(meta.BusReportedName) ? meta.BusReportedName :
                       !string.IsNullOrWhiteSpace(meta.FriendlyName) ? meta.FriendlyName :
                       meta.OemDriverName;
            if (!string.IsNullOrWhiteSpace(best) && !IsGenericUsbName(best))
            {
                result[vidPid] = best;
            }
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

    public static (string VidPid, bool IsInterface)? ParseUsbInstanceId(string? instanceId)
    {
        if (string.IsNullOrEmpty(instanceId)) return null;
        var m = UsbInstanceRegex.Match(instanceId);
        if (!m.Success) return null;
        var isInterface = instanceId.IndexOf("&MI_", StringComparison.OrdinalIgnoreCase) >= 0;
        return ($"{m.Groups[1].Value.ToUpperInvariant()}:{m.Groups[2].Value.ToUpperInvariant()}", isInterface);
    }

    /// <summary>"USB\VID_046D&amp;PID_C52B\..." -> "046D:C52B". Interface nodes (&amp;MI_xx) are skipped.</summary>
    public static string? VidPidFromInstanceId(string? instanceId)
    {
        var parsed = ParseUsbInstanceId(instanceId);
        if (parsed == null || parsed.Value.IsInterface) return null;
        return parsed.Value.VidPid;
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
            else if (!char.IsControl(ch) && ch != '\uFFFD')
            {
                sb.Append(ch);
                lastSpace = false;
            }
        }
        var text = sb.ToString().Trim();
        if (text.Length > MaxLength) text = text[..MaxLength].TrimEnd();
        return text.Length == 0 ? null : text;
    }

    private static string ExtractFirstRevision(string instanceId, IReadOnlyList<string> hardwareIds)
    {
        var match = RevisionRegex.Match(instanceId);
        if (match.Success) return match.Groups[1].Value.ToUpperInvariant();

        foreach (var id in hardwareIds)
        {
            match = RevisionRegex.Match(id);
            if (match.Success) return match.Groups[1].Value.ToUpperInvariant();
        }
        return string.Empty;
    }

    private sealed class MetadataAccumulator
    {
        public List<string> FriendlyRoot { get; } = new();
        public List<string> FriendlyInterface { get; } = new();
        public List<string> OemDescRoot { get; } = new();
        public List<string> OemDescInterface { get; } = new();
        public List<string> BusReportedRoot { get; } = new();
        public List<string> BusReportedInterface { get; } = new();
        public string Revision { get; set; } = string.Empty;
        public UsbDeviceCategory Category { get; set; } = UsbDeviceCategory.Unknown;
    }

    private sealed record SetupApiNode(
        string InstanceId,
        string? FriendlyName,
        string? DeviceDesc,
        string? DriverInfPath,
        string? BusReportedDesc,
        IReadOnlyList<string> HardwareIds,
        IReadOnlyList<string> CompatibleIds);

    // ── SetupAPI ────────────────────────────────────────────────────────────

    private const int DIGCF_PRESENT = 0x02;
    private const int DIGCF_ALLCLASSES = 0x04;
    private const int ERROR_INSUFFICIENT_BUFFER = 122;
    private const uint DEVPROP_TYPE_STRING = 0x12;
    private const uint DEVPROP_TYPE_STRING_LIST = 0x2012;

    // DEVPKEY_Device_DeviceDesc {a45c254e-df1c-4efd-8020-67d146a850e0}, 2
    private static readonly DEVPROPKEY DeviceDescPropKey = new()
    {
        fmtid = new Guid(0xa45c254e, 0xdf1c, 0x4efd, 0x80, 0x20, 0x67, 0xd1, 0x46, 0xa8, 0x50, 0xe0),
        pid = 2,
    };

    // DEVPKEY_Device_HardwareIds {a45c254e-df1c-4efd-8020-67d146a850e0}, 3
    private static readonly DEVPROPKEY HardwareIdsPropKey = new()
    {
        fmtid = new Guid(0xa45c254e, 0xdf1c, 0x4efd, 0x80, 0x20, 0x67, 0xd1, 0x46, 0xa8, 0x50, 0xe0),
        pid = 3,
    };

    // DEVPKEY_Device_CompatibleIds {a45c254e-df1c-4efd-8020-67d146a850e0}, 4
    private static readonly DEVPROPKEY CompatibleIdsPropKey = new()
    {
        fmtid = new Guid(0xa45c254e, 0xdf1c, 0x4efd, 0x80, 0x20, 0x67, 0xd1, 0x46, 0xa8, 0x50, 0xe0),
        pid = 4,
    };

    // DEVPKEY_Device_FriendlyName {a45c254e-df1c-4efd-8020-67d146a850e0}, 14
    private static readonly DEVPROPKEY FriendlyNamePropKey = new()
    {
        fmtid = new Guid(0xa45c254e, 0xdf1c, 0x4efd, 0x80, 0x20, 0x67, 0xd1, 0x46, 0xa8, 0x50, 0xe0),
        pid = 14,
    };

    // DEVPKEY_Device_DriverInfPath {a8b865dd-2e3d-4094-ad97-e593a70c75d6}, 5
    private static readonly DEVPROPKEY DriverInfPathPropKey = new()
    {
        fmtid = new Guid(0xa8b865dd, 0x2e3d, 0x4094, 0xad, 0x97, 0xe5, 0x93, 0xa7, 0x0c, 0x75, 0xd6),
        pid = 5,
    };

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

    private static string? ReadStringProperty(IntPtr set, ref SP_DEVINFO_DATA data, DEVPROPKEY key)
    {
        SetupDiGetDevicePropertyW(set, ref data, ref key, out _, null, 0, out var required, 0);
        if (Marshal.GetLastWin32Error() != ERROR_INSUFFICIENT_BUFFER || required <= 2 || required > 4096)
            return null;
        var buffer = new byte[required];
        if (!SetupDiGetDevicePropertyW(set, ref data, ref key, out var type, buffer, buffer.Length, out _, 0))
            return null;
        if (type != DEVPROP_TYPE_STRING)
            return null;
        var text = Encoding.Unicode.GetString(buffer).TrimEnd('\0');
        return string.IsNullOrWhiteSpace(text) ? null : text;
    }

    private static IReadOnlyList<string> ReadStringListProperty(IntPtr set, ref SP_DEVINFO_DATA data, DEVPROPKEY key)
    {
        SetupDiGetDevicePropertyW(set, ref data, ref key, out _, null, 0, out var required, 0);
        if (Marshal.GetLastWin32Error() != ERROR_INSUFFICIENT_BUFFER || required <= 2 || required > 16384)
            return Array.Empty<string>();
        var buffer = new byte[required];
        if (!SetupDiGetDevicePropertyW(set, ref data, ref key, out var type, buffer, buffer.Length, out _, 0))
            return Array.Empty<string>();
        if (type != DEVPROP_TYPE_STRING_LIST)
            return Array.Empty<string>();
        var raw = Encoding.Unicode.GetString(buffer);
        var parts = raw.Split('\0', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length == 0 ? Array.Empty<string>() : parts;
    }

    private static List<SetupApiNode> EnumeratePresentUsbNodes()
    {
        var found = new List<SetupApiNode>();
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
                if (ParseUsbInstanceId(instanceId) == null) continue;

                found.Add(new SetupApiNode(
                    instanceId,
                    ReadStringProperty(set, ref data, FriendlyNamePropKey),
                    ReadStringProperty(set, ref data, DeviceDescPropKey),
                    ReadStringProperty(set, ref data, DriverInfPathPropKey),
                    ReadStringProperty(set, ref data, BusReportedDeviceDesc),
                    ReadStringListProperty(set, ref data, HardwareIdsPropKey),
                    ReadStringListProperty(set, ref data, CompatibleIdsPropKey)));
            }
        }
        finally
        {
            SetupDiDestroyDeviceInfoList(set);
        }
        return found;
    }
}
