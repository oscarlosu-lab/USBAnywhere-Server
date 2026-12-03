using System;
using System.Collections.Generic;
using USBAnywhere.Server.Models;
using USBAnywhere.Server.Services;
using Xunit;

namespace USBAnywhere.Server.Tests;

public class ServerImprovementsTests
{
    [Fact]
    public void ResolveInstalledUsbipdPath_RequiresDevicesSubkey()
    {
        var path = DriverInstaller.ResolveInstalledUsbipdPath(
            hasDevicesSubkey: false,
            applicationFolder: @"C:\Program Files\usbipd-win",
            programFilesFolder: @"C:\Program Files",
            fileExists: _ => true);

        Assert.Null(path);
    }

    [Fact]
    public void ResolveInstalledUsbipdPath_UsesApplicationFolderOrProgramFilesFallback()
    {
        var customPath = DriverInstaller.ResolveInstalledUsbipdPath(
            hasDevicesSubkey: true,
            applicationFolder: @"D:\Tools\usbipd-win",
            programFilesFolder: @"C:\Program Files",
            fileExists: p => string.Equals(p, @"D:\Tools\usbipd-win\usbipd.exe", StringComparison.OrdinalIgnoreCase));

        Assert.Equal(@"D:\Tools\usbipd-win\usbipd.exe", customPath);

        var fallbackPath = DriverInstaller.ResolveInstalledUsbipdPath(
            hasDevicesSubkey: true,
            applicationFolder: null,
            programFilesFolder: @"C:\Program Files",
            fileExists: p => string.Equals(p, @"C:\Program Files\usbipd-win\usbipd.exe", StringComparison.OrdinalIgnoreCase));

        Assert.Equal(@"C:\Program Files\usbipd-win\usbipd.exe", fallbackPath);

        var missingFile = DriverInstaller.ResolveInstalledUsbipdPath(
            hasDevicesSubkey: true,
            applicationFolder: @"C:\Program Files\usbipd-win",
            programFilesFolder: @"C:\Program Files",
            fileExists: _ => false);

        Assert.Null(missingFile);

        var relativePath = DriverInstaller.ResolveInstalledUsbipdPath(
            hasDevicesSubkey: true,
            applicationFolder: @"relative\usbipd-win",
            programFilesFolder: @"C:\Program Files",
            fileExists: _ => true);

        Assert.Null(relativePath);
    }

    [Theory]
    [InlineData("VID_346E&PID_0004", "346E:0004")]
    [InlineData("VID_044F&PID_0402&MI_01", "044F:0402")]
    [InlineData("vid_231d&pid_0200", "231D:0200")]
    [InlineData("VID_ZZZZ&PID_0001", null)]
    [InlineData("invalid", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void TryExtractVidPidKey_ParsesValidOemSubkeyNames(string? subkey, string? expected)
    {
        Assert.Equal(expected, GameControllerNameService.TryExtractVidPidKey(subkey));
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("", true)]
    [InlineData("USB Input Device", true)]
    [InlineData("Dispositivo de entrada USB", true)]
    [InlineData("HID-compliant game controller", true)]
    [InlineData("MOZA R9 Base", false)]
    [InlineData("VKBsim Gladiator EVO R", false)]
    [InlineData("DualSense Wireless Controller", false)]
    public void IsGenericControllerName_FiltersGenericNamesOnly(string? name, bool expectedGeneric)
    {
        Assert.Equal(expectedGeneric, GameControllerNameService.IsGenericControllerName(name));
    }

    [Fact]
    public void GameControllerNameService_Apply_ResolvesAndJoinsOemNamesSafely()
    {
        var devices = new List<LocalUsbDevice>
        {
            new() { BusId = "1-1", VendorId = 0x346E, ProductId = 0x0004, Name = "USB Input Device", Description = "USB Input Device" },
            new() { BusId = "1-2", VendorId = 0x044F, ProductId = 0xB679, Name = "USB Composite Device", Description = "Thrustmaster HID" },
            new() { BusId = "1-3", VendorId = 0x046D, ProductId = 0xC52B, Name = "Logitech Unifying Receiver", Description = "Unifying Receiver" }
        };

        var map = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase)
        {
            ["346E:0004"] = new[] { "MOZA R9 Base" },
            ["044F:B679"] = new[] { "USB Input Device", "T-Rudder", "T-Rudder", "TWCS Throttle", "T.16000M", "Extra Ignored" }
        };

        GameControllerNameService.Apply(devices, map);

        Assert.Equal("MOZA R9 Base", devices[0].Name);
        Assert.Equal("USB Input Device", devices[0].Description);
        Assert.Equal("T-Rudder / TWCS Throttle / T.16000M", devices[1].Name);
        Assert.Equal("Logitech Unifying Receiver", devices[2].Name);
    }

    [Theory]
    [InlineData(0x3416)]
    [InlineData(0x346E)]
    [InlineData(0x044F)]
    [InlineData(0x0EB7)]
    [InlineData(0x231D)]
    [InlineData(0x3344)]
    [InlineData(0x4098)]
    public void DeviceIconHelper_DetectsSimRacingAndFlightSimVendors(int vendorId)
    {
        Assert.Equal("🎮", DeviceIconHelper.GetIcon(vendorId, 0x0001, "Unknown Device"));
    }

    [Theory]
    [InlineData("VKB Gladiator Joystick")]
    [InlineData("TWCS Throttle")]
    [InlineData("MFG Crosswind Rudder Pedals")]
    [InlineData("Direct Drive Wheel")]
    [InlineData("HOTAS Warthog")]
    [InlineData("Honeycomb Alpha Yoke")]
    public void DeviceIconHelper_DetectsSimKeywordsAndLocalizesType(string description)
    {
        Assert.Equal("🎮", DeviceIconHelper.GetIcon(0, 0, description));
        Assert.Equal("Game Controller", DeviceIconHelper.GetLocalizedTypeName(0, 0, description, "en"));
        Assert.Equal("Mando / Juego", DeviceIconHelper.GetLocalizedTypeName(0, 0, description, "es"));
    }
}
