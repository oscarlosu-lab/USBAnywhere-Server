// ─────────────────────────────────────────────────────────────────────────────
// USBAnywhere Server - Discovery & Dynamic Control Service (UDP/TCP 3241)
// Copyright (c) 2025-2026 oscarlosu-lab - https://github.com/oscarlosu-lab/USBAnywhere-Server
// Licensed under GPL v3
// ─────────────────────────────────────────────────────────────────────────────

using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace USBAnywhere.Server.Services;

/// <summary>
/// UDP discovery responder and TCP Dynamic Control API on port 3241 for the USBAnywhere v3.2.0 ecosystem.
/// - UDP 3241: Responds to USBANYWHERE_DISCOVERY_PROBE with USBANYWHERE_SERVER:{MachineName}.
/// - TCP 3241: Handles LIST, BIND <busid>, UNBIND <busid>, STATUS commands for On-Demand binding.
/// </summary>
public class DiscoveryResponderService : IDisposable
{
    public const int CONTROL_PORT = 3241;
    private const string ProbeMessage = "USBANYWHERE_DISCOVERY_PROBE";
    private const int MaxCommandBytes = 512;

    private readonly UsbipdService? _usbipdService;
    private readonly IRemoteUnbindTarget? _unbindTarget;
    private readonly Action? _onStateChanged;
    private readonly int _port;
    private readonly string? _bindAddressOverride;
    private readonly PairingService _pairingService;
    private readonly DeviceOccupancyService _occupancyService;
    private readonly Func<string?>? _tlsFingerprintProvider;
    private readonly SemaphoreSlim _clientConcurrency = new(8, 8);
    private readonly object _pairStateLock = new();
    private UdpClient? _udpClient;
    private TcpListener? _tcpListener;
    private CancellationTokenSource? _cts;
    private bool _isDisposed;

    public int Port => (_tcpListener?.LocalEndpoint as IPEndPoint)?.Port ?? _port;
    public IPAddress BoundAddress { get; private set; } = IPAddress.Any;
    public PairingService Pairing => _pairingService;
    public DeviceOccupancyService Occupancy => _occupancyService;

    public DiscoveryResponderService(
        UsbipdService? usbipdService = null,
        Action? onStateChanged = null,
        int port = CONTROL_PORT,
        string? bindAddress = null,
        PairingService? pairingService = null,
        Func<string?>? tlsFingerprintProvider = null,
        DeviceOccupancyService? occupancyService = null,
        IRemoteUnbindTarget? unbindTarget = null)
    {
        _usbipdService = usbipdService;
        _unbindTarget = unbindTarget ?? usbipdService;
        _onStateChanged = onStateChanged;
        _port = port;
        _bindAddressOverride = bindAddress;
        _pairingService = pairingService ?? new PairingService();
        _tlsFingerprintProvider = tlsFingerprintProvider;
        _occupancyService = occupancyService ?? new DeviceOccupancyService();
    }

    public void Start()
    {
        if (_cts != null) return;
        _cts = new CancellationTokenSource();
        var targetIp = SecurityHelper.ResolveBindAddress(_bindAddressOverride ?? SettingsService.Current.BindAddress);
        BoundAddress = targetIp;

        try
        {
            _udpClient = new UdpClient(targetIp.AddressFamily);
            _udpClient.ExclusiveAddressUse = true;
            try
            {
                _udpClient.Client.Bind(new IPEndPoint(targetIp, _port));
            }
            catch (SocketException) when (!Equals(targetIp, IPAddress.Any))
            {
                _udpClient.Dispose();
                _udpClient = new UdpClient();
                _udpClient.ExclusiveAddressUse = true;
                _udpClient.Client.Bind(new IPEndPoint(IPAddress.Any, _port));
                BoundAddress = IPAddress.Any;
            }
            Task.Run(() => ListenUdpLoopAsync(_cts.Token));
            LogService.Info($"Discovery responder listening on UDP {BoundAddress}:{_port}");
        }
        catch (Exception ex)
        {
            LogService.Warn($"Could not start discovery responder on UDP {_port}: {ex.Message}");
        }

        try
        {
            var listenIp = targetIp;
            _tcpListener = new TcpListener(listenIp, _port);
            _tcpListener.ExclusiveAddressUse = true;
            try
            {
                _tcpListener.Start();
            }
            catch (SocketException) when (!Equals(listenIp, IPAddress.Any))
            {
                _tcpListener = new TcpListener(IPAddress.Any, _port);
                _tcpListener.ExclusiveAddressUse = true;
                _tcpListener.Start();
                listenIp = IPAddress.Any;
            }
            BoundAddress = listenIp;
            Task.Run(() => ListenTcpLoopAsync(_cts.Token));
            LogService.Info($"Dynamic Control API listening on TCP {BoundAddress}:{Port}");
        }
        catch (Exception ex)
        {
            LogService.Warn($"Could not start Dynamic Control API on TCP {_port}: {ex.Message}");
        }
    }

