using System.Reflection;
using System.Security.Cryptography;
using USBAnywhere.Server.Services;
using Xunit;

namespace USBAnywhere.Server.Tests;

public class StartupResilienceTests
{
    [Theory]
    [InlineData("")]
    [InlineData("___")]
    [InlineData("-leading")]
    [InlineData("trailing-")]
    [InlineData("a..b")]
    [InlineData("我的电脑")]
    [InlineData("王志博-PC")]
    [InlineData("abcdefghijklmnopqrstuvwxyzabcdefghijklmnopqrstuvwxyzabcdefghijklmnopqrstuvw")]
    public void CreateSelfSignedCertificate_HandlesEdgeCaseMachineNames(string machineName)
    {
        using var cert = TlsTunnelService.CreateSelfSignedCertificate(machineName);
        Assert.NotNull(cert);
        Assert.True(cert.HasPrivateKey);

        string sha256 = Convert.ToHexString(cert.GetCertHash(HashAlgorithmName.SHA256));
        Assert.Equal(64, sha256.Length);
    }

    [Fact]
    public void UnwrapException_UnwrapsNestedWrapperExceptions()
    {
        var leaf = new InvalidOperationException("root failure");
        var typeInit = new TypeInitializationException("SomeType", leaf);
        var targetInv = new TargetInvocationException(typeInit);

        var unwrapped = LogService.UnwrapException(targetInv);
        Assert.Same(leaf, unwrapped);
    }

    [Fact]
    public void UnwrapException_ReturnsOriginalWhenNotWrapped()
    {
        var direct = new ArgumentException("bad arg");
        Assert.Same(direct, LogService.UnwrapException(direct));
    }
}
