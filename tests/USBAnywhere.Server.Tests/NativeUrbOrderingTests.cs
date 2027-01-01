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
using USBAnywhere.Server.Services;
using Xunit;

namespace USBAnywhere.Server.Tests;

public class NativeUrbOrderingTests
{
    private static readonly byte[] BulkConfig =
    {
        9, 2, 32, 0, 1, 1, 0, 0x80, 50,
        9, 4, 0, 0, 2, 8, 6, 0x50, 0,
        7, 5, 0x81, 2, 0x00, 0x02, 0,
        7, 5, 0x02, 2, 0x00, 0x02, 0
    };

    [Fact]
    public async Task BulkOut_ReachesTheDeviceInWireOrder()
    {
        var device = new ManualTransport { AutoComplete = true };
        await using var session = await Session.OpenAsync(device);

        const uint count = 2000;
        using var burst = new MemoryStream();
        for (uint i = 1; i <= count; i++)
            burst.Write(Submit(i, isIn: false, ep: 2, length: 4, payload: BitConverter.GetBytes(i)));
        await session.Stream.WriteAsync(burst.ToArray());

        for (uint i = 1; i <= count; i++)
            Assert.Equal(i, (await session.ReadReplyAsync()).Seq);
        Assert.Equal(Enumerable.Range(1, (int)count).Select(i => (uint)i), device.Submitted.Select(r => r.SeqNum));
    }

    [Fact]
    public async Task Replies_KeepEndpointOrder_ButDoNotBlockOtherEndpoints()
    {
        var device = new ManualTransport();
        await using var session = await Session.OpenAsync(device);
        await session.Stream.WriteAsync(Submit(1, isIn: true, ep: 1, length: 1));
        await session.Stream.WriteAsync(Submit(2, isIn: true, ep: 1, length: 1));
        await session.Stream.WriteAsync(Submit(3, isIn: true, ep: 3, length: 1));
        await device.WaitForAsync(3);

        device.Complete(2);
        device.Complete(3);
        Assert.Equal(3u, (await session.ReadReplyAsync(inBytes: 1)).Seq);
        device.Complete(1);
        Assert.Equal(1u, (await session.ReadReplyAsync(inBytes: 1)).Seq);
        Assert.Equal(2u, (await session.ReadReplyAsync(inBytes: 1)).Seq);
    }

    [Fact]
    public async Task SetInterface_FinishesBeforeTheNextUrbIsSubmitted()
    {
        var device = new ManualTransport();
        await using var session = await Session.OpenAsync(device);
        await session.Stream.WriteAsync(Submit(1, isIn: false, ep: 0, length: 0, setup: new byte[] { 0x01, 0x0B, 1, 0, 0, 0, 0, 0 }));
        await session.Stream.WriteAsync(Submit(2, isIn: true, ep: 1, length: 1));
        await device.WaitForAsync(1);
        await Task.Delay(150);
        Assert.Single(device.Submitted);

        device.Complete(1);
        await device.WaitForAsync(2);
    }

    [Fact]
    public async Task Unlink_AbortsTheEndpointOnlyWhenNothingLiveIsPendingOnIt()
    {
        var device = new ManualTransport { IgnoreCancellation = true };
        await using var session = await Session.OpenAsync(device);
        await session.Stream.WriteAsync(Submit(1, isIn: true, ep: 1, length: 1));
        await session.Stream.WriteAsync(Submit(2, isIn: true, ep: 1, length: 1));
        await device.WaitForAsync(2);

        await session.Stream.WriteAsync(Unlink(10, 1));
        Assert.Equal(-104, (await session.ReadReplyAsync()).Status);
        await Task.Delay(150);
        Assert.Empty(device.Aborted);

        await session.Stream.WriteAsync(Unlink(11, 2));
        Assert.Equal(-104, (await session.ReadReplyAsync()).Status);
        Assert.Equal((byte)0x81, await device.FirstAbort.Task.WaitAsync(TimeSpan.FromSeconds(3)));
    }

