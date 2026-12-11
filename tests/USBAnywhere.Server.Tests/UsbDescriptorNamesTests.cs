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
}
