// USBAnywhere Server - Pure async C# USB/IP v0x0111 TCP server daemon (zero usbipd.exe)
// Copyright (c) 2025-2026 oscarlosu-lab - https://github.com/oscarlosu-lab/USBAnywhere-Server
// Licensed under GPL v3

using System;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace USBAnywhere.Server.Services;

public sealed class NativeUsbipTcpServer : IDisposable
{
    public const ushort OpReqImport = 0x8003;
    public const ushort OpRepImport = 0x0003;
    public const ushort OpReqDevlist = 0x8005;
    public const ushort OpRepDevlist = 0x0005;
    public const uint CmdSubmit = 0x00000001u;
    public const uint CmdUnlink = 0x00000002u;
    public const uint RetSubmit = 0x00000003u;
    public const uint RetUnlink = 0x00000004u;
    public const int ExportedDeviceRecordSize = 312;
    public const int CommandHeaderSize = 48;
    public const int StatusOk = 0;
    private const uint ImportNotAvailable = 1u;
    private const uint ImportDeviceBusy = 2u;
    public const int ErrConnReset = -104;
    public const int ErrInvalid = -22;
    public const int ErrPipe = -32;
    public const int MaxConcurrentClients = 32;
    public const int MaxInFlightUrbsPerSession = 128;
    public const int HandshakeTimeoutMs = 10000;
    public const int TeardownTimeoutMs = 3000;
    public const int ErrNoDevice = -19;
    private const int CancelGraceMs = 50;

    private readonly Func<IReadOnlyList<ExportedUsbDescriptor>> _listExported;
    private readonly Func<string, CancellationToken, Task<IUsbDeviceTransport?>> _openTransport;
    private readonly Action<string>? _log;
    private readonly Func<IPEndPoint?, string?, bool>? _authorizeClient;
    private readonly Action<string, string?>? _onDeviceAttachmentChanged;
    private readonly ConcurrentDictionary<string, byte> _activeBusIds = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, CancellationTokenSource> _activeSessionCts = new(StringComparer.OrdinalIgnoreCase);
    private readonly SemaphoreSlim _clientLimiter = new(MaxConcurrentClients, MaxConcurrentClients);

    private TcpListener? _listener;
    private CancellationTokenSource? _cts;
    private Task? _acceptLoop;
    private bool _disposed;

    public int BoundPort { get; private set; }
    public bool IsRunning => _listener != null && _cts is { IsCancellationRequested: false };

    public NativeUsbipTcpServer(
        Func<IReadOnlyList<ExportedUsbDescriptor>> listExported,
        Func<string, CancellationToken, Task<IUsbDeviceTransport?>> openTransport,
        Action<string>? log = null,
        Func<IPEndPoint?, string?, bool>? authorizeClient = null,
        Action<string, string?>? onDeviceAttachmentChanged = null)
    {
        _listExported = listExported ?? throw new ArgumentNullException(nameof(listExported));
        _openTransport = openTransport ?? throw new ArgumentNullException(nameof(openTransport));
        _log = log;
        _authorizeClient = authorizeClient;
        _onDeviceAttachmentChanged = onDeviceAttachmentChanged;
    }

    public bool DisconnectBusId(string busId)
    {
        if (string.IsNullOrWhiteSpace(busId)) return false;
        if (_activeSessionCts.TryGetValue(busId, out var sessionCts))
        {
            try { sessionCts.Cancel(); } catch { }
            return true;
        }
        return false;
    }

    public static bool ValidateIsoPackets(IReadOnlyList<UsbIsoPacketDescriptor>? packets, uint transferBufferLength)
    {
        if (packets == null || packets.Count == 0 || packets.Count > UsbipWireGuard.MaxIsoPackets)
            return false;

        uint prevOffset = 0;
        uint chunkBaseOffset = 0;
        for (int i = 0; i < packets.Count; i++)
        {
            var p = packets[i];
            if (p.Length > ushort.MaxValue)
                return false;
            if ((ulong)p.Offset + p.Length > transferBufferLength)
                return false;
            if (i > 0 && p.Offset < prevOffset)
                return false;
            if (i % VBoxUsbIoctl.MaxIsoPacketsPerUrb == 0)
                chunkBaseOffset = p.Offset;
            else if (p.Offset - chunkBaseOffset > ushort.MaxValue)
                return false;
            prevOffset = p.Offset;
        }
        return true;
    }