    [Fact]
    public async Task MaxPacketSize_IsLearnedFromTheConfigurationDescriptor()
    {
        var device = new ManualTransport { AutoComplete = true, ControlInData = BulkConfig };
        await using var session = await Session.OpenAsync(device);
        await session.Stream.WriteAsync(Submit(1, isIn: true, ep: 0, length: 32, setup: new byte[] { 0x80, 0x06, 0, 2, 0, 0, 32, 0 }));
        await session.ReadReplyAsync(inBytes: 32);
        await session.Stream.WriteAsync(Submit(2, isIn: false, ep: 2, length: 512, payload: new byte[512]));
        await session.ReadReplyAsync();
        Assert.Equal((ushort)512, device.Submitted.Single(r => r.SeqNum == 2).MaxPacketSize);
    }

    [Fact]
    public async Task UnpluggedDevice_ClosesTheSession()
    {
        var device = new ManualTransport();
        await using var session = await Session.OpenAsync(device);
        await session.Stream.WriteAsync(Submit(1, isIn: true, ep: 1, length: 1));
        await device.WaitForAsync(1);
        device.Complete(1, NativeUsbipTcpServer.ErrNoDevice);
        Assert.Equal(NativeUsbipTcpServer.ErrNoDevice, (await session.ReadReplyAsync()).Status);
        await device.Disposed.Task.WaitAsync(TimeSpan.FromSeconds(3));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OwnerDisconnect_HangsUpOnTheClient_WithoutWaitingForWindowsToReleaseTheDevice(bool stopServer)
    {
        using var released = new ManualResetEventSlim();
        var device = new ManualTransport { ReleaseGate = released };
        await using var session = await Session.OpenAsync(device);
        await session.Stream.WriteAsync(Submit(1, isIn: true, ep: 1, length: 1));
        await device.WaitForAsync(1);
        try
        {
            if (stopServer) _ = session.Server.StopAsync();
            else Assert.True(session.Server.DisconnectBusId("1-2"));
            await session.WaitForHangUpAsync(TimeSpan.FromSeconds(2));
            Assert.False(device.Disposed.Task.IsCompleted);
        }
        finally { released.Set(); }
        await device.Disposed.Task.WaitAsync(TimeSpan.FromSeconds(3));
    }

    [Fact]
    public async Task Reply_NeverAnnouncesMoreDataThanItSends()
    {
        var device = new ManualTransport { AutoComplete = true, ControlInData = new byte[18], OverstateLength = true };
        await using var session = await Session.OpenAsync(device);
        await session.Stream.WriteAsync(Submit(1, isIn: true, ep: 0, length: 64, setup: new byte[] { 0x80, 0x06, 0, 1, 0, 0, 64, 0 }));
        Assert.Equal(1u, (await session.ReadReplyAsync(inBytes: 18)).Seq);
        Assert.Equal(18, session.LastInLength);
        await session.Stream.WriteAsync(Submit(2, isIn: false, ep: 2, length: 4, payload: new byte[4]));
        Assert.Equal(2u, (await session.ReadReplyAsync()).Seq);
    }

    [Fact]
    public void EndpointMap_FollowsAlternateSettings_AndIgnoresTruncatedDescriptors()
    {
        var config = new byte[]
        {
            9, 2, 41, 0, 1, 1, 0, 0x80, 50,
            9, 4, 0, 0, 1, 0xFF, 0, 0, 0,
            7, 5, 0x02, 2, 64, 0, 0,
            9, 4, 0, 1, 1, 0xFF, 0, 0, 0,
            7, 5, 0x02, 2, 0x00, 0x02, 0
        };
        var map = new UsbEndpointMap();
        Assert.False(map.Learn(config.AsSpan(0, 9)));
        Assert.Equal(0, map.GetMaxPacketSize(0x02));
        Assert.True(map.Learn(config));
        Assert.Equal(64, map.GetMaxPacketSize(0x02));
        map.OnSetInterface(0, 1);
        Assert.Equal(512, map.GetMaxPacketSize(0x02));
        map.OnSetConfiguration();
        Assert.Equal(64, map.GetMaxPacketSize(0x02));
    }

    [Fact]
    public async Task GetConfigurationDescriptor_MasksRemoteWakeupBit()
    {
        var configDesc = new byte[]
        {
            9, 2, 9, 0, 1, 1, 0, 0xA0, 50 // bmAttributes bit 5 (REMOTE_WAKEUP) set
        };
        var device = new ManualTransport { AutoComplete = true, ControlInData = configDesc };
        await using var session = await Session.OpenAsync(device);
        await session.Stream.WriteAsync(Submit(1, isIn: true, ep: 0, length: 9, setup: new byte[] { 0x80, 0x06, 0, 2, 0, 0, 9, 0 }));
        var reply = await session.ReadReplyAsync(inBytes: 9);
        Assert.Equal(1u, reply.Seq);
        Assert.Equal(0x80, configDesc[7]);
    }

    private static byte[] Submit(uint seq, bool isIn, uint ep, int length, byte[]? setup = null, byte[]? payload = null)
    {
        var buf = new byte[48 + (payload?.Length ?? 0)];
        BinaryPrimitives.WriteUInt32BigEndian(buf.AsSpan(0), NativeUsbipTcpServer.CmdSubmit);
        BinaryPrimitives.WriteUInt32BigEndian(buf.AsSpan(4), seq);
        BinaryPrimitives.WriteUInt32BigEndian(buf.AsSpan(12), isIn ? 1u : 0u);
        BinaryPrimitives.WriteUInt32BigEndian(buf.AsSpan(16), ep);
        BinaryPrimitives.WriteInt32BigEndian(buf.AsSpan(24), length);
        setup?.CopyTo(buf, 40);
        payload?.CopyTo(buf, 48);
        return buf;
    }

    private static byte[] Unlink(uint seq, uint target)
    {
        var buf = new byte[48];
        BinaryPrimitives.WriteUInt32BigEndian(buf.AsSpan(0), NativeUsbipTcpServer.CmdUnlink);
        BinaryPrimitives.WriteUInt32BigEndian(buf.AsSpan(4), seq);
        BinaryPrimitives.WriteUInt32BigEndian(buf.AsSpan(20), target);
        return buf;
    }

    private sealed class Session : IAsyncDisposable
    {
        private readonly NativeUsbipTcpServer _server;
        private readonly TcpClient _client;
        public NativeUsbipTcpServer Server => _server;
        public NetworkStream Stream { get; }
        public int LastInLength { get; private set; }

        private Session(NativeUsbipTcpServer server, TcpClient client)
        {
            _server = server;
            _client = client;
            Stream = client.GetStream();
        }

        public static async Task<Session> OpenAsync(IUsbDeviceTransport transport)
        {
            var desc = new ExportedUsbDescriptor("/usb/1-2", "1-2", 1, 2, 3, 1, 2, 0x0100, 0, 0, 0, 1, 1, Array.Empty<UsbInterfaceDescriptor>());
            var server = new NativeUsbipTcpServer(() => new[] { desc }, (_, _) => Task.FromResult<IUsbDeviceTransport?>(transport));
            server.Start(IPAddress.Loopback, 0);
            var client = new TcpClient { NoDelay = true };
            await client.ConnectAsync(IPAddress.Loopback, server.BoundPort);
            var session = new Session(server, client);
            var import = new byte[40];
            BinaryPrimitives.WriteUInt16BigEndian(import.AsSpan(0), UsbipWireGuard.ProtocolVersion);
            BinaryPrimitives.WriteUInt16BigEndian(import.AsSpan(2), NativeUsbipTcpServer.OpReqImport);
            Encoding.ASCII.GetBytes("1-2").CopyTo(import, 8);
            await session.Stream.WriteAsync(import);
            Assert.True(await UsbipWireGuard.ReadExactAsync(session.Stream, new byte[8 + NativeUsbipTcpServer.ExportedDeviceRecordSize]));
            return session;
        }

        public async Task<(uint Seq, int Status)> ReadReplyAsync(int inBytes = 0)
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            var buf = new byte[48 + inBytes];
            Assert.True(await UsbipWireGuard.ReadExactAsync(Stream, buf, timeout.Token));
            if (inBytes > 0) LastInLength = BinaryPrimitives.ReadInt32BigEndian(buf.AsSpan(24));
            return (BinaryPrimitives.ReadUInt32BigEndian(buf.AsSpan(4)), BinaryPrimitives.ReadInt32BigEndian(buf.AsSpan(20)));
        }

        public async Task WaitForHangUpAsync(TimeSpan limit)
        {
            using var timeout = new CancellationTokenSource(limit);
            try
            {
                while (await Stream.ReadAsync(new byte[256], timeout.Token) > 0) { }
            }
            catch (IOException) { }
        }

        public async ValueTask DisposeAsync()
        {
            _client.Dispose();
            await _server.StopAsync();
            _server.Dispose();
        }
    }

