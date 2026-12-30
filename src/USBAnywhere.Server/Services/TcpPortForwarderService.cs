// ─────────────────────────────────────────────────────────────────────────────
// USBAnywhere Server - Custom USB/IP TCP Port Forwarder
// Copyright (c) 2025-2026 oscarlosu-lab - https://github.com/oscarlosu-lab/USBAnywhere-Server
// Licensed under GPL v3
// ─────────────────────────────────────────────────────────────────────────────

using System.Net;
using System.Net.Sockets;

namespace USBAnywhere.Server.Services;

/// <summary>
/// Lightweight TCP stream forwarder allowing clients to connect to a custom USB/IP TCP port
/// while forwarding traffic transparently to the local usbipd-win Windows service (127.0.0.1:3240).
/// </summary>
public sealed class TcpPortForwarderService : IDisposable
{
    public const int DefaultUsbipPort = 3240;

    private readonly int _listenPort;
    private readonly int _targetPort;
    private readonly string? _bindAddressOverride;
    private readonly Func<IPEndPoint?, bool> _authorizeClient;
    private readonly SemaphoreSlim _connLimit = new(64, 64);
    private TcpListener? _listener;
    private CancellationTokenSource? _cts;
    private bool _disposed;

    public int ListenPort => _listenPort;
    public int Port => (_listener?.LocalEndpoint as IPEndPoint)?.Port ?? _listenPort;
    public bool IsRunning => _listener != null && _cts != null && !_cts.IsCancellationRequested;

    public TcpPortForwarderService(
        int listenPort,
        int targetPort = DefaultUsbipPort,
        string? bindAddress = null,
        Func<IPEndPoint?, bool>? authorizeClient = null)
    {
        _listenPort = listenPort;
        _targetPort = targetPort;
        _bindAddressOverride = bindAddress;
        _authorizeClient = authorizeClient ?? (ep => SecurityHelper.IsRemoteClientAllowed(ep));
    }

    public void Start()
    {
        if (_disposed || _cts != null) return;
        _cts = new CancellationTokenSource();
        var bindIp = SecurityHelper.ResolveBindAddress(_bindAddressOverride ?? SettingsService.Current.BindAddress);
        _listener = new TcpListener(bindIp, _listenPort) { ExclusiveAddressUse = true };
        try
        {
            _listener.Start();
        }
        catch (SocketException) when (!Equals(bindIp, IPAddress.Any))
        {
            _listener = new TcpListener(IPAddress.Any, _listenPort) { ExclusiveAddressUse = true };
            _listener.Start();
        }
        _ = Task.Run(() => AcceptLoopAsync(_cts.Token), _cts.Token);
        LogService.Info($"USB/IP TCP port forwarder listening on {Port} -> 127.0.0.1:{_targetPort}");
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
                LogService.Debug($"Port forwarder accept error: {ex.Message}");
                try { await Task.Delay(100, ct); } catch (OperationCanceledException) { break; }
            }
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
                    LogService.Warn($"Port forwarder rejected unauthorized client: {remoteEp?.Address}");
                    return;
                }

                acquired = await _connLimit.WaitAsync(TimeSpan.FromSeconds(2), ct);
                if (!acquired) return;

                client.NoDelay = true;
                try { client.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true); } catch { }

                using var upstream = new TcpClient();
                upstream.NoDelay = true;
                try { upstream.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true); } catch { }

                using var connectCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                connectCts.CancelAfter(5000);
                await upstream.ConnectAsync(SecurityHelper.ResolveLocalUpstreamAddress(_bindAddressOverride ?? SettingsService.Current.BindAddress), _targetPort, connectCts.Token);

                using var clientStream = client.GetStream();
                using var upstreamStream = upstream.GetStream();

                var c2u = clientStream.CopyToAsync(upstreamStream, ct);
                var u2c = upstreamStream.CopyToAsync(clientStream, ct);
                await Task.WhenAny(c2u, u2c);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                LogService.Debug($"Port forwarder session closed: {ex.Message}");
            }
            finally
            {
                if (acquired) _connLimit.Release();
            }
        }
    }

    public void Stop()
    {
        var cts = Interlocked.Exchange(ref _cts, null);
        if (cts != null)
        {
            try { cts.Cancel(); } catch { }
            try { cts.Dispose(); } catch { }
        }
        var listener = Interlocked.Exchange(ref _listener, null);
        if (listener != null)
        {
            try { listener.Stop(); } catch { }
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Stop();
        _connLimit.Dispose();
    }
}