    public void Start(IPAddress bindAddress, int port = 3240)
    {
        if (IsRunning) return;
        _cts = new CancellationTokenSource();
        _listener = new TcpListener(bindAddress, port);
        _listener.Start();
        BoundPort = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _acceptLoop = Task.Run(() => AcceptLoopAsync(_listener, _cts.Token));
        _log?.Invoke($"Native USB/IP server listening on {bindAddress}:{BoundPort}");
    }

    public async Task StopAsync()
    {
        var cts = _cts;
        var listener = _listener;
        var loop = _acceptLoop;
        _cts = null;
        _listener = null;
        _acceptLoop = null;
        BoundPort = 0;

        try { cts?.Cancel(); } catch { }
        try { listener?.Stop(); } catch { }
        if (loop != null)
        {
            try { await loop.ConfigureAwait(false); } catch { }
        }
        cts?.Dispose();
    }

    private async Task AcceptLoopAsync(TcpListener listener, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await listener.AcceptTcpClientAsync(ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { break; }
            catch (ObjectDisposedException) { break; }
            catch (SocketException) { if (ct.IsCancellationRequested) break; continue; }

            if (!_clientLimiter.Wait(0))
            {
                try { client.Close(); } catch { }
                continue;
            }

            client.NoDelay = true;
            ConfigureKeepAlive(client.Client);
            _ = Task.Run(async () =>
            {
                try
                {
                    await HandleClientAsync(client, ct).ConfigureAwait(false);
                }
                finally
                {
                    _clientLimiter.Release();
                }
            }, CancellationToken.None);
        }
    }

