using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using USBAnywhere.Server.Services;
using Xunit;

namespace USBAnywhere.Server.Tests;

/// <summary>
/// A client that lets a device go sends UNBIND over TCP 3241. The device has to stay shared when the owner
/// turned "Auto-unbind on disconnect" off, and nobody may take it away from the client that is using it.
/// </summary>
[Collection("SettingsServiceMutations")]
public class RemoteUnbindTests
{
    private sealed class FakeUsb : IRemoteUnbindTarget
    {
        public string? AttachedIp;
        public List<string> Calls { get; } = new();

        public bool BlockedByOwner;

        public string? GetAttachedClientIp(string busId) => AttachedIp;
        public bool IsBlockedByOwner(string busId, IPAddress? client) => BlockedByOwner;
        public bool DisconnectClient(string busId) { Calls.Add($"disconnect {busId}"); return true; }
        public Task<bool> UnbindDeviceAsync(string busId) { Calls.Add($"unbind {busId}"); return Task.FromResult(true); }
    }

    [Fact]
    public async Task AutoUnbindOff_KeepsTheDeviceSharedForTheNextClient()
    {
        var usb = new FakeUsb();
        var (status, _) = await SendUnbindAsync(usb, autoUnbind: false);
        Assert.Equal("OK", status);
        Assert.Empty(usb.Calls);
    }

    [Fact]
    public async Task AutoUnbindOff_OnlyEndsTheSessionOfTheClientThatLeaves()
    {
        var usb = new FakeUsb { AttachedIp = "127.0.0.1" };
        var (status, _) = await SendUnbindAsync(usb, autoUnbind: false);
        Assert.Equal("OK", status);
        Assert.Equal(new[] { "disconnect 1-1" }, usb.Calls);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("127.0.0.1")]
    [InlineData("::ffff:127.0.0.1")]
    public async Task AutoUnbindOn_StillStopsSharing(string? attachedIp)
    {
        var usb = new FakeUsb { AttachedIp = attachedIp };
        var (status, _) = await SendUnbindAsync(usb, autoUnbind: true);
        Assert.Equal("OK", status);
        Assert.Equal(new[] { "unbind 1-1" }, usb.Calls);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnotherClientCannotTakeTheDeviceAway(bool autoUnbind)
    {
        var usb = new FakeUsb { AttachedIp = "192.0.2.10" };
        var (status, message) = await SendUnbindAsync(usb, autoUnbind);
        Assert.Equal("DENIED", status);
        Assert.Contains("another client", message);
        Assert.DoesNotContain("192.0.2.10", message);
        Assert.Empty(usb.Calls);
    }

    [Theory]
    [InlineData("BIND 1-1", true)]
    [InlineData("BIND 1-1", false)]
    [InlineData("UNBIND 1-1", true)]
    [InlineData("UNBIND 1-1", false)]
    public async Task ClientDisconnectedByTheOwner_CannotTouchTheDevice(string command, bool autoUnbind)
    {
        var usb = new FakeUsb { BlockedByOwner = true };
        var (status, message) = await SendUnbindAsync(usb, autoUnbind, command);
        Assert.Equal("DENIED", status);
        Assert.Contains("owner", message);
        Assert.Empty(usb.Calls);
    }

    private static async Task<(string Status, string Message)> SendUnbindAsync(FakeUsb usb, bool autoUnbind, string command = "UNBIND 1-1")
    {
        var settings = SettingsService.Current;
        var (prevAuto, prevToken, prevWhitelist) = (settings.AutoUnbindOnDisconnect, settings.ControlToken, settings.WhitelistEnabled);
        settings.AutoUnbindOnDisconnect = autoUnbind;
        settings.ControlToken = "";
        settings.WhitelistEnabled = false;

        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        int port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();

        using var svc = new DiscoveryResponderService(port: port, bindAddress: "127.0.0.1", unbindTarget: usb);
        try
        {
            svc.Start();
            await Task.Delay(150);
            using var tcp = new TcpClient();
            await tcp.ConnectAsync("127.0.0.1", port);
            using var stream = tcp.GetStream();
            await stream.WriteAsync(Encoding.UTF8.GetBytes(command + "\n"));
            var buf = new byte[4096];
            int n = await stream.ReadAsync(buf);
            using var doc = JsonDocument.Parse(Encoding.UTF8.GetString(buf, 0, n));
            return (doc.RootElement.GetProperty("status").GetString()!,
                doc.RootElement.TryGetProperty("message", out var m) ? m.GetString() ?? "" : "");
        }
        finally
        {
            svc.Stop();
            (settings.AutoUnbindOnDisconnect, settings.ControlToken, settings.WhitelistEnabled) = (prevAuto, prevToken, prevWhitelist);
        }
    }
}
