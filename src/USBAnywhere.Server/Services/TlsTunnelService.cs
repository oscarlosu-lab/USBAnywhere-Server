using System.IO;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace USBAnywhere.Server.Services;

/// <summary>
/// Optional TLS 1.2/1.3 tunnel listener forwarding encrypted USB/IP streams to local TCP 3240.
/// </summary>
public sealed class TlsTunnelService : IDisposable
{
    public const int DefaultTlsPort = 3243;

    private readonly int _listenPort;
    private readonly int _targetPort;
    private readonly string? _bindAddressOverride;
    private readonly string? _targetHostOverride;
    private readonly Func<IPEndPoint?, bool> _authorizeClient;
    private readonly X509Certificate2 _certificate;
    private readonly SemaphoreSlim _connLimit = new(64, 64);
    private TcpListener? _listener;
    private CancellationTokenSource? _cts;
    private bool _disposed;

    public int Port => (_listener?.LocalEndpoint as IPEndPoint)?.Port ?? _listenPort;
    public string CertificateFingerprintSha256 { get; }
    public bool IsRunning => _listener != null && _cts != null && !_cts.IsCancellationRequested;

    public TlsTunnelService(
        int listenPort = DefaultTlsPort,
        int targetPort = 3240,
        string? bindAddress = null,
        X509Certificate2? certificate = null,
        string? targetHost = null,
        Func<IPEndPoint?, bool>? authorizeClient = null)
    {
        _listenPort = listenPort;
        _targetPort = targetPort;
        _bindAddressOverride = bindAddress;
        _targetHostOverride = targetHost;
        _authorizeClient = authorizeClient ?? (ep => SecurityHelper.IsRemoteClientAllowed(ep));
        _certificate = certificate ?? CreateSelfSignedCertificate(Environment.MachineName);
        CertificateFingerprintSha256 = Convert.ToHexString(_certificate.GetCertHash(HashAlgorithmName.SHA256)).ToLowerInvariant();
    }

    public bool MatchesConfig(int listenPort, int targetPort, string? bindAddress)
        => _listenPort == listenPort &&
           _targetPort == targetPort &&
           string.Equals(_bindAddressOverride ?? string.Empty, bindAddress ?? string.Empty, StringComparison.OrdinalIgnoreCase);

