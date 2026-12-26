// ─────────────────────────────────────────────────────────────────────────────
// USBAnywhere Server - Device Icon Helper
// Copyright (c) 2025-2026 oscarlosu-lab - https://github.com/oscarlosu-lab/USBAnywhere-Server
// Licensed under GPL v3
// ─────────────────────────────────────────────────────────────────────────────

using System.Text.RegularExpressions;

namespace USBAnywhere.Server.Services;

public static class DeviceIconHelper
{
    private static readonly Regex KbWordRegex = new(@"\bkb\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex MicWordRegex = new(@"\bmic\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex CamWordRegex = new(@"\bcam\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly string[] NonGameControllerKeywords =
    {
        "led controller",
        "rgb controller",
        "fan controller",
        "host controller",
        "hub controller",
        "bus controller",
        "usb controller",
        "storage controller",
        "sata controller",
        "nvme controller",
        "raid controller",
        "network controller",
        "ethernet controller",
        "audio controller",
        "display controller",
        "memory controller",
        "system controller",
        "embedded controller",
        "smbus controller",
        "pci controller",
        "acpi controller"
    };

    private static bool IsNonGameController(string descLower)
    {
        foreach (var kw in NonGameControllerKeywords)
        {
            if (descLower.Contains(kw, StringComparison.Ordinal))
                return true;
        }
        return false;
    }

    private static bool IsRgbLighting(string descLower) =>
        descLower.Contains("aura") ||
        descLower.Contains("led controller") ||
        descLower.Contains("rgb controller") ||
        descLower.Contains("mystic light") ||
        descLower.Contains("polychrome") ||
        descLower.Contains("icue") ||
        descLower.Contains("lighting");

    private static bool IsKeyboard(string descLower) =>
        descLower.Contains("keyboard") || descLower.Contains("teclado") || descLower.Contains("keypad") ||
        KbWordRegex.IsMatch(descLower);

    private static bool IsCamera(string descLower) =>
        descLower.Contains("webcam") || descLower.Contains("camera") || descLower.Contains("cámara") ||
        CamWordRegex.IsMatch(descLower);

    private static bool IsMicrophone(string descLower) =>
        descLower.Contains("microphone") || descLower.Contains("micrófono") || descLower.Contains("microfono") ||
        MicWordRegex.IsMatch(descLower);

    private static bool IsDisplay(string descLower) =>
        descLower.Contains("display") || descLower.Contains("extscreen") || descLower.Contains("monitor");

    private static bool IsGameController(string descLower) =>
        descLower.Contains("gamepad") || descLower.Contains("joystick") ||
        descLower.Contains("wheel") || descLower.Contains("volante") || descLower.Contains("throttle") ||
        descLower.Contains("rudder") || descLower.Contains("pedal") || descLower.Contains("hotas") ||
        descLower.Contains("yoke") ||
        (descLower.Contains("controller") && !IsNonGameController(descLower));
    private static readonly Dictionary<int, string> KnownVendors = new()
    {
        { 0x046D, "🎮" }, // Logitech
        { 0x045E, "⌨️" }, // Microsoft
        { 0x1532, "🎮" }, // Razer
        { 0x1038, "🎮" }, // SteelSeries
        { 0x1B1C, "🎮" }, // Corsair
        { 0x054C, "🎮" }, // Sony
        { 0x3416, "🎮" }, // CAMMUS
        { 0x346E, "🎮" }, // Moza Racing
        { 0x044F, "🎮" }, // Thrustmaster
        { 0x0EB7, "🎮" }, // Fanatec
        { 0x231D, "🎮" }, // VKB
        { 0x3344, "🎮" }, // VIRPIL
        { 0x4098, "🎮" }, // WinWing
        { 0x057E, "🎮" }, // Nintendo
        { 0x0781, "💾" }, // SanDisk
        { 0x0951, "💾" }, // Kingston
        { 0x04E8, "📱" }, // Samsung
        { 0x05AC, "📱" }, // Apple
        { 0x12D1, "📱" }, // Huawei
        { 0x2717, "📱" }, // Xiaomi
        { 0x18D1, "📱" }, // Google
        { 0x04A9, "📷" }, // Canon
        { 0x04B0, "📷" }, // Nikon
        { 0x056A, "🖊️" }, // Wacom
        { 0x047F, "🎧" }, // Plantronics
        { 0x0B0E, "🎧" }, // Jabra
        { 0x0D8C, "🎤" }, // Blue Microphones
        { 0x19F7, "🎤" }, // RODE
        { 0x1235, "🎵" }, // Focusrite
        { 0x1397, "🎵" }, // Behringer
        { 0x1A86, "🔌" }, // QinHeng CH340
    };

    public static string GetIcon(int vendorId, int productId, string description) =>
        GetIcon(vendorId, productId, description, UsbDeviceCategory.Unknown);

    public static string GetIcon(int vendorId, int productId, string description, UsbDeviceCategory classCategory)
    {
        if (KnownVendors.TryGetValue(vendorId, out var vendorIcon))
        {
            return vendorIcon;
        }

        var descLower = (description ?? "").ToLowerInvariant();

        if (IsRgbLighting(descLower))
            return "💡";
        if (IsKeyboard(descLower))
            return "⌨️";
        if (descLower.Contains("mouse") || descLower.Contains("ratón") || descLower.Contains("raton"))
            return "🖱️";
        if (IsGameController(descLower))
            return "🎮";
        if (descLower.Contains("headset") || descLower.Contains("headphone") || descLower.Contains("auricular"))
            return "🎧";
        if (IsCamera(descLower))
            return "📹";
        if (IsMicrophone(descLower))
            return "🎤";
        if (IsDisplay(descLower))
            return "🖥️";
        if (descLower.Contains("storage") || descLower.Contains("flash") || descLower.Contains("usb drive") || descLower.Contains("pendrive") || descLower.Contains("masivo"))
            return "💾";
        if (descLower.Contains("hub"))
            return "🔌";
        if (descLower.Contains("bluetooth"))
            return "📶";
        if (descLower.Contains("printer") || descLower.Contains("impresora"))
            return "🖨️";
        if (descLower.Contains("phone") || descLower.Contains("android") || descLower.Contains("móvil"))
            return "📱";
        if (descLower.Contains("tablet") || descLower.Contains("ipad"))
            return "📱";
        if (descLower.Contains("audio") || descLower.Contains("sound") || descLower.Contains("sonido"))
            return "🔊";
        if (descLower.Contains("network") || descLower.Contains("ethernet") || descLower.Contains("wifi"))
            return "🌐";

        return classCategory switch
        {
            UsbDeviceCategory.RgbLighting => "💡",
            UsbDeviceCategory.Keyboard => "⌨️",
            UsbDeviceCategory.Mouse => "🖱️",
            UsbDeviceCategory.GameController => "🎮",
            UsbDeviceCategory.Headset => "🎧",
            UsbDeviceCategory.Camera => "📹",
            UsbDeviceCategory.Microphone => "🎤",
            UsbDeviceCategory.Display => "🖥️",
            UsbDeviceCategory.Storage => "💾",
            UsbDeviceCategory.Hub => "🔌",
            UsbDeviceCategory.Bluetooth => "📶",
            UsbDeviceCategory.Printer => "🖨️",
            UsbDeviceCategory.Mobile => "📱",
            UsbDeviceCategory.Audio => "🔊",
            UsbDeviceCategory.Network => "🌐",
            UsbDeviceCategory.SmartCard => "💳",
            _ => "🔌"
        };
    }

    public static string GetTypeName(int vendorId, int productId, string description)
    {
        return GetLocalizedTypeName(vendorId, productId, description, "en", UsbDeviceCategory.Unknown);
    }

    public static string GetTypeName(int vendorId, int productId, string description, UsbDeviceCategory classCategory)
    {
        return GetLocalizedTypeName(vendorId, productId, description, "en", classCategory);
    }

    public static string GetLocalizedTypeName(int vendorId, int productId, string description, string language = "en")
    {
        return GetLocalizedTypeName(vendorId, productId, description, language, UsbDeviceCategory.Unknown);
    }

    public static string GetLocalizedTypeName(int vendorId, int productId, string description, string language, UsbDeviceCategory classCategory)
    {
        bool isEs = string.Equals(language, "es", StringComparison.OrdinalIgnoreCase);
        var descLower = (description ?? "").ToLowerInvariant();

        if (IsRgbLighting(descLower)) return isEs ? "Iluminación RGB" : "RGB / LED";
        if (IsKeyboard(descLower)) return isEs ? "Teclado" : "Keyboard";
        if (descLower.Contains("mouse") || descLower.Contains("ratón") || descLower.Contains("raton")) return isEs ? "Ratón" : "Mouse";
        if (IsGameController(descLower)) return isEs ? "Mando / Juego" : "Game Controller";
        if (descLower.Contains("headset") || descLower.Contains("headphone") || descLower.Contains("auricular")) return isEs ? "Auriculares" : "Headset";
        if (IsCamera(descLower)) return isEs ? "Cámara / Webcam" : "Camera";
        if (IsMicrophone(descLower)) return isEs ? "Micrófono" : "Microphone";
        if (IsDisplay(descLower)) return isEs ? "Pantalla" : "Display";
        if (descLower.Contains("storage") || descLower.Contains("flash") || descLower.Contains("drive") || descLower.Contains("masivo")) return isEs ? "Almacenamiento" : "Storage";
        if (descLower.Contains("hub")) return isEs ? "Hub USB" : "USB Hub";
        if (descLower.Contains("bluetooth")) return "Bluetooth";
        if (descLower.Contains("printer") || descLower.Contains("impresora")) return isEs ? "Impresora" : "Printer";
        if (descLower.Contains("phone") || descLower.Contains("android")) return isEs ? "Móvil / Tablet" : "Mobile Device";
        if (descLower.Contains("audio") || descLower.Contains("sound") || descLower.Contains("sonido")) return isEs ? "Dispositivo de Audio" : "Audio Device";
        if (descLower.Contains("serial") || descLower.Contains("ch340") || descLower.Contains("cp210") || descLower.Contains("ftdi")) return isEs ? "Serie / UART" : "Serial / UART";

        if (classCategory != UsbDeviceCategory.Unknown && classCategory != UsbDeviceCategory.Hid)
            return UsbDescriptorNames.GetCategoryLabel(classCategory, language);

        return isEs ? "Dispositivo USB" : "USB Device";
    }
}
