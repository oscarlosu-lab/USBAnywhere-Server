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

    [Fact]
    public void UnwrapException_UnwrapsSingleInnerAggregateException()
    {
        var leaf = new InvalidOperationException("async root");
        var agg = new AggregateException(leaf);
        Assert.Same(leaf, LogService.UnwrapException(agg));
    }

    [Fact]
    public void SecurityHelper_IsRemoteClientAllowed_EnforcesWhitelistAndAllowsLoopback()
    {
        var settings = new USBAnywhere.Server.Models.AppSettings
        {
            WhitelistEnabled = true,
            WhitelistedIPs = new List<string> { "192.0.2.10" }
        };
        Assert.True(SecurityHelper.IsRemoteClientAllowed(new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, 12345), settings));
        Assert.True(SecurityHelper.IsRemoteClientAllowed(new System.Net.IPEndPoint(System.Net.IPAddress.Parse("192.0.2.10"), 12345), settings));
        Assert.True(SecurityHelper.IsRemoteClientAllowed(new System.Net.IPEndPoint(System.Net.IPAddress.Parse("192.0.2.10").MapToIPv6(), 12345), settings));
        Assert.False(SecurityHelper.IsRemoteClientAllowed(new System.Net.IPEndPoint(System.Net.IPAddress.Parse("192.0.2.99"), 12345), settings));
        Assert.False(SecurityHelper.IsRemoteClientAllowed(null, settings));
    }

    [Fact]
    public async Task TlsTunnel_RejectsUnauthorizedClientBeforeHandshake()
    {
        using var upstream = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        upstream.Start();
        int upstreamPort = ((System.Net.IPEndPoint)upstream.LocalEndpoint).Port;

        using var cert = TlsTunnelService.CreateSelfSignedCertificate("localhost");
        using var tunnel = new TlsTunnelService(0, upstreamPort, "127.0.0.1", cert, "127.0.0.1", authorizeClient: _ => false);
        tunnel.Start();

        var acceptTask = upstream.AcceptTcpClientAsync();
        using var client = new System.Net.Sockets.TcpClient();
        await client.ConnectAsync(System.Net.IPAddress.Loopback, tunnel.Port);
        using var ssl = new System.Net.Security.SslStream(client.GetStream(), false, (_, _, _, _) => true);

        await Assert.ThrowsAnyAsync<Exception>(() => ssl.AuthenticateAsClientAsync("localhost"));
        Assert.False(acceptTask.IsCompleted);
    }

    [Fact]
    public async Task TlsTunnel_ForwardsToCustomTargetPortWhenAuthorized()
    {
        using var upstream = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        upstream.Start();
        int upstreamPort = ((System.Net.IPEndPoint)upstream.LocalEndpoint).Port;

        var echoTask = Task.Run(async () =>
        {
            using var srvClient = await upstream.AcceptTcpClientAsync();
            using var st = srvClient.GetStream();
            var buf = new byte[4];
            int n = await st.ReadAsync(buf);
            await st.WriteAsync(buf.AsMemory(0, n));
        });

        using var cert = TlsTunnelService.CreateSelfSignedCertificate("localhost");
        using var tunnel = new TlsTunnelService(0, upstreamPort, "127.0.0.1", cert, "127.0.0.1", authorizeClient: _ => true);
        tunnel.Start();

        using var client = new System.Net.Sockets.TcpClient();
        await client.ConnectAsync(System.Net.IPAddress.Loopback, tunnel.Port);
        using var ssl = new System.Net.Security.SslStream(client.GetStream(), false, (_, _, _, _) => true);
        await ssl.AuthenticateAsClientAsync("localhost");

        byte[] payload = "PING"u8.ToArray();
        await ssl.WriteAsync(payload);
        byte[] reply = new byte[4];
        int read = 0;
        while (read < reply.Length)
        {
            int r = await ssl.ReadAsync(reply.AsMemory(read));
            Assert.True(r > 0);
            read += r;
        }
        Assert.Equal(payload, reply);
        await echoTask;
    }
}
