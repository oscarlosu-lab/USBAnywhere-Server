using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using USBAnywhere.Server.Models;
using USBAnywhere.Server.Services;
using Xunit;

namespace USBAnywhere.Server.Tests;

[Collection("SettingsServiceMutations")]
public class MultiUserFeaturesTests
{
    [Fact]
    public void DeviceOccupancyService_SanitizeAndKeyHelpers_WorkAsExpected()
    {
        Assert.Equal("CAD License Dongle #1", DeviceOccupancyService.SanitizeLabel("  CAD\r\nLicense\tDongle #1  "));
        Assert.Equal("ABC12345", DeviceOccupancyService.ExtractUsbSerialFromInstanceId(@"USB\VID_0529&PID_0001\ABC12345"));
        Assert.Equal(string.Empty, DeviceOccupancyService.ExtractUsbSerialFromInstanceId(@"USB\VID_0529&PID_0001\6&1D2FB7C8&0&2"));
        Assert.Equal("0529:0001:abc12345", DeviceOccupancyService.BuildNicknameKey("0529:0001", "ABC12345", "1-2"));
        Assert.Equal("bus:1-2", DeviceOccupancyService.BuildNicknameKey("0529:0001", "6&123&0&2", "1-2"));
        Assert.Equal("bus:2-3", DeviceOccupancyService.BuildNicknameKey("0529:0001", "", "2-3"));

        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["0529:0001:abc12345"] = "License Dongle A",
            ["bus:1-2"] = "Port Fallback",
            ["0529:0001"] = "Generic Dongle"
        };

