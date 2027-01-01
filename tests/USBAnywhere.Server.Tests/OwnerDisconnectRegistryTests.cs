using System;
using System.Net;
using USBAnywhere.Server.Services;
using Xunit;

namespace USBAnywhere.Server.Tests;

public class OwnerDisconnectRegistryTests
{
    private static readonly IPAddress First = IPAddress.Parse("192.0.2.10");
    private static readonly IPAddress Second = IPAddress.Parse("192.0.2.20");
    private DateTime _now = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    private OwnerDisconnectRegistry New() => new(() => _now);

    [Fact]
    public void HandOver_KeepsOnlyThatClientAwayFromThatDevice_ForAWhile()
    {
        var reg = New();
        reg.HandOver("1-1", "192.0.2.10");
        Assert.True(reg.IsBlocked("1-1", First));
        Assert.True(reg.IsBlocked("1-1", First.MapToIPv6()));
        Assert.False(reg.IsBlocked("1-1", Second));
        Assert.False(reg.IsBlocked("1-2", First));

        _now += OwnerDisconnectRegistry.HandOverTime;
        Assert.False(reg.IsBlocked("1-1", First));
    }

    [Fact]
    public void StopSharing_LastsUntilTheOwnerSharesAgain()
    {
        var reg = New();
        reg.StopSharing("1-1", "::ffff:192.0.2.10");
        _now += TimeSpan.FromDays(2);
        Assert.True(reg.IsBlocked("1-1", First));
        reg.Clear("1-1");
        Assert.False(reg.IsBlocked("1-1", First));
    }

    [Fact]
    public void OnceAnotherClientTookIt_ThePreviousOneIsBackToNormal()
    {
        var reg = New();
        reg.HandOver("1-1", "192.0.2.10");
        reg.OnAttached("1-1", "192.0.2.10");
        Assert.True(reg.IsBlocked("1-1", First));
        reg.OnAttached("1-1", "192.0.2.20");
        Assert.False(reg.IsBlocked("1-1", First));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("127.0.0.1")]
    [InlineData("::1")]
    public void UnknownOrForwardedClientsAreNeverBlocked(string? clientIp)
    {
        var reg = New();
        reg.StopSharing("1-1", clientIp);
        Assert.False(reg.IsBlocked("1-1", IPAddress.Loopback));
        Assert.False(reg.IsBlocked("1-1", First));
    }

    [Fact]
    public void HandedOverDevice_StaysSharedOnlyUntilTheNextClientTakesIt()
    {
        var reg = new OwnerDisconnectRegistry(() => _now);
        reg.HandOver("1-1a", "192.0.2.10");
        Assert.True(reg.WasHandedOver("1-1A"));
        Assert.False(reg.WasHandedOver("1-2"));

        // The next client comes in before the window refreshes: when it leaves, auto-unbind works as usual.
        reg.OnAttached("1-1A", "192.0.2.20");
        Assert.False(reg.WasHandedOver("1-1a"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("127.0.0.1")]
    public void HandedOverDevice_StaysShared_WhenTheClientHadAlreadyLeftOrIsUnknown(string? clientIp)
    {
        var reg = new OwnerDisconnectRegistry(() => _now);
        reg.HandOver("1-1", clientIp);
        Assert.True(reg.WasHandedOver("1-1"));
    }

    [Fact]
    public void SharingOrStoppingByTheOwner_ForgetsTheHandOver()
    {
        var reg = new OwnerDisconnectRegistry(() => _now);
        reg.HandOver("1-1", "192.0.2.10");
        reg.StopSharing("1-1", "192.0.2.10");
        Assert.False(reg.WasHandedOver("1-1"));

        reg.HandOver("1-1", "192.0.2.10");
        reg.Clear("1-1");
        Assert.False(reg.WasHandedOver("1-1"));
    }
}
