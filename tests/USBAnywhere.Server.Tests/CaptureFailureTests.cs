using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text;
using USBAnywhere.Server.Services;
using Xunit;

namespace USBAnywhere.Server.Tests;

public class CaptureFailureTests
{
    private const int Vetoed = 0x17;

    [Fact]
    public async Task Retry_StopsAsSoonAsTheDeviceIsReleased()
    {
        var results = new Queue<int>(new[] { Vetoed, 0, Vetoed });
        Assert.Equal(0, await VBoxUsbCaptureManager.RetryWhileVetoedAsync(results.Dequeue, 3, 1, CancellationToken.None));
        Assert.Single(results);
    }

    [Theory]
    [InlineData(Vetoed, 3)]
    [InlineData(0x33, 1)]
    public async Task Retry_IsBounded_AndOnlyForAVeto(int result, int expectedCalls)
    {
        int calls = 0;
        Assert.Equal(result, await VBoxUsbCaptureManager.RetryWhileVetoedAsync(() => { calls++; return result; }, 3, 1, CancellationToken.None));
        Assert.Equal(expectedCalls, calls);
    }

    [Fact]
    public async Task Retry_StopsWhenWindowsAlreadyWaited()
    {
        int calls = 0;
        Assert.Equal(Vetoed, await VBoxUsbCaptureManager.RetryWhileVetoedAsync(
            () => { calls++; Thread.Sleep(40); return Vetoed; }, 3, 1, CancellationToken.None, windowMs: 20));
        Assert.Equal(1, calls);
    }

    [Theory]
    [InlineData(UsbCaptureFailure.InUseOnHost, 2u)]
    [InlineData(UsbCaptureFailure.NeedsAdministrator, 1u)]
    public async Task Import_TellsTheClientWhenTheDeviceIsBusy_AndCanBeTriedAgain(UsbCaptureFailure failure, uint expected)
    {
        var device = new ExportedUsbDescriptor("/usb/1-3", "1-3", 1, 3, 3, 0x1234, 0x5678, 0x0100, 0, 0, 0, 1, 1,
            new[] { new UsbInterfaceDescriptor(3, 0, 0) });
        int opens = 0;
        var server = new NativeUsbipTcpServer(() => new[] { device },
            (_, _) => { opens++; throw new UsbCaptureException(failure, "x"); });
        server.Start(IPAddress.Loopback, 0);
        try
        {
            for (int i = 0; i < 2; i++)
            {
                using var tcp = new TcpClient();
                await tcp.ConnectAsync(IPAddress.Loopback, server.BoundPort);
                var req = new byte[40];
                BinaryPrimitives.WriteUInt16BigEndian(req, UsbipWireGuard.ProtocolVersion);
                BinaryPrimitives.WriteUInt16BigEndian(req.AsSpan(2), NativeUsbipTcpServer.OpReqImport);
                Encoding.ASCII.GetBytes("1-3").CopyTo(req, 8);
                await tcp.GetStream().WriteAsync(req);
                var reply = new byte[8];
                Assert.True(await UsbipWireGuard.ReadExactAsync(tcp.GetStream(), reply));
                Assert.Equal(expected, BinaryPrimitives.ReadUInt32BigEndian(reply.AsSpan(4)));
            }
            Assert.Equal(2, opens);
        }
        finally { await server.StopAsync(); }
    }

    [Theory]
    [InlineData("log_capture_in_use")]
    [InlineData("log_capture_needs_admin")]
    public void Texts_ExistInEveryLanguage_WithNameAndPort(string key)
    {
        var loc = new LocalizationService();
        var texts = new[] { "es", "en", "zh-CN", "ja", "ko", "de", "fr", "pt", "hi", "ar", "ru", "it", "id", "tr", "pl" }
            .Select(l => loc.GetFormattedText(key, l, "Dongle", "1-3")).ToList();
        Assert.All(texts, t => { Assert.Contains("Dongle", t); Assert.Contains("1-3", t); });
        Assert.Equal(15, texts.Distinct().Count());
    }
}