        Assert.Equal("License Dongle A", DeviceOccupancyService.ResolveNickname(map, "0529:0001", "ABC12345", "1-2"));
        Assert.Equal("Port Fallback", DeviceOccupancyService.ResolveNickname(map, "0529:0001", "", "1-2"));
        Assert.Equal("Generic Dongle", DeviceOccupancyService.ResolveNickname(map, "0529:0001", "", "9-9"));
    }

    [Fact]
    public void DeviceOccupancyService_LifecycleAndReleaseFlow_Works()
    {
        var svc = new DeviceOccupancyService();
        var claimed = svc.Claim("1-1", "WORKSTATION-A", "198.51.100.10");
        Assert.Equal("WORKSTATION-A", claimed.HolderName);
        Assert.True(svc.TryGetOccupant("1-1", out var occ));
        Assert.Equal("198.51.100.10", occ.HolderIp);

        var (created, entry, _) = svc.CreateReleaseRequest("1-1", "CAD Key", "WORKSTATION-B", "198.51.100.20");
        Assert.True(created);
        Assert.NotNull(entry);
        Assert.Equal("pending", entry!.State);

        var polled = svc.PollRequestsForHolder("WORKSTATION-A", "198.51.100.10");
        Assert.Single(polled);
        Assert.Equal("WORKSTATION-B", polled[0].RequesterName);

        var (found, updated) = svc.RespondToRequest(entry.RequestId, accept: true);
        Assert.True(found);
        Assert.Equal("accepted", updated!.State);
        Assert.Equal("accepted", svc.GetRequestStatus(entry.RequestId)!.State);

        svc.Release("1-1");
        Assert.False(svc.TryGetOccupant("1-1", out _));
    }

    [Fact]
    public void DeviceOccupancyService_SyncFromLiveDevices_AddsAndRemovesOccupants()
    {
        var svc = new DeviceOccupancyService();
        svc.SyncFromLiveDevices(new[] { ("1-3", true, (string?)"203.0.113.5") });
        Assert.True(svc.TryGetOccupant("1-3", out var occ));
        Assert.Equal("203.0.113.5", occ.HolderName);

        svc.SyncFromLiveDevices(new[] { ("1-3", false, (string?)null) });
        Assert.False(svc.TryGetOccupant("1-3", out _));

        // Explicit claims survive immediate unattached polls during attach race window
        svc.Claim("1-4", "WS-A", "198.51.100.12");
        svc.SyncFromLiveDevices(new[] { ("1-4", false, (string?)null) });
        Assert.True(svc.TryGetOccupant("1-4", out var explicitOcc));
        Assert.Equal("WS-A", explicitOcc.HolderName);
        svc.Release("1-4");
        Assert.False(svc.TryGetOccupant("1-4", out _));
    }

    [Fact]
    public void AppSettings_RoundTrip_MultiUserFields()
    {
        var src = new AppSettings
        {
            OnlyExposeSharedDevices = true,
            DeviceNicknames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["0529:0001:sn123"] = "Team CAD Key"
            }
        };

        var json = JsonSerializer.Serialize(src);
        var back = JsonSerializer.Deserialize<AppSettings>(json);
        Assert.NotNull(back);
        Assert.True(back!.OnlyExposeSharedDevices);
        Assert.Equal("Team CAD Key", back.DeviceNicknames["0529:0001:sn123"]);
    }

    [Fact]
    public async Task DiscoveryResponderService_MultiUserCommands_RoundTrip()
    {
        var prevShared = SettingsService.Current.OnlyExposeSharedDevices;
        var prevToken = SettingsService.Current.ControlToken;
        var prevWl = SettingsService.Current.WhitelistEnabled;
        SettingsService.Current.OnlyExposeSharedDevices = true;
        SettingsService.Current.ControlToken = "";
        SettingsService.Current.WhitelistEnabled = false;

        int testPort = GetFreeTcpPort();
        using var svc = new DiscoveryResponderService(port: testPort, bindAddress: "127.0.0.1");
        svc.Start();
        await Task.Delay(150);

        try
        {
            var statusJson = await SendCommandAsync(testPort, "STATUS");
            using (var doc = JsonDocument.Parse(statusJson))
            {
                Assert.True(doc.RootElement.GetProperty("only_shared_devices").GetBoolean());
            }

            var bindJson = await SendCommandAsync(testPort, "BIND 1-1");
            using (var doc = JsonDocument.Parse(bindJson))
            {
                Assert.Equal("DENIED", doc.RootElement.GetProperty("status").GetString());
            }

            var claimJson = await SendCommandAsync(testPort, "CLAIM 1-1 WORKSTATION-A");
            using (var doc = JsonDocument.Parse(claimJson))
            {
                Assert.Equal("OK", doc.RootElement.GetProperty("status").GetString());
                Assert.Equal("WORKSTATION-A", doc.RootElement.GetProperty("holder_name").GetString());
            }

            var listJson = await SendCommandAsync(testPort, "LIST");
            using (var doc = JsonDocument.Parse(listJson))
            {
                Assert.True(doc.RootElement.GetProperty("only_shared_devices").GetBoolean());
                Assert.Equal(
                    "WORKSTATION-A",
                    doc.RootElement.GetProperty("occupancy").GetProperty("1-1").GetProperty("holder_name").GetString());
            }

            var reqJson = await SendCommandAsync(testPort, "REQUEST_RELEASE 1-1 WORKSTATION-B");
            string reqId;
            using (var doc = JsonDocument.Parse(reqJson))
            {
                Assert.Equal("OK", doc.RootElement.GetProperty("status").GetString());
                reqId = doc.RootElement.GetProperty("request_id").GetString()!;
            }

            var pollJson = await SendCommandAsync(testPort, "POLL_REQUESTS WORKSTATION-A");
            using (var doc = JsonDocument.Parse(pollJson))
            {
                var arr = doc.RootElement.GetProperty("requests");
                Assert.Equal(1, arr.GetArrayLength());
                Assert.Equal(reqId, arr[0].GetProperty("request_id").GetString());
            }

            var respJson = await SendCommandAsync(testPort, $"RESPOND_RELEASE {reqId} ACCEPT");
            using (var doc = JsonDocument.Parse(respJson))
            {
                Assert.Equal("accepted", doc.RootElement.GetProperty("state").GetString());
            }

            var stJson = await SendCommandAsync(testPort, $"RELEASE_STATUS {reqId}");
            using (var doc = JsonDocument.Parse(stJson))
            {
                Assert.Equal("accepted", doc.RootElement.GetProperty("state").GetString());
            }

            var relJson = await SendCommandAsync(testPort, "RELEASE 1-1");
            using (var doc = JsonDocument.Parse(relJson))
            {
                Assert.Equal("OK", doc.RootElement.GetProperty("status").GetString());
            }

            var listAfter = await SendCommandAsync(testPort, "LIST");
            using (var doc = JsonDocument.Parse(listAfter))
            {
                Assert.False(doc.RootElement.TryGetProperty("occupancy", out _));
            }
        }
        finally
        {
            svc.Stop();
            SettingsService.Current.OnlyExposeSharedDevices = prevShared;
            SettingsService.Current.ControlToken = prevToken;
            SettingsService.Current.WhitelistEnabled = prevWl;
        }
    }

    private static int GetFreeTcpPort()
    {
        var listener = new TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        int port = ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    private static async Task<string> SendCommandAsync(int port, string command)
    {
        using var tcp = new TcpClient();
        await tcp.ConnectAsync("127.0.0.1", port);
        using var stream = tcp.GetStream();
        var bytes = Encoding.UTF8.GetBytes(command + "\n");
        await stream.WriteAsync(bytes);
        var buf = new byte[8192];
        int n = await stream.ReadAsync(buf);
        return Encoding.UTF8.GetString(buf, 0, n).Trim();
    }
}