    public void Restart()
    {
        Stop();
        Start();
    }

    private async Task ListenUdpLoopAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested && _udpClient != null)
        {
            try
            {
                var result = await _udpClient.ReceiveAsync(token);
                var message = Encoding.UTF8.GetString(result.Buffer).Trim();

                if (message.Contains(ProbeMessage, StringComparison.OrdinalIgnoreCase) ||
                    message.Contains("DISCOVERY", StringComparison.OrdinalIgnoreCase))
                {
                    var response = $"USBANYWHERE_SERVER:{Environment.MachineName}\n";
                    var responseBytes = Encoding.UTF8.GetBytes(response);
                    await _udpClient.SendAsync(responseBytes, responseBytes.Length, result.RemoteEndPoint);
                    LogService.Debug($"Replied to UDP discovery probe from {result.RemoteEndPoint.Address}");
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                if (token.IsCancellationRequested) break;
                LogService.Debug($"Discovery listen loop exception: {ex.Message}");
                await Task.Delay(200, token);
            }
        }
    }

    private async Task ListenTcpLoopAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested && _tcpListener != null)
        {
            try
            {
                var client = await _tcpListener.AcceptTcpClientAsync(token);
                _ = Task.Run(() => HandleTcpClientAsync(client, token), token);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                if (token.IsCancellationRequested) break;
                LogService.Debug($"Dynamic Control TCP accept error: {ex.Message}");
                await Task.Delay(200, token);
            }
        }
    }

    private async Task HandleTcpClientAsync(TcpClient client, CancellationToken token)
    {
        using (client)
        {
            bool acquired = false;
            try
            {
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(token);
                cts.CancelAfter(10000);

                acquired = await _clientConcurrency.WaitAsync(TimeSpan.FromSeconds(2), cts.Token);
                if (!acquired)
                {
                    return;
                }

                if (SettingsService.Current.WhitelistEnabled &&
                    client.Client.RemoteEndPoint is IPEndPoint remoteEp &&
                    !IPAddress.IsLoopback(remoteEp.Address))
                {
                    // Allow PAIR before IP whitelist check when an active code exists
                }

                var stream = client.GetStream();
                var buffer = new byte[MaxCommandBytes];
                int totalRead = 0;
                while (totalRead < buffer.Length)
                {
                    int read = await stream.ReadAsync(buffer.AsMemory(totalRead, buffer.Length - totalRead), cts.Token);
                    if (read <= 0) break;
                    totalRead += read;
                    if (Array.IndexOf(buffer, (byte)'\n', totalRead - read, read) >= 0) break;
                }

                if (totalRead == 0) return;
                var rawText = Encoding.UTF8.GetString(buffer, 0, totalRead);
                var newlineIdx = rawText.IndexOf('\n');
                var line = (newlineIdx >= 0 ? rawText[..newlineIdx] : rawText).Trim();
                if (string.IsNullOrEmpty(line)) return;

                var preParts = line.Split(' ', 3, StringSplitOptions.RemoveEmptyEntries);
                var preCmd = preParts[0].ToUpperInvariant();
                if (preCmd == "PAIR" && preParts.Length >= 2)
                {
                    if (_pairingService.TryRedeem(preParts[1]))
                    {
                        var remoteIp = (client.Client.RemoteEndPoint as IPEndPoint)?.Address.ToString();
                        string controlToken;
                        lock (_pairStateLock)
                        {
                            if (!string.IsNullOrWhiteSpace(remoteIp) &&
                                SettingsService.Current.WhitelistEnabled &&
                                !SettingsService.Current.WhitelistedIPs.Contains(remoteIp, StringComparer.OrdinalIgnoreCase))
                            {
                                SettingsService.Current.WhitelistedIPs.Add(remoteIp);
                            }
                            if (string.IsNullOrWhiteSpace(SettingsService.Current.ControlToken))
                            {
                                SettingsService.Current.ControlToken = PairingService.GenerateControlToken();
                            }
                            controlToken = SettingsService.Current.ControlToken;
                            SettingsService.Save();
                        }
                        var fp = _tlsFingerprintProvider?.Invoke() ?? "";
                        await WriteJsonAsync(stream, new
                        {
                            status = "OK",
                            server = Environment.MachineName,
                            server_name = Environment.MachineName,
                            token = controlToken,
                            control_token = controlToken,
                            usbip_port = SettingsService.Current.UsbipPort is >= 1 and <= 65535 ? SettingsService.Current.UsbipPort : 3240,
                            tls_port = SettingsService.Current.TlsPort,
                            tls_fingerprint = fp
                        }, cts.Token);
                    }
                    else
                    {
                        await WriteJsonAsync(stream, new { status = "DENIED", message = "Invalid or expired pairing code" }, cts.Token);
                    }
                    return;
                }

                if (SettingsService.Current.WhitelistEnabled &&
                    client.Client.RemoteEndPoint is IPEndPoint wlEp &&
                    !IPAddress.IsLoopback(wlEp.Address))
                {
                    var remoteIp = wlEp.Address.ToString();
                    if (SettingsService.Current.WhitelistedIPs.Count == 0 ||
                        !SettingsService.Current.WhitelistedIPs.Contains(remoteIp, StringComparer.OrdinalIgnoreCase))
                    {
                        await WriteJsonAsync(stream, new
                        {
                            status = "DENIED",
                            message = $"Client IP {remoteIp} is not in server whitelist"
                        }, cts.Token);
                        return;
                    }
                }

                var parts = line.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
                var expectedTok = (SettingsService.Current.ControlToken ?? "").Trim();
                if (!string.IsNullOrEmpty(expectedTok))
                {
                    if (parts.Length >= 2 && string.Equals(parts[0], "TOKEN", StringComparison.OrdinalIgnoreCase))
                    {
                        var tokAndRest = parts[1].Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
                        if (tokAndRest.Length >= 2 &&
                            System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(
                                Encoding.UTF8.GetBytes(tokAndRest[0]),
                                Encoding.UTF8.GetBytes(expectedTok)))
                        {
                            parts = tokAndRest[1].Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
                        }
                        else
                        {
                            await WriteJsonAsync(stream, new { status = "DENIED", message = "Invalid control token" }, cts.Token);
                            return;
                        }
                    }
                    else if (!(client.Client.RemoteEndPoint is IPEndPoint epLoop && IPAddress.IsLoopback(epLoop.Address)))
                    {
                        await WriteJsonAsync(stream, new { status = "DENIED", message = "Control token required" }, cts.Token);
                        return;
                    }
                }
                var cmd = parts[0].ToUpperInvariant();
                var arg = parts.Length > 1 ? parts[1].Trim() : "";

                if (cmd == "LIST")
                {
                    var lines = new List<string>();
                    Dictionary<string, Dictionary<string, string>>? descriptorNames = null;
                    var nicknames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    List<Models.LocalUsbDevice>? listedDevs = null;
                    bool onlyShared = SettingsService.Current.OnlyExposeSharedDevices;

                    if (_usbipdService != null)
                    {
                        var devs = await _usbipdService.GetDevicesAsync();
                        _occupancyService.SyncFromLiveDevices(
                            devs.Select(d => (d.BusId, d.Status.StartsWith("Attached", StringComparison.OrdinalIgnoreCase), (string?)d.ClientIp)));

                        listedDevs = onlyShared ? devs.Where(d => d.IsExported).ToList() : devs;
                        foreach (var d in listedDevs)
                        {
                            var tag = d.IsExported ? $"[{d.Status}]" : "[Local]";
                            var revTag = string.IsNullOrEmpty(d.Revision) ? "" : $" [Rev:{d.Revision}]";
                            lines.Add($"{d.BusId} : {d.DisplayName} {tag} ({d.VidPid.ToLowerInvariant()}){revTag}");

                            var nick = DeviceOccupancyService.ResolveNickname(
                                SettingsService.Current.DeviceNicknames, d.VidPid, d.Serial, d.BusId);
                            if (!string.IsNullOrEmpty(nick))
                                nicknames[d.BusId] = nick;
                        }
                        // iProduct reported by each device: a naming fallback for clients when the
                        // VID:PID is not in usb.ids. Optional key; older clients ignore it.
                        descriptorNames = UsbDescriptorNames.Build(
                            listedDevs.Select(d => (d.BusId, d.VidPid)),
                            UsbDescriptorNames.ReadBusReportedProducts());
                    }

                    var allowedBusIds = listedDevs != null
                        ? new HashSet<string>(listedDevs.Select(d => d.BusId), StringComparer.OrdinalIgnoreCase)
                        : null;
                    var occupancyMap = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
                    foreach (var kvp in _occupancyService.GetOccupancySnapshot())
                    {
                        if (allowedBusIds != null && !allowedBusIds.Contains(kvp.Key))
                            continue;
                        occupancyMap[kvp.Key] = new
                        {
                            in_use = true,
                            holder_name = kvp.Value.HolderName,
                            holder_ip = kvp.Value.HolderIp,
                            since_utc = kvp.Value.AttachedSinceUtc.ToString("O"),
                            duration_seconds = kvp.Value.DurationSeconds
                        };
                    }

                    var payload = new Dictionary<string, object?>
                    {
                        ["status"] = "OK",
                        ["devices"] = lines,
                        ["only_shared_devices"] = onlyShared
                    };
                    if (descriptorNames is { Count: > 0 })
                        payload["descriptor_names"] = descriptorNames;
                    if (nicknames.Count > 0)
                        payload["nicknames"] = nicknames;
                    if (occupancyMap.Count > 0)
                        payload["occupancy"] = occupancyMap;

                    await WriteJsonAsync(stream, payload, cts.Token);
                }
                else if (cmd == "BIND" && !string.IsNullOrEmpty(arg))
                {
                    if (!SecurityHelper.IsValidBusId(arg))
                    {
                        await WriteJsonAsync(stream, new { status = "ERROR", message = "Invalid BusId" }, cts.Token);
                        return;
                    }

                    if (await DenyIfBlockedByOwnerAsync(client, stream, arg, cts.Token))
                        return;

                    if (SettingsService.Current.OnlyExposeSharedDevices)
                    {
                        bool alreadyExported = false;
                        if (_usbipdService != null)
                        {
                            var devsCheck = await _usbipdService.GetDevicesAsync();
                            alreadyExported = devsCheck.Any(d =>
                                string.Equals(d.BusId, arg, StringComparison.OrdinalIgnoreCase) && d.IsExported);
                        }
                        if (!alreadyExported)
                        {
                            await WriteJsonAsync(stream, new
                            {
                                status = "DENIED",
                                busid = arg,
                                message = "Server is in strict shared-only mode; only explicitly shared devices may be attached"
                            }, cts.Token);
                            return;
                        }
                    }

                    if (_usbipdService != null)
                    {
                        var devs = await _usbipdService.GetDevicesAsync();
                        var targetDev = devs.FirstOrDefault(d => string.Equals(d.BusId, arg, StringComparison.OrdinalIgnoreCase));
                        if (targetDev != null)
                        {
                            var typeName = targetDev.TypeName ?? "";
                            var desc = $"{targetDev.Name} {targetDev.Description}";
                            bool isHub = typeName.Contains("Hub", StringComparison.OrdinalIgnoreCase) ||
                                         desc.Contains("USB Hub", StringComparison.OrdinalIgnoreCase);
                            bool isHidInput = typeName.Contains("Keyboard", StringComparison.OrdinalIgnoreCase) ||
                                              typeName.Contains("Mouse", StringComparison.OrdinalIgnoreCase) ||
                                              desc.Contains("Keyboard", StringComparison.OrdinalIgnoreCase) ||
                                              desc.Contains("Mouse", StringComparison.OrdinalIgnoreCase);
                            bool explicitlyAllowed = SettingsService.Current.AutoBindDevices.Contains(targetDev.VidPid, StringComparer.OrdinalIgnoreCase);

                            if (isHub || (isHidInput && !explicitlyAllowed))
                            {
                                await WriteJsonAsync(stream, new
                                {
                                    status = "DENIED",
                                    busid = arg,
                                    message = $"Remote bind blocked for protected host device ({typeName})"
                                }, cts.Token);
                                return;
                            }
                        }
                    }

                    bool ok = _usbipdService != null && await _usbipdService.BindDeviceAsync(arg);
                    _onStateChanged?.Invoke();
                    await WriteJsonAsync(stream, new
                    {
                        status = ok ? "OK" : "ERROR",
                        busid = arg,
                        message = ok ? "Bound on demand" : "Failed to bind device"
                    }, cts.Token);
                }
                else if (cmd == "UNBIND" && !string.IsNullOrEmpty(arg))
                {
                    if (!SecurityHelper.IsValidBusId(arg))
                    {
                        await WriteJsonAsync(stream, new { status = "ERROR", message = "Invalid BusId" }, cts.Token);
                        return;
                    }

                    if (await DenyIfBlockedByOwnerAsync(client, stream, arg, cts.Token))
                        return;

                    var holderIp = _unbindTarget?.GetAttachedClientIp(arg);
                    if (IsHeldByAnotherClient(holderIp, (client.Client.RemoteEndPoint as IPEndPoint)?.Address))
                    {
                        await WriteJsonAsync(stream, new
                        {
                            status = "DENIED",
                            busid = arg,
                            message = "Device is in use by another client"
                        }, cts.Token);
                        return;
                    }

                    // With auto-unbind off the owner wants the device to stay shared, so a client that
                    // leaves only ends its own session and the next client can use it.
                    bool ok = _unbindTarget != null;
                    if (_unbindTarget != null)
                    {
                        if (SettingsService.Current.AutoUnbindOnDisconnect)
                            ok = await _unbindTarget.UnbindDeviceAsync(arg);
                        else if (holderIp != null)
                            _unbindTarget.DisconnectClient(arg);
                    }
                    _onStateChanged?.Invoke();
                    await WriteJsonAsync(stream, new
                    {
                        status = ok ? "OK" : "ERROR",
                        busid = arg
                    }, cts.Token);
                }
                else if (cmd == "CLAIM" && !string.IsNullOrEmpty(arg))
                {
                    var claimParts = arg.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
                    var claimBus = claimParts[0];
                    if (!SecurityHelper.IsValidBusId(claimBus))
                    {
                        await WriteJsonAsync(stream, new { status = "ERROR", message = "Invalid BusId" }, cts.Token);
                        return;
                    }
                    var remoteIp = (client.Client.RemoteEndPoint as IPEndPoint)?.Address.ToString() ?? "";
                    var holderName = claimParts.Length > 1 ? claimParts[1] : "";
                    var info = _occupancyService.Claim(claimBus, holderName, remoteIp);
                    _onStateChanged?.Invoke();
                    await WriteJsonAsync(stream, new
                    {
                        status = "OK",
                        busid = info.BusId,
                        holder_name = info.HolderName,
                        since_utc = info.AttachedSinceUtc.ToString("O")
                    }, cts.Token);
                }
                else if (cmd == "RELEASE" && !string.IsNullOrEmpty(arg))
                {
                    if (!SecurityHelper.IsValidBusId(arg))
                    {
                        await WriteJsonAsync(stream, new { status = "ERROR", message = "Invalid BusId" }, cts.Token);
                        return;
                    }
                    _occupancyService.Release(arg);
                    _onStateChanged?.Invoke();
                    await WriteJsonAsync(stream, new { status = "OK", busid = arg }, cts.Token);
                }
                else if (cmd == "REQUEST_RELEASE" && !string.IsNullOrEmpty(arg))
                {
                    var reqParts = arg.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
                    var reqBus = reqParts[0];
                    if (!SecurityHelper.IsValidBusId(reqBus))
                    {
                        await WriteJsonAsync(stream, new { status = "ERROR", message = "Invalid BusId" }, cts.Token);
                        return;
                    }
                    var requesterIp = (client.Client.RemoteEndPoint as IPEndPoint)?.Address.ToString() ?? "";
                    var requesterName = reqParts.Length > 1 ? reqParts[1] : "";
                    var devName = reqBus;
                    if (_usbipdService != null)
                    {
                        var devs = await _usbipdService.GetDevicesAsync();
                        var target = devs.FirstOrDefault(d => string.Equals(d.BusId, reqBus, StringComparison.OrdinalIgnoreCase));
                        if (target != null)
                            devName = target.EffectiveName;
                    }
                    var (created, entry, message) = _occupancyService.CreateReleaseRequest(reqBus, devName, requesterName, requesterIp);
                    if (!created || entry == null)
                    {
                        await WriteJsonAsync(stream, new { status = "NOT_IN_USE", busid = reqBus, message }, cts.Token);
                        return;
                    }
                    LogService.Info($"Release request for {reqBus} from {entry.RequesterName} (holder: {entry.HolderName})");
                    await WriteJsonAsync(stream, new
                    {
                        status = "OK",
                        request_id = entry.RequestId,
                        busid = entry.BusId,
                        device_name = entry.DeviceName,
                        holder_name = entry.HolderName,
                        requester_name = entry.RequesterName,
                        message
                    }, cts.Token);
                }
                else if (cmd == "POLL_REQUESTS")
                {
                    var pollIp = (client.Client.RemoteEndPoint as IPEndPoint)?.Address.ToString() ?? "";
                    var requests = _occupancyService.PollRequestsForHolder(arg, pollIp);
                    await WriteJsonAsync(stream, new
                    {
                        status = "OK",
                        requests = requests.Select(r => new
                        {
                            request_id = r.RequestId,
                            busid = r.BusId,
                            device_name = r.DeviceName,
                            requester_name = r.RequesterName,
                            requester_ip = r.RequesterIp,
                            requested_at_utc = r.RequestedAtUtc.ToString("O")
                        }).ToList()
                    }, cts.Token);
                }
                else if (cmd == "RESPOND_RELEASE" && !string.IsNullOrEmpty(arg))
                {
                    var respParts = arg.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
                    if (respParts.Length < 2)
                    {
                        await WriteJsonAsync(stream, new { status = "ERROR", message = "Usage: RESPOND_RELEASE <requestId> <ACCEPT|DECLINE>" }, cts.Token);
                        return;
                    }
                    var decision = respParts[1].Trim().ToUpperInvariant();
                    if (decision is not ("ACCEPT" or "DECLINE"))
                    {
                        await WriteJsonAsync(stream, new { status = "ERROR", message = "Decision must be ACCEPT or DECLINE" }, cts.Token);
                        return;
                    }
                    var (found, entry) = _occupancyService.RespondToRequest(respParts[0], decision == "ACCEPT");
                    if (!found || entry == null)
                    {
                        await WriteJsonAsync(stream, new { status = "NOT_FOUND", request_id = respParts[0] }, cts.Token);
                        return;
                    }
                    await WriteJsonAsync(stream, new
                    {
                        status = "OK",
                        request_id = entry.RequestId,
                        busid = entry.BusId,
                        state = entry.State
                    }, cts.Token);
                }
                else if (cmd == "RELEASE_STATUS" && !string.IsNullOrEmpty(arg))
                {
                    var entry = _occupancyService.GetRequestStatus(arg);
                    if (entry == null)
                    {
                        await WriteJsonAsync(stream, new { status = "NOT_FOUND", request_id = arg }, cts.Token);
                        return;
                    }
                    await WriteJsonAsync(stream, new
                    {
                        status = "OK",
                        request_id = entry.RequestId,
                        busid = entry.BusId,
                        holder_name = entry.HolderName,
                        state = entry.State
                    }, cts.Token);
                }
                else if (cmd == "RENAME" && !string.IsNullOrEmpty(arg))
                {
                    var isLoopback = client.Client.RemoteEndPoint is IPEndPoint renEp && IPAddress.IsLoopback(renEp.Address);
                    if (!isLoopback && string.IsNullOrWhiteSpace(SettingsService.Current.ControlToken))
                    {
                        await WriteJsonAsync(stream, new { status = "DENIED", message = "RENAME requires localhost or configured control token" }, cts.Token);
                        return;
                    }
                    var renParts = arg.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
                    var renBus = renParts[0];
                    if (!SecurityHelper.IsValidBusId(renBus))
                    {
                        await WriteJsonAsync(stream, new { status = "ERROR", message = "Invalid BusId" }, cts.Token);
                        return;
                    }
                    var cleanNick = DeviceOccupancyService.SanitizeLabel(renParts.Length > 1 ? renParts[1] : "");
                    string vidPid = "";
                    string serial = "";
                    if (_usbipdService != null)
                    {
                        var devs = await _usbipdService.GetDevicesAsync();
                        var target = devs.FirstOrDefault(d => string.Equals(d.BusId, renBus, StringComparison.OrdinalIgnoreCase));
                        if (target != null)
                        {
                            vidPid = target.VidPid;
                            serial = target.Serial;
                        }
                    }
                    var nickKey = DeviceOccupancyService.BuildNicknameKey(vidPid, serial, renBus);
                    lock (_pairStateLock)
                    {
                        SettingsService.Current.DeviceNicknames ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                        if (string.IsNullOrEmpty(cleanNick))
                        {
                            SettingsService.Current.DeviceNicknames.Remove(nickKey);
                            SettingsService.Current.DeviceNicknames.Remove($"bus:{renBus.ToLowerInvariant()}");
                        }
                        else
                        {
                            SettingsService.Current.DeviceNicknames[nickKey] = cleanNick;
                        }
                        SettingsService.Save();
                    }
                    _onStateChanged?.Invoke();
                    await WriteJsonAsync(stream, new
                    {
                        status = "OK",
                        busid = renBus,
                        key = nickKey,
                        nickname = cleanNick
                    }, cts.Token);
                }
                else if (cmd == "STATUS")
                {
                    var devs = _usbipdService != null ? await _usbipdService.GetDevicesAsync() : new();
                    var version = typeof(DiscoveryResponderService).Assembly.GetName().Version?.ToString(3) ?? "3.5.8";
                    await WriteJsonAsync(stream, new
                    {
                        status = "OK",
                        platform = "windows",
                        version,
                        hostname = Environment.MachineName,
                        total_devices = devs.Count,
                        exported_count = devs.Count(d => d.IsExported),
                        usbip_port = SettingsService.Current.UsbipPort is >= 1 and <= 65535 ? SettingsService.Current.UsbipPort : 3240,
                        only_shared_devices = SettingsService.Current.OnlyExposeSharedDevices
                    }, cts.Token);
                }
                else
                {
                    await WriteJsonAsync(stream, new { status = "ERROR", message = "Unknown command" }, cts.Token);
                }
            }
            catch (Exception ex)
            {
                LogService.Debug($"Dynamic Control client error: {ex.Message}");
            }
            finally
            {
                if (acquired)
                {
                    _clientConcurrency.Release();
                }
            }
        }
    }

    /// <summary>
    /// A loopback holder came through a local port forward, which hides its real address: it cannot be told apart.
    /// </summary>
    private static bool IsHeldByAnotherClient(string? holderIp, IPAddress? remote)
    {
        if (remote == null || OwnerDisconnectRegistry.Normalize(holderIp) is not { } holder)
            return false;
        return !IPAddress.IsLoopback(holder) && !holder.Equals(OwnerDisconnectRegistry.Normalize(remote));
    }

    private async Task<bool> DenyIfBlockedByOwnerAsync(TcpClient client, NetworkStream stream, string busId, CancellationToken token)
    {
        if (_unbindTarget?.IsBlockedByOwner(busId, (client.Client.RemoteEndPoint as IPEndPoint)?.Address) != true)
            return false;
        await WriteJsonAsync(stream, new
        {
            status = "DENIED",
            busid = busId,
            reason = "disconnected_by_owner",
            message = "The owner of the server disconnected this device"
        }, token);
        return true;
    }

    private static async Task WriteJsonAsync(NetworkStream stream, object payload, CancellationToken token)
    {
        var json = JsonSerializer.Serialize(payload) + "\n";
        var bytes = Encoding.UTF8.GetBytes(json);
        await stream.WriteAsync(bytes, 0, bytes.Length, token);
        await stream.FlushAsync(token);
    }

    public void Stop()
    {
        _cts?.Cancel();
        try { _tcpListener?.Stop(); } catch (Exception ex) { LogService.Debug($"Discovery cleanup: {ex.Message}"); }
        _tcpListener = null;
        _udpClient?.Dispose();
        _udpClient = null;
        _cts?.Dispose();
        _cts = null;
    }

    public void Dispose()
    {
        if (_isDisposed) return;
        _isDisposed = true;
        Stop();
    }
}
