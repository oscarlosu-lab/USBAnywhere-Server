// ─────────────────────────────────────────────────────────────────────────────
// USBAnywhere Server - Offline USB ID Database Service (usb.ids + usb.ids.extra)
// Copyright (c) 2025-2026 oscarlosu-lab - https://github.com/oscarlosu-lab/USBAnywhere-Server
// Licensed under GPL v3
// ─────────────────────────────────────────────────────────────────────────────

using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace USBAnywhere.Server.Services;

/// <summary>
/// Thread-safe offline VID:PID database backed by usb.ids and usb.ids.extra.
/// Used as a language-independent naming fallback when firmware/driver descriptors
/// are missing or generic.
/// </summary>
public sealed class ServerUsbIdsService
{
    public const string PrimaryFileName = "usb.ids";
    public const string ExtraFileName = "usb.ids.extra";

    private static readonly Regex VendorRegex = new(@"^([0-9a-fA-F]{4})\s+(.+)$", RegexOptions.Compiled);
    private static readonly Regex ProductRegex = new(@"^\t([0-9a-fA-F]{4})\s+(.+)$", RegexOptions.Compiled);

    private static readonly Lazy<ServerUsbIdsService> s_shared = new(
        () => new ServerUsbIdsService(
            Path.Combine(AppDomain.CurrentDomain.BaseDirectory, PrimaryFileName),
            Path.Combine(AppDomain.CurrentDomain.BaseDirectory, ExtraFileName),
            loadBuiltIn: true));

    public static ServerUsbIdsService Shared => s_shared.Value;

    private static readonly Dictionary<string, string> BuiltInVendors = new(StringComparer.OrdinalIgnoreCase)
    {
        { "0bda", "Realtek Semiconductor Corp." },
        { "046d", "Logitech, Inc." },
        { "045e", "Microsoft Corp." },
        { "0951", "Kingston Technology" },
        { "0781", "SanDisk Corp." },
        { "05ac", "Apple, Inc." },
        { "1a86", "QinHeng Electronics" },
        { "10c4", "Silicon Labs" },
        { "067b", "Prolific Technology, Inc." },
        { "0403", "Future Technology Devices International, Ltd" },
        { "1d6b", "Linux Foundation" }
    };

    private static readonly Dictionary<string, string> BuiltInProducts = new(StringComparer.OrdinalIgnoreCase)
    {
        { "0bda:8153", "RTL8153 Gigabit Ethernet Adapter" },
        { "0bda:8152", "RTL8152 Fast Ethernet Adapter" },
        { "046d:c52b", "Unifying Receiver" },
        { "1a86:7523", "CH340 Serial" },
        { "10c4:ea60", "CP210x UART Bridge" },
        { "067b:2303", "PL2303 Serial Port" },
        { "0403:6001", "FT232 Serial" }
    };

    private readonly Dictionary<string, string> _vendors = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _products = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _extraVendors = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _extraProducts = new(StringComparer.OrdinalIgnoreCase);

    public ServerUsbIdsService(string? usbIdsPath, string? extraPath, bool loadBuiltIn = true)
    {
        if (loadBuiltIn)
        {
            foreach (var kv in BuiltInVendors) _vendors[kv.Key] = kv.Value;
            foreach (var kv in BuiltInProducts) _products[kv.Key] = kv.Value;
        }

        LoadFile(usbIdsPath, _vendors, _products);
        LoadFile(extraPath, _extraVendors, _extraProducts);
    }

    public int VendorCount => _vendors.Count;
    public int ProductCount => _products.Count;
    public int ExtraVendorCount => _extraVendors.Count;
    public int ExtraProductCount => _extraProducts.Count;

    public string? LookupVendor(int vendorId) => LookupVendor($"{vendorId:x4}");

    public string? LookupVendor(string? vendorId)
    {
        var vid = NormalizeHexId(vendorId);
        if (vid.Length == 0) return null;
        if (_vendors.TryGetValue(vid, out var name)) return name;
        if (_extraVendors.TryGetValue(vid, out var extra)) return extra;
        return null;
    }

    public string? LookupProduct(int vendorId, int productId) => LookupProduct($"{vendorId:x4}", $"{productId:x4}");

    public string? LookupProduct(string? vendorId, string? productId)
    {
        var vid = NormalizeHexId(vendorId);
        var pid = NormalizeHexId(productId);
        if (vid.Length == 0 || pid.Length == 0) return null;
        var key = $"{vid}:{pid}";

        if (_products.TryGetValue(key, out var name) && !UsbDescriptorNames.IsGenericUsbName(name))
            return name;
        if (_extraProducts.TryGetValue(key, out var extra) && !UsbDescriptorNames.IsGenericUsbName(extra))
            return extra;

        return null;
    }

    public string? ResolveName(int vendorId, int productId, UsbDeviceCategory classCategory = UsbDeviceCategory.Unknown)
    {
        var vendor = LookupVendor(vendorId);
        var product = LookupProduct(vendorId, productId);

        if (!string.IsNullOrWhiteSpace(product))
        {
            if (string.IsNullOrWhiteSpace(vendor))
                return product;

            var firstVendorToken = vendor.Split(' ', StringSplitOptions.RemoveEmptyEntries)[0];
            if (product.Contains(vendor, StringComparison.OrdinalIgnoreCase) ||
                product.StartsWith(firstVendorToken, StringComparison.OrdinalIgnoreCase))
            {
                return product;
            }

            return $"{vendor} {product}";
        }

        if (!string.IsNullOrWhiteSpace(vendor))
        {
            if (classCategory != UsbDeviceCategory.Unknown && classCategory != UsbDeviceCategory.Hid)
            {
                return $"{vendor} — {UsbDescriptorNames.GetCategoryLabel(classCategory, "en")}";
            }

            return $"{vendor} ({vendorId:X4}:{productId:X4})";
        }

        return null;
    }

    private static string NormalizeHexId(string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return string.Empty;
        var clean = id.Trim().ToLowerInvariant();
        if (clean.StartsWith("0x", StringComparison.Ordinal))
            clean = clean[2..];
        return clean.Length is > 0 and <= 4 ? clean.PadLeft(4, '0') : string.Empty;
    }

    private static void LoadFile(
        string? filePath,
        Dictionary<string, string> vendors,
        Dictionary<string, string> products)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            return;

        try
        {
            var currentVendor = string.Empty;
            foreach (var line in File.ReadLines(filePath, Encoding.UTF8))
            {
                if (line.Length == 0 || line[0] == '#')
                    continue;

                if (line[0] != '\t' && line[0] != ' ')
                {
                    var match = VendorRegex.Match(line);
                    if (match.Success)
                    {
                        currentVendor = match.Groups[1].Value.ToLowerInvariant();
                        vendors.TryAdd(currentVendor, match.Groups[2].Value.Trim());
                    }
                    else
                    {
                        currentVendor = string.Empty;
                    }
                }
                else if (currentVendor.Length == 4 && line[0] == '\t' && (line.Length < 2 || line[1] != '\t'))
                {
                    var match = ProductRegex.Match(line);
                    if (match.Success)
                    {
                        var pid = match.Groups[1].Value.ToLowerInvariant();
                        var productName = match.Groups[2].Value.Trim();
                        if (!UsbDescriptorNames.IsGenericUsbName(productName))
                        {
                            products.TryAdd($"{currentVendor}:{pid}", productName);
                        }
                    }
                }
            }
        }
        catch (IOException)
        {
            // Offline database is a naming enhancement; enumeration must never fail on read errors.
        }
        catch (UnauthorizedAccessException)
        {
            // Same as above.
        }
    }
}