    private static void ConfigureKeepAlive(Socket socket)
    {
        try
        {
            socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true);
            socket.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveTime, 10);
            socket.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveInterval, 5);
            socket.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveRetryCount, 3);
        }
        catch
        {
            // Keepalive tuning may be unavailable on older platforms.
        }
    }

    private async Task HandleClientAsync(TcpClient client, CancellationToken serverCt)
    {
        using (client)
        using (var stream = client.GetStream())
        {
            try
            {
                var remoteEndPoint = client.Client.RemoteEndPoint as IPEndPoint;
                if (_authorizeClient != null && !_authorizeClient(remoteEndPoint, null))
                    return;

                var opHeader = new byte[8];
                using (var hsCts = CancellationTokenSource.CreateLinkedTokenSource(serverCt))
                {
                    hsCts.CancelAfter(HandshakeTimeoutMs);
                    if (!await UsbipWireGuard.ReadExactAsync(stream, opHeader, hsCts.Token).ConfigureAwait(false))
                        return;
                }

                ushort version = BinaryPrimitives.ReadUInt16BigEndian(opHeader.AsSpan(0, 2));
                ushort opcode = BinaryPrimitives.ReadUInt16BigEndian(opHeader.AsSpan(2, 2));
                if (version != UsbipWireGuard.ProtocolVersion)
                    return;

                if (opcode == OpReqDevlist)
                {
                    await HandleDevlistAsync(stream, serverCt).ConfigureAwait(false);
                    return;
                }

                if (opcode == OpReqImport)
                {
                    await HandleImportAndUrbLoopAsync(stream, remoteEndPoint, serverCt).ConfigureAwait(false);
                }
            }
            catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException or ObjectDisposedException)
            {
                // Normal client disconnect or shutdown
            }
            catch (Exception ex)
            {
                _log?.Invoke($"USB/IP client session error: {ex.Message}");
            }
        }
    }

    private async Task HandleDevlistAsync(Stream stream, CancellationToken ct)
    {
        var devices = _listExported() ?? Array.Empty<ExportedUsbDescriptor>();
        if (devices.Count == 0)
        {
            var emptyHdr = new byte[UsbipWireGuard.OpRepDevlistHeaderSize];
            UsbipWireGuard.TryWriteEmptyDevlistReply(emptyHdr, out _);
            await stream.WriteAsync(emptyHdr, ct).ConfigureAwait(false);
            await stream.FlushAsync(ct).ConfigureAwait(false);
            return;
        }

        using var ms = new MemoryStream();
        var header = new byte[UsbipWireGuard.OpRepDevlistHeaderSize];
        BinaryPrimitives.WriteUInt16BigEndian(header.AsSpan(0, 2), UsbipWireGuard.ProtocolVersion);
        BinaryPrimitives.WriteUInt16BigEndian(header.AsSpan(2, 2), OpRepDevlist);
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(4, 4), StatusOk);
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(8, 4), (uint)devices.Count);
        ms.Write(header);

        var rec = new byte[ExportedDeviceRecordSize];
        foreach (var d in devices)
        {
            WriteExportedDeviceRecord(d, rec);
            ms.Write(rec);
            if (d.Interfaces != null)
            {
                foreach (var iface in d.Interfaces)
                {
                    ms.WriteByte(iface.InterfaceClass);
                    ms.WriteByte(iface.InterfaceSubClass);
                    ms.WriteByte(iface.InterfaceProtocol);
                    ms.WriteByte(0);
                }
            }
        }

        await stream.WriteAsync(ms.ToArray(), ct).ConfigureAwait(false);
        await stream.FlushAsync(ct).ConfigureAwait(false);
    }

    private async Task HandleImportAndUrbLoopAsync(Stream stream, IPEndPoint? remoteEndPoint, CancellationToken ct)
    {
        var busIdBuf = new byte[32];
        using (var hsCts = CancellationTokenSource.CreateLinkedTokenSource(ct))
        {
            hsCts.CancelAfter(HandshakeTimeoutMs);
            if (!await UsbipWireGuard.ReadExactAsync(stream, busIdBuf, hsCts.Token).ConfigureAwait(false))
                return;
        }

        string busId = ReadAsciiZ(busIdBuf);
        var devices = _listExported() ?? Array.Empty<ExportedUsbDescriptor>();
        var target = devices.FirstOrDefault(d => string.Equals(d.BusId, busId, StringComparison.OrdinalIgnoreCase));

        if (target == null ||
            (_authorizeClient != null && !_authorizeClient(remoteEndPoint, target.BusId)) ||
            !_activeBusIds.TryAdd(target.BusId, 1))
        {
            await SendImportReplyAsync(stream, status: 1u, null, ct).ConfigureAwait(false);
            return;
        }

        using var sessionCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        _activeSessionCts[target.BusId] = sessionCts;
        IUsbDeviceTransport? transport = null;
        try
        {
            try
            {
                transport = await _openTransport(target.BusId, sessionCts.Token).ConfigureAwait(false);
            }
            catch (UsbCaptureException ex)
            {
                // Tell the client the device is busy, not just unavailable, when a program here keeps it open.
                uint status = ex.Failure == UsbCaptureFailure.InUseOnHost ? ImportDeviceBusy : ImportNotAvailable;
                await SendImportReplyAsync(stream, status, null, sessionCts.Token).ConfigureAwait(false);
                return;
            }
            if (transport == null)
            {
                await SendImportReplyAsync(stream, status: 1u, null, sessionCts.Token).ConfigureAwait(false);
                return;
            }

            await SendImportReplyAsync(stream, status: StatusOk, target, sessionCts.Token).ConfigureAwait(false);
            _onDeviceAttachmentChanged?.Invoke(target.BusId, remoteEndPoint?.Address.ToString());
            await RunUrbLoopAsync(stream, transport, _log, sessionCts.Token).ConfigureAwait(false);
        }
        finally
        {
            transport?.Dispose();
            _activeSessionCts.TryRemove(target.BusId, out _);
            _activeBusIds.TryRemove(target.BusId, out _);
            if (transport != null)
                _onDeviceAttachmentChanged?.Invoke(target.BusId, null);
        }
    }

    private static async Task SendImportReplyAsync(Stream stream, uint status, ExportedUsbDescriptor? device, CancellationToken ct)
    {
        var header = new byte[8];
        BinaryPrimitives.WriteUInt16BigEndian(header.AsSpan(0, 2), UsbipWireGuard.ProtocolVersion);
        BinaryPrimitives.WriteUInt16BigEndian(header.AsSpan(2, 2), OpRepImport);
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(4, 4), status);
        await stream.WriteAsync(header, ct).ConfigureAwait(false);

        if (status == StatusOk && device != null)
        {
            var rec = new byte[ExportedDeviceRecordSize];
            WriteExportedDeviceRecord(device, rec);
            await stream.WriteAsync(rec, ct).ConfigureAwait(false);
        }
        await stream.FlushAsync(ct).ConfigureAwait(false);
    }

    private sealed class InFlightUrb
    {
        public required CancellationTokenSource Cts;
        public required byte EndpointAddress;
        public Task Submission = Task.CompletedTask;
        public bool Unlinked;
        public int Replied;
    }

    /// <summary>
    /// SET_CONFIGURATION, SET_INTERFACE and CLEAR_FEATURE(ENDPOINT_HALT) change the endpoints the next
    /// requests rely on, so nothing else may be submitted until they have completed.
    /// </summary>
    private static bool ChangesDeviceState(byte epAddr, ReadOnlySpan<byte> setup) =>
        (epAddr & 0x0F) == 0 && (
            (setup[0] == 0x00 && setup[1] == 0x09) ||
            (setup[0] == 0x01 && setup[1] == 0x0B) ||
            (setup[0] == 0x02 && setup[1] == 0x01 && setup[2] == 0 && setup[3] == 0));

    /// <summary>
    /// Ordering contract: URBs are handed to the transport from this single reader loop, in wire order, and the
    /// replies of each endpoint are sent in that same order. Reordering bulk OUT data would corrupt storage writes.
    /// </summary>
    private static async Task RunUrbLoopAsync(Stream stream, IUsbDeviceTransport transport, Action<string>? log, CancellationToken serverCt)
    {
        // Owner disconnect or server stop: hang up now. Releasing the device waits for Windows and can take long,
        // and the client would keep believing it still owns the device. Registered first so it runs last on cancel.
        using var hangUp = serverCt.Register(() => { try { stream.Dispose(); } catch { } });
        using var sessionCts = CancellationTokenSource.CreateLinkedTokenSource(serverCt);
        var ct = sessionCts.Token;
        var writeLock = new SemaphoreSlim(1, 1);
        var urbSlots = new SemaphoreSlim(MaxInFlightUrbsPerSession, MaxInFlightUrbsPerSession);
        var inFlight = new ConcurrentDictionary<uint, InFlightUrb>();
        var activeTasks = new ConcurrentDictionary<uint, Task>();
        var endpointReplies = new Dictionary<byte, Task>();
        var endpoints = new UsbEndpointMap();
        var headerBuf = new byte[CommandHeaderSize];

        try
        {
            while (!ct.IsCancellationRequested)
            {
                if (!await UsbipWireGuard.ReadExactAsync(stream, headerBuf, ct).ConfigureAwait(false))
                    break;

                uint command = BinaryPrimitives.ReadUInt32BigEndian(headerBuf.AsSpan(0, 4));
                uint seqNum = BinaryPrimitives.ReadUInt32BigEndian(headerBuf.AsSpan(4, 4));
                uint direction = BinaryPrimitives.ReadUInt32BigEndian(headerBuf.AsSpan(12, 4));
                uint endpoint = BinaryPrimitives.ReadUInt32BigEndian(headerBuf.AsSpan(16, 4));

                if (command == CmdUnlink)
                {
                    uint unlinkSeq = BinaryPrimitives.ReadUInt32BigEndian(headerBuf.AsSpan(20, 4));
                    int unlinkStatus = StatusOk;
                    if (inFlight.TryGetValue(unlinkSeq, out var entry))
                    {
                        if (Interlocked.CompareExchange(ref entry.Replied, 1, 0) == 0)
                            unlinkStatus = ErrConnReset;
                        entry.Unlinked = true;
                        try { entry.Cts.Cancel(); } catch { }
                    }
                    await WriteRetUnlinkAsync(stream, writeLock, seqNum, unlinkStatus, ct).ConfigureAwait(false);
                    if (entry != null)
                        await AbortEndpointIfFullyUnlinkedAsync(transport, inFlight, entry.EndpointAddress, ct).ConfigureAwait(false);
                    continue;
                }

                if (command != CmdSubmit || !UsbipWireGuard.TryParseCmdSubmitHeader(headerBuf, out var submit))
                    break;

                bool isIn = direction == 1u;
                byte epAddr = (byte)((endpoint & 0x0Fu) | (isIn ? 0x80u : 0x00u));
                var setupPacket = new byte[8];
                Array.Copy(headerBuf, 40, setupPacket, 0, 8);

                byte[]? outData = null;
                if (!isIn && submit.TransferBufferLength > 0)
                {
                    outData = new byte[submit.TransferBufferLength];
                    if (!await UsbipWireGuard.ReadExactAsync(stream, outData, ct).ConfigureAwait(false))
                        break;
                }

                UsbIsoPacketDescriptor[]? isoPackets = null;
                if (submit.NumberOfPackets > 0)
                {
                    var isoBuf = new byte[submit.NumberOfPackets * UsbipWireGuard.IsoDescriptorSize];
                    if (!await UsbipWireGuard.ReadExactAsync(stream, isoBuf, ct).ConfigureAwait(false))
                        break;
                    isoPackets = new UsbIsoPacketDescriptor[submit.NumberOfPackets];
                    for (int i = 0; i < submit.NumberOfPackets; i++)
                    {
                        int off = i * 16;
                        isoPackets[i] = new UsbIsoPacketDescriptor(
                            BinaryPrimitives.ReadUInt32BigEndian(isoBuf.AsSpan(off, 4)),
                            BinaryPrimitives.ReadUInt32BigEndian(isoBuf.AsSpan(off + 4, 4)));
                    }

                    if (!ValidateIsoPackets(isoPackets, submit.TransferBufferLength))
                    {
                        await WriteRetSubmitAsync(stream, writeLock, seqNum, isIn, new UsbUrbResult { Status = ErrInvalid }, ct).ConfigureAwait(false);
                        continue;
                    }
                }

                // Interrupt endpoints travel as Bulk: VBoxUSB.sys handles both types with the same USBD function.
                UsbTransferType xferType = submit.NumberOfPackets > 0
                    ? UsbTransferType.Isochronous
                    : ((endpoint & 0x0Fu) == 0 ? UsbTransferType.Control : UsbTransferType.Bulk);

                var urbReq = new UsbUrbRequest
                {
                    SeqNum = seqNum,
                    TransferType = xferType,
                    EndpointAddress = epAddr,
                    IsIn = isIn,
                    TransferFlags = submit.TransferFlags,
                    TransferBufferLength = submit.TransferBufferLength,
                    SetupPacket = setupPacket,
                    OutData = outData,
                    IsoPackets = isoPackets,
                    StartFrame = submit.StartFrame,
                    MaxPacketSize = endpoints.GetMaxPacketSize(epAddr)
                };

                var urbEntry = new InFlightUrb
                {
                    Cts = CancellationTokenSource.CreateLinkedTokenSource(ct),
                    EndpointAddress = epAddr
                };

                if (!inFlight.TryAdd(seqNum, urbEntry))
                {
                    urbEntry.Cts.Dispose();
                    await WriteRetSubmitAsync(stream, writeLock, seqNum, isIn, new UsbUrbResult { Status = ErrInvalid }, ct).ConfigureAwait(false);
                    continue;
                }

                await urbSlots.WaitAsync(ct).ConfigureAwait(false);

                var submission = SubmitToTransportAsync(transport, urbReq, urbEntry.Cts.Token);
                urbEntry.Submission = submission;
                var previousReply = endpointReplies.GetValueOrDefault(epAddr, Task.CompletedTask);

                async Task CompleteAsync()
                {
                    try
                    {
                        var result = await submission.ConfigureAwait(false);
                        if (isIn && result.Status == StatusOk && result.InData != null && UsbEndpointMap.IsGetConfigurationDescriptor(setupPacket))
                        {
                            // Clear bit 5 (REMOTE_WAKEUP) so clients do not attempt unsupported remote wakeup/autosuspend.
                            if (result.InData.Length >= 8 && result.InData[1] == 0x02)
                                result.InData[7] = (byte)(result.InData[7] & ~0x20);
                            endpoints.Learn(result.InData);
                        }

                        await previousReply.ConfigureAwait(false);
                        if (Interlocked.CompareExchange(ref urbEntry.Replied, 1, 0) == 0)
                            await WriteRetSubmitAsync(stream, writeLock, seqNum, isIn, result, ct).ConfigureAwait(false);

                        if (result.Status == ErrNoDevice)
                        {
                            log?.Invoke("USB device was unplugged; closing the USB/IP session.");
                            sessionCts.Cancel();
                        }
                    }
                    catch
                    {
                        // Stream closed concurrently during teardown.
                    }
                    finally
                    {
                        inFlight.TryRemove(seqNum, out _);
                        activeTasks.TryRemove(seqNum, out _);
                        urbEntry.Cts.Dispose();
                        try { urbSlots.Release(); } catch (ObjectDisposedException) { }
                    }
                }

                var completion = CompleteAsync();
                endpointReplies[epAddr] = completion;
                if (!completion.IsCompleted)
                {
                    activeTasks[seqNum] = completion;
                    if (completion.IsCompleted)
                        activeTasks.TryRemove(seqNum, out _);
                }

                if (ChangesDeviceState(epAddr, setupPacket))
                {
                    var result = await submission.WaitAsync(ct).ConfigureAwait(false);
                    if (result.Status == StatusOk && setupPacket[1] == 0x09)
                        endpoints.OnSetConfiguration();
                    else if (result.Status == StatusOk && setupPacket[1] == 0x0B)
                        endpoints.OnSetInterface(setupPacket[4], setupPacket[2]);
                }
            }
        }
        finally
        {
            foreach (var kv in inFlight)
            {
                try { kv.Value.Cts.Cancel(); } catch { }
            }

            var pending = activeTasks.Values.ToArray();
            if (pending.Length > 0)
            {
                var all = Task.WhenAll(pending);
                if (await Task.WhenAny(all, Task.Delay(CancelGraceMs * 4)).ConfigureAwait(false) != all)
                {
                    foreach (byte ep in inFlight.Values.Select(u => u.EndpointAddress).Distinct().ToArray())
                    {
                        try { await transport.CancelEndpointAsync(ep, CancellationToken.None).ConfigureAwait(false); } catch { }
                    }
                    if (await Task.WhenAny(all, Task.Delay(TeardownTimeoutMs)).ConfigureAwait(false) != all)
                        log?.Invoke($"USB/IP session teardown timed out with {pending.Length} pending URB(s); releasing bus lock.");
                }
            }
            writeLock.Dispose();
            urbSlots.Dispose();
        }
    }

    /// <summary>Starts the transfer synchronously (preserving order) and turns every failure into a USB/IP status.</summary>
    private static async Task<UsbUrbResult> SubmitToTransportAsync(IUsbDeviceTransport transport, UsbUrbRequest request, CancellationToken ct)
    {
        try
        {
            return await transport.SubmitUrbAsync(request, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) { return new UsbUrbResult { Status = ErrConnReset }; }
        catch (ArgumentException) { return new UsbUrbResult { Status = ErrInvalid }; }
        catch { return new UsbUrbResult { Status = ErrPipe }; }
    }

    /// <summary>
    /// VBoxUSB.sys can abort a whole endpoint but may ignore the cancellation of a single URB. The endpoint is
    /// aborted only once the client has unlinked everything pending on it, so live transfers are never killed.
    /// </summary>
    private static async Task AbortEndpointIfFullyUnlinkedAsync(
        IUsbDeviceTransport transport,
        ConcurrentDictionary<uint, InFlightUrb> inFlight,
        byte endpointAddress,
        CancellationToken ct)
    {
        if ((endpointAddress & 0x0F) == 0)
            return;
        var stuck = inFlight.Values.Where(u => u.EndpointAddress == endpointAddress && !u.Submission.IsCompleted).ToArray();
        if (stuck.Length == 0 || stuck.Any(u => !u.Unlinked))
            return;

        var all = Task.WhenAll(stuck.Select(u => u.Submission));
        if (await Task.WhenAny(all, Task.Delay(CancelGraceMs, ct)).ConfigureAwait(false) == all)
            return;
        try { await transport.CancelEndpointAsync(endpointAddress, ct).ConfigureAwait(false); } catch { }
    }

    private static async Task WriteRetSubmitAsync(
        Stream stream,
        SemaphoreSlim writeLock,
        uint seqNum,
        bool isIn,
        UsbUrbResult result,
        CancellationToken ct)
    {
        int dataLength = isIn && result.InData != null
            ? (int)Math.Min(result.ActualLength, (uint)result.InData.Length)
            : 0;
        // For IN the client reads exactly ActualLength bytes: never announce more than what follows.
        uint actualLength = isIn ? (uint)dataLength : result.ActualLength;
        int isoCount = result.IsoPackets?.Length ?? 0;

        // One write per reply: a separate header stalls ~40 ms (Nagle + delayed ACK) behind TLS, VPN or relay hops.
        var reply = new byte[CommandHeaderSize + dataLength + (isoCount * UsbipWireGuard.IsoDescriptorSize)];
        BinaryPrimitives.WriteUInt32BigEndian(reply.AsSpan(0, 4), RetSubmit);
        BinaryPrimitives.WriteUInt32BigEndian(reply.AsSpan(4, 4), seqNum);
        BinaryPrimitives.WriteInt32BigEndian(reply.AsSpan(20, 4), result.Status);
        BinaryPrimitives.WriteUInt32BigEndian(reply.AsSpan(24, 4), actualLength);
        BinaryPrimitives.WriteUInt32BigEndian(reply.AsSpan(28, 4), result.StartFrame);
        BinaryPrimitives.WriteInt32BigEndian(reply.AsSpan(32, 4), isoCount);
        BinaryPrimitives.WriteUInt32BigEndian(reply.AsSpan(36, 4), result.ErrorCount);
        if (dataLength > 0)
            result.InData.AsSpan(0, dataLength).CopyTo(reply.AsSpan(CommandHeaderSize));

        for (int i = 0; i < isoCount; i++)
        {
            var descriptor = reply.AsSpan(CommandHeaderSize + dataLength + (i * UsbipWireGuard.IsoDescriptorSize), UsbipWireGuard.IsoDescriptorSize);
            var p = result.IsoPackets![i];
            if (p == null)
            {
                BinaryPrimitives.WriteInt32BigEndian(descriptor.Slice(12, 4), ErrPipe);
                continue;
            }
            BinaryPrimitives.WriteUInt32BigEndian(descriptor.Slice(0, 4), p.Offset);
            BinaryPrimitives.WriteUInt32BigEndian(descriptor.Slice(4, 4), p.Length);
            BinaryPrimitives.WriteUInt32BigEndian(descriptor.Slice(8, 4), p.ActualLength);
            BinaryPrimitives.WriteInt32BigEndian(descriptor.Slice(12, 4), p.Status);
        }

        await writeLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await stream.WriteAsync(reply, ct).ConfigureAwait(false);
            await stream.FlushAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            writeLock.Release();
        }
    }

    private static async Task WriteRetUnlinkAsync(
        Stream stream,
        SemaphoreSlim writeLock,
        uint seqNum,
        int status,
        CancellationToken ct)
    {
        var header = new byte[CommandHeaderSize];
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(0, 4), RetUnlink);
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(4, 4), seqNum);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(20, 4), status);

        await writeLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await stream.WriteAsync(header, ct).ConfigureAwait(false);
            await stream.FlushAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            writeLock.Release();
        }
    }

    internal static void WriteExportedDeviceRecord(ExportedUsbDescriptor device, Span<byte> destination)
    {
        destination.Slice(0, ExportedDeviceRecordSize).Clear();
        WriteAsciiZ(device.Path, destination.Slice(0, 256));
        WriteAsciiZ(device.BusId, destination.Slice(256, 32));
        BinaryPrimitives.WriteUInt32BigEndian(destination.Slice(288, 4), device.BusNum);
        BinaryPrimitives.WriteUInt32BigEndian(destination.Slice(292, 4), device.DevNum);
        BinaryPrimitives.WriteUInt32BigEndian(destination.Slice(296, 4), device.Speed);
        BinaryPrimitives.WriteUInt16BigEndian(destination.Slice(300, 2), device.VendorId);
        BinaryPrimitives.WriteUInt16BigEndian(destination.Slice(302, 2), device.ProductId);
        BinaryPrimitives.WriteUInt16BigEndian(destination.Slice(304, 2), device.BcdDevice);
        destination[306] = device.DeviceClass;
        destination[307] = device.DeviceSubClass;
        destination[308] = device.DeviceProtocol;
        destination[309] = device.ConfigurationValue;
        destination[310] = device.NumConfigurations;
        destination[311] = (byte)(device.Interfaces?.Length ?? 0);
    }

    private static void WriteAsciiZ(string value, Span<byte> destination)
    {
        if (string.IsNullOrEmpty(value)) return;
        var bytes = Encoding.ASCII.GetBytes(value);
        int len = Math.Min(bytes.Length, destination.Length - 1);
        bytes.AsSpan(0, len).CopyTo(destination);
    }

    private static string ReadAsciiZ(ReadOnlySpan<byte> src)
    {
        int nul = src.IndexOf((byte)0);
        return Encoding.ASCII.GetString(nul >= 0 ? src[..nul] : src).Trim();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        StopAsync().GetAwaiter().GetResult();
    }
}
