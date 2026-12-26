using System.Text.Json;
using USBAnywhere.Server.Services;
using Xunit;

namespace USBAnywhere.Server.Tests;

public class UsbDescriptorNamesTests
{
    [Theory]
    [InlineData(@"USB\VID_046D&PID_C52B\5&2A0B3C4&0&3", "046D:C52B")]
    [InlineData(@"usb\vid_1a2b&pid_00ff\ABC123", "1A2B:00FF")]
    [InlineData(@"USB\VID_046D&PID_C52B&MI_00\6&1234&0&0000", null)]
    [InlineData(@"USB\ROOT_HUB30\4&1234&0&0", null)]
    [InlineData(@"HID\VID_046D&PID_C52B\7&1", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void VidPidFromInstanceId_ParsesOnlyComposites(string? instanceId, string? expected)
    {
        Assert.Equal(expected, UsbDescriptorNames.VidPidFromInstanceId(instanceId));
    }

    [Theory]
    [InlineData("  Gadget\r\n\t3000  ", "Gadget 3000")]
    [InlineData("Bad\u0007Bell", "BadBell")]
    [InlineData("��", null)]
    [InlineData("   ", null)]
    [InlineData(null, null)]
    public void Sanitize_CleansDescriptorText(string? input, string? expected)
    {
        Assert.Equal(expected, UsbDescriptorNames.Sanitize(input));
    }

    [Fact]
    public void Sanitize_CapsLength()
    {
        var value = UsbDescriptorNames.Sanitize(new string('X', 400));
        Assert.Equal(UsbDescriptorNames.MaxLength, value!.Length);
    }

    [Fact]
    public void Build_MapsBusIdsByVidPidAndSkipsUnknown()
    {
        var products = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["5555:0001"] = "Gadget 3000",
            ["1234:ABCD"] = "  ",
        };
        var map = UsbDescriptorNames.Build(
            new[] { ("1-3", "5555:0001"), ("1-4", "1234:ABCD"), ("1-5", "9999:0000"), ("", "5555:0001") },
            products);

        Assert.Single(map);
        Assert.Equal("Gadget 3000", map["1-3"]["product"]);
    }

    [Fact]
    public void Build_SerializesAsAdditiveListField()
    {
        var map = UsbDescriptorNames.Build(new[] { ("2-1", "5555:0001") },
            new Dictionary<string, string> { ["5555:0001"] = "Gadget" });
        var json = JsonSerializer.Serialize(new { status = "OK", devices = new[] { "2-1 : Gadget [Local] (5555:0001)" }, descriptor_names = map });
        using var doc = JsonDocument.Parse(json);
        Assert.Equal("OK", doc.RootElement.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Array, doc.RootElement.GetProperty("devices").ValueKind);
        Assert.Equal("Gadget", doc.RootElement.GetProperty("descriptor_names").GetProperty("2-1").GetProperty("product").GetString());
    }

    [Fact]
    public void ReadBusReportedProducts_NeverThrows()
    {
        var products = UsbDescriptorNames.ReadBusReportedProducts();
        Assert.NotNull(products);
        Assert.All(products, kv => Assert.Matches("^[0-9A-F]{4}:[0-9A-F]{4}$", kv.Key));
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("   ", true)]
    [InlineData("USB Input Device", true)]
    [InlineData("Dispositivo de entrada USB", true)]
    [InlineData("Dispositivo compuesto USB", true)]
    [InlineData("USB-Eingabegerät", true)]
    [InlineData("Périphérique d'entrée USB", true)]
    [InlineData("USB 输入设备", true)]
    [InlineData("HID-compliant vendor-defined device", true)]
    [InlineData("USB Root Hub (USB 3.0)", true)]
    [InlineData("USB Keyboard", false)]
    [InlineData("Gaming KB", false)]
    [InlineData("USB GAMING MOUSE", false)]
    [InlineData("Wireless Gaming Headset", false)]
    [InlineData("AURA LED Controller", false)]
    [InlineData("MS USB Display", false)]
    [InlineData("usb extscreen", false)]
    [InlineData("TONOR TD510 Air S Mic", false)]
    [InlineData("Creative Live! Cam Sync V3", false)]
    [InlineData("Realtek Bluetooth 4.2 Adapter", false)]
    public void IsGenericUsbName_DistinguishesPlaceholdersFromProducts(string? value, bool expected)
    {
        Assert.Equal(expected, UsbDescriptorNames.IsGenericUsbName(value));
    }

    [Fact]
    public void ParseUsbInstanceId_DistinguishesRootAndInterface()
    {
        var root = UsbDescriptorNames.ParseUsbInstanceId(@"USB\VID_0B05&PID_19AF\5&1234");
        Assert.NotNull(root);
        Assert.Equal("0B05:19AF", root!.Value.VidPid);
        Assert.False(root.Value.IsInterface);

        var mi = UsbDescriptorNames.ParseUsbInstanceId(@"USB\VID_0B05&PID_19AF&MI_00\6&DE2EAF5&0&0000");
        Assert.NotNull(mi);
        Assert.Equal("0B05:19AF", mi!.Value.VidPid);
        Assert.True(mi.Value.IsInterface);
    }

    [Theory]
    [InlineData("oem109.inf", true)]
    [InlineData(@"C:\Windows\INF\oem49.inf", true)]
    [InlineData("OEM3.INF", true)]
    [InlineData("input.inf", false)]
    [InlineData("usb.inf", false)]
    [InlineData("winusb.inf", false)]
    [InlineData("oem.inf", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsOemInfPath_MatchesOnlyThirdPartyPackages(string? path, bool expected)
    {
        Assert.Equal(expected, UsbDescriptorNames.IsOemInfPath(path));
    }

    [Fact]
    public void CollapseDistinctNames_RemovesGenericsAndChildDuplicates()
    {
        Assert.Equal(
            "Creative Live! Cam Sync V3",
            UsbDescriptorNames.CollapseDistinctNames(new[]
            {
                "USB Composite Device",
                "Creative Live! Cam Sync V3 Mic",
                "Creative Live! Cam Sync V3",
                "Dispositivo de entrada USB"
            }));
    }

    [Theory]
    [InlineData(new[] { @"USB\Class_03&SubClass_01&Prot_01", @"USB\Class_03" }, UsbDeviceCategory.Keyboard)]
    [InlineData(new[] { @"USB\Class_03&SubClass_01&Prot_02", @"USB\Class_03" }, UsbDeviceCategory.Mouse)]
    [InlineData(new[] { @"USB\Class_01", @"USB\Class_0E&SubClass_01" }, UsbDeviceCategory.Camera)]
    [InlineData(new[] { @"USB\Class_E0&SubClass_01&Prot_01" }, UsbDeviceCategory.Bluetooth)]
    [InlineData(new[] { @"USB\Class_08&SubClass_06&Prot_50" }, UsbDeviceCategory.Storage)]
    [InlineData(new[] { @"USB\Class_02&SubClass_02&Prot_01" }, UsbDeviceCategory.Serial)]
    [InlineData(new[] { @"USB\Class_07&SubClass_01&Prot_02" }, UsbDeviceCategory.Printer)]
    public void ClassifyCompatibleIds_SelectsMostSpecificUsbIfClass(string[] ids, UsbDeviceCategory expected)
    {
        Assert.Equal(expected, UsbDescriptorNames.ClassifyCompatibleIds(ids));
    }
}
