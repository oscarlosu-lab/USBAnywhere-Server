using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using USBAnywhere.Server.Models;
using USBAnywhere.Server.Services;
using Xunit;

namespace USBAnywhere.Server.Tests;

public class CustomPortForwarderTests
{
    [Fact]
    public async Task Forwarder_ProxiesTcpRoundTripOnLoopback()
    {
        using var echoListener = new TcpListener(IPAddress.Loopback, 0);
        echoListener.Start();
        int echoPort = ((IPEndPoint)echoListener.LocalEndpoint).Port;

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var echoTask = Task.Run(async () =>
        {
            using var srvClient = await echoListener.AcceptTcpClientAsync(cts.Token);
            using var srvStream = srvClient.GetStream();
            var buf = new byte[64];
            int n = await srvStream.ReadAsync(buf, cts.Token);
            await srvStream.WriteAsync(buf.AsMemory(0, n), cts.Token);
            await srvStream.FlushAsync(cts.Token);
        }, cts.Token);

        using var forwarder = new TcpPortForwarderService(0, echoPort, "127.0.0.1");
        forwarder.Start();
        Assert.True(forwarder.IsRunning);
        Assert.True(forwarder.Port > 0);

        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, forwarder.Port, cts.Token);
        using var stream = client.GetStream();
        var payload = Encoding.UTF8.GetBytes("USBIP-PORT-TEST");
        await stream.WriteAsync(payload, cts.Token);
        await stream.FlushAsync(cts.Token);

        var reply = new byte[payload.Length];
        int total = 0;
        while (total < reply.Length)
        {
            int r = await stream.ReadAsync(reply.AsMemory(total), cts.Token);
            if (r == 0) break;
            total += r;
        }

        Assert.Equal("USBIP-PORT-TEST", Encoding.UTF8.GetString(reply, 0, total));
        await echoTask;
        forwarder.Stop();
        Assert.False(forwarder.IsRunning);
    }

    [Fact]
    public void BuildTcpRuleArguments_IncludesCustomPortOnlyWhenNonDefault()
    {
        var defaultRule = FirewallService.BuildTcpRuleArguments("TestRule", "remoteip=localsubnet", bindAddress: null, includeTlsPort: true, usbipPort: 3240);
        Assert.Contains("localport=3240,3241,3243", defaultRule);

        var customRule = FirewallService.BuildTcpRuleArguments("TestRule", "remoteip=localsubnet", bindAddress: null, includeTlsPort: true, usbipPort: 8000);
        Assert.Contains("localport=3240,8000,3241,3243", customRule);
    }

    [Fact]
    public void AppSettings_RoundTripsUsbipPort()
    {
        var settings = new AppSettings { UsbipPort = 8000 };
        var json = JsonSerializer.Serialize(settings);
        var loaded = JsonSerializer.Deserialize<AppSettings>(json);
        Assert.NotNull(loaded);
        Assert.Equal(8000, loaded!.UsbipPort);
    }
}
