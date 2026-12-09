using System;
using USBAnywhere.Server.Services;
using Xunit;

namespace USBAnywhere.Server.Tests;

public sealed class VBoxDriverAdvisoryTests
{
    [Fact]
    public void EvaluateVBoxUsbDriverInf_DetectsVBox722BsodRiskAndClears7214()
    {
        const string inf722 = "DriverVer = 09/10/2025,7.2.2.20484 ; r170484";
        var (ver722, affected722, advisory722) = DriverInstaller.EvaluateVBoxUsbDriverInf(inf722);
        Assert.Equal(new Version(7, 2, 2, 20484), ver722);
        Assert.True(affected722);
        Assert.False(string.IsNullOrWhiteSpace(advisory722));

        const string inf7214 = "DriverVer = 11/10/2026,7.2.14.12345";
        var (ver7214, affected7214, advisory7214) = DriverInstaller.EvaluateVBoxUsbDriverInf(inf7214);
        Assert.Equal(new Version(7, 2, 14, 12345), ver7214);
        Assert.False(affected7214);
        Assert.Null(advisory7214);
    }
}