    private sealed class ManualTransport : IUsbDeviceTransport
    {
        private readonly ConcurrentDictionary<uint, TaskCompletionSource<UsbUrbResult>> _pending = new();
        private readonly ConcurrentQueue<UsbUrbRequest> _submitted = new();

        public bool AutoComplete { get; init; }
        public bool IgnoreCancellation { get; init; }
        public byte[]? ControlInData { get; init; }
        public bool OverstateLength { get; init; }
        public ManualResetEventSlim? ReleaseGate { get; init; }
        public IReadOnlyCollection<UsbUrbRequest> Submitted => _submitted;
        public ConcurrentQueue<byte> Aborted { get; } = new();
        public TaskCompletionSource<byte> FirstAbort { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Disposed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<UsbUrbResult> SubmitUrbAsync(UsbUrbRequest request, CancellationToken ct)
        {
            var tcs = new TaskCompletionSource<UsbUrbResult>(TaskCreationOptions.RunContinuationsAsynchronously);
            _pending[request.SeqNum] = tcs;
            _submitted.Enqueue(request);
            if (AutoComplete)
            {
                await Task.Yield();
                return Success(request);
            }
            if (!IgnoreCancellation)
                ct.Register(() => tcs.TrySetResult(new UsbUrbResult { Status = -104 }));
            return await tcs.Task;
        }

        private UsbUrbResult Success(UsbUrbRequest r)
        {
            if (!r.IsIn) return new UsbUrbResult { ActualLength = r.TransferBufferLength };
            var data = r.TransferType == UsbTransferType.Control && ControlInData != null
                ? ControlInData
                : new byte[r.TransferBufferLength];
            return new UsbUrbResult { ActualLength = OverstateLength ? 64u : (uint)data.Length, InData = data };
        }

        public void Complete(uint seq, int status = 0) =>
            _pending[seq].TrySetResult(status == 0 ? Success(_submitted.Single(r => r.SeqNum == seq)) : new UsbUrbResult { Status = status });

        public async Task WaitForAsync(int count)
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            while (_submitted.Count < count) await Task.Delay(5, timeout.Token);
        }

        public Task<bool> CancelEndpointAsync(byte endpointAddress, CancellationToken ct)
        {
            Aborted.Enqueue(endpointAddress);
            FirstAbort.TrySetResult(endpointAddress);
            foreach (var p in _pending.Values) p.TrySetResult(new UsbUrbResult { Status = -104 });
            return Task.FromResult(true);
        }

        public Task<bool> SetConfigurationAsync(byte configurationValue, CancellationToken ct) => Task.FromResult(true);
        public Task<bool> SelectInterfaceAsync(byte interfaceNumber, byte alternateSetting, CancellationToken ct) => Task.FromResult(true);
        public Task<bool> ClearEndpointHaltAsync(byte endpointAddress, CancellationToken ct) => Task.FromResult(true);
        public Task<bool> ResetDeviceAsync(CancellationToken ct) => Task.FromResult(true);
        public void Dispose()
        {
            ReleaseGate?.Wait(TimeSpan.FromSeconds(10));
            Disposed.TrySetResult();
        }
    }
}