    public static X509Certificate2 CreateSelfSignedCertificate(string machineName)
    {
        string cn = SanitizeCn(machineName);
        if (string.IsNullOrWhiteSpace(cn))
            cn = "localhost";

        using var rsa = RSA.Create(2048);
        var req = new CertificateRequest(
            $"CN=USBAnywhere-{cn}",
            rsa,
            HashAlgorithmName.SHA256,
            RSASignaturePadding.Pkcs1);
        var san = new SubjectAlternativeNameBuilder();
        san.AddDnsName("localhost");
        if (!string.Equals(cn, "localhost", StringComparison.OrdinalIgnoreCase) && IsValidDnsName(cn))
        {
            try
            {
                san.AddDnsName(cn);
            }
            catch (ArgumentException)
            {
                // Keep localhost + loopback SANs when machine name is not a valid IDN/DNS name.
            }
        }
        san.AddIpAddress(IPAddress.Loopback);
        req.CertificateExtensions.Add(san.Build());

        var cert = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(10));
        byte[] pfx = cert.Export(X509ContentType.Pfx, "usbanywhere");
        try
        {
            return X509CertificateLoader.LoadPkcs12(pfx, "usbanywhere");
        }
        catch (Exception ex) when (ex is CryptographicException or PlatformNotSupportedException)
        {
            try
            {
                return X509CertificateLoader.LoadPkcs12(pfx, "usbanywhere", X509KeyStorageFlags.EphemeralKeySet);
            }
            catch (Exception innerEx) when (innerEx is CryptographicException or PlatformNotSupportedException)
            {
                LogService.Warn($"PKCS#12 reload failed ({innerEx.Message}); using in-memory certificate.");
                return cert;
            }
        }
    }

    private static string SanitizeCn(string s) =>
        new string((s ?? string.Empty).Where(c => char.IsLetterOrDigit(c) || c == '-' || c == '.').ToArray());

    private static bool IsValidDnsName(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 253)
            return false;

        foreach (var label in name.Split('.'))
        {
            if (label.Length is 0 or > 63)
                return false;
            if (label[0] == '-' || label[^1] == '-')
                return false;
        }
        return true;
    }

    public void Start()
    {
        if (_cts != null) return;
        _cts = new CancellationTokenSource();
        var bindIp = SecurityHelper.ResolveBindAddress(_bindAddressOverride ?? SettingsService.Current.BindAddress);
        _listener = new TcpListener(bindIp, _listenPort);
        _listener.ExclusiveAddressUse = true;
        try
        {
            _listener.Start();
        }
        catch (SocketException) when (!Equals(bindIp, IPAddress.Any))
        {
            _listener = new TcpListener(IPAddress.Any, _listenPort);
            _listener.ExclusiveAddressUse = true;
            _listener.Start();
        }
        _ = Task.Run(() => AcceptLoopAsync(_cts.Token), _cts.Token);
        LogService.Info($"TLS tunnel listening on {Port} (SHA-256: {CertificateFingerprintSha256[..12]}...)");
    }

    private async Task AcceptLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested && _listener != null)
        {
            try
            {
                var client = await _listener.AcceptTcpClientAsync(ct);
                _ = Task.Run(() => HandleClientAsync(client, ct), ct);
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex)
            {
                if (ct.IsCancellationRequested) break;
                LogService.Debug($"TLS accept error: {ex.Message}");
                await Task.Delay(100, ct);
            }
        }
    }

    public static void ConfigureTunnelSocket(TcpClient client)
    {
        client.NoDelay = true;
        client.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true);
        try
        {
            client.Client.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveTime, 20);
            client.Client.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveInterval, 5);
            client.Client.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveRetryCount, 3);
        }
        catch (SocketException)
        {
            // Platform may not support custom TCP keep-alive intervals.
        }
        catch (PlatformNotSupportedException)
        {
            // Platform may not support custom TCP keep-alive intervals.
        }
    }

    private async Task HandleClientAsync(TcpClient client, CancellationToken ct)
    {
        bool acquired = false;
        using (client)
        {
            try
            {
                var remoteEp = client.Client.RemoteEndPoint as IPEndPoint;
                if (!_authorizeClient(remoteEp))
                {
                    LogService.Warn($"TLS tunnel rejected unauthorized client: {remoteEp?.Address}");
                    return;
                }

                acquired = await _connLimit.WaitAsync(TimeSpan.FromSeconds(2), ct);
                if (!acquired) return;

                ConfigureTunnelSocket(client);
                using var hsCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                hsCts.CancelAfter(10000);
                using var ssl = new SslStream(client.GetStream(), leaveInnerStreamOpen: false);
                ssl.ReadTimeout = 10000;
                ssl.WriteTimeout = 10000;
                await ssl.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
                {
                    ServerCertificate = _certificate,
                    ClientCertificateRequired = false,
                    EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                    CertificateRevocationCheckMode = X509RevocationMode.NoCheck,
                    AllowRenegotiation = false
                }, hsCts.Token);
                ssl.ReadTimeout = Timeout.Infinite;
                ssl.WriteTimeout = Timeout.Infinite;

                using var upstream = new TcpClient();
                ConfigureTunnelSocket(upstream);
                IPAddress targetAddr = !string.IsNullOrWhiteSpace(_targetHostOverride) && IPAddress.TryParse(_targetHostOverride, out var parsedTarget)
                    ? parsedTarget
                    : SecurityHelper.ResolveLocalUpstreamAddress(_bindAddressOverride ?? SettingsService.Current.BindAddress);
                await upstream.ConnectAsync(targetAddr, _targetPort, hsCts.Token);
                using var upStream = upstream.GetStream();

                using var pumpCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                var t1 = ssl.CopyToAsync(upStream, 65536, pumpCts.Token);
                var t2 = upStream.CopyToAsync(ssl, 65536, pumpCts.Token);
                await Task.WhenAny(t1, t2);
                pumpCts.Cancel();
                try { await Task.WhenAll(t1, t2); } catch { }
            }
            catch (Exception ex)
            {
                LogService.Debug($"TLS tunnel session closed: {ex.Message}");
            }
            finally
            {
                if (acquired) _connLimit.Release();
            }
        }
    }

    public void Stop()
    {
        _cts?.Cancel();
        try { _listener?.Stop(); } catch { }
        _listener = null;
        _cts?.Dispose();
        _cts = null;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Stop();
        _certificate.Dispose();
    }
}
