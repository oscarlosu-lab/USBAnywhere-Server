using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;
using USBAnywhere.Server.Models;
using USBAnywhere.Server.Services;
using Xunit;

namespace USBAnywhere.Server.Tests;

public class LocalUsbDeviceTests
{
    [Fact]
    public void LocalUsbDevice_VidPid_FormattedCorrectly()
    {
        var device = new LocalUsbDevice
        {
            VendorId = 0x0781,
            ProductId = 0x5567,
            BusId = "1-1",
            Name = "SanDisk Cruzer Blade",
            Description = "Mass Storage Device"
        };

        Assert.Equal("0781:5567", device.VidPid);
        Assert.Contains("1-1", device.ToString());
        Assert.Contains("0781:5567", device.ToString());
    }

    [Fact]
    public void LocalUsbDevice_PropertyChanged_FiresOnStatusChange()
    {
        var device = new LocalUsbDevice
        {
            VendorId = 0x046D,
            ProductId = 0xC52B,
            Status = "Not shared"
        };

        string? changedProperty = null;
        device.PropertyChanged += (s, e) => changedProperty = e.PropertyName;

        device.Status = "Shared";
        Assert.Equal(nameof(LocalUsbDevice.Status), changedProperty);

        device.IsExported = true;
        Assert.Equal(nameof(LocalUsbDevice.IsExported), changedProperty);
    }

    [Theory]
    [InlineData("USB-SERIAL CH340", "Serial / UART")]
    [InlineData("Realtek USB 2.0 Camera", "Camera")]
    [InlineData("SanDisk Mass Storage", "Storage")]
    [InlineData("Logitech USB Receiver Mouse", "Mouse")]
    public void DeviceIconHelper_DetectsDeviceTypesCorrectly(string description, string expectedType)
    {
        var typeName = DeviceIconHelper.GetTypeName(0, 0, description);
        Assert.Equal(expectedType, typeName);
    }

    [Fact]
    public async Task DiscoveryResponderService_TcpAndUdpControlApi_RespondsValidJson()
    {
        using var service = new DiscoveryResponderService(port: 13241, bindAddress: "127.0.0.1");
        service.Start();
        var activePort = service.Port;
        await Task.Delay(100);

        // Test TCP STATUS
        using (var tcp = new TcpClient())
        {
            await tcp.ConnectAsync(IPAddress.Loopback, activePort);
            var stream = tcp.GetStream();
            var cmd = Encoding.UTF8.GetBytes("STATUS\n");
            await stream.WriteAsync(cmd, 0, cmd.Length);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            var json = await reader.ReadLineAsync();
            Assert.NotNull(json);
            Assert.Contains("\"status\":\"OK\"", json);
            Assert.Contains("\"platform\":\"windows\"", json);
        }

        // Test TCP LIST
        using (var tcp = new TcpClient())
        {
            await tcp.ConnectAsync(IPAddress.Loopback, activePort);
            var stream = tcp.GetStream();
            var cmd = Encoding.UTF8.GetBytes("LIST\n");
            await stream.WriteAsync(cmd, 0, cmd.Length);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            var json = await reader.ReadLineAsync();
            Assert.NotNull(json);
            Assert.Contains("\"status\":\"OK\"", json);
            Assert.Contains("\"devices\":", json);
        }
    }

    [Fact]
    public void SecurityHelper_BindAddressValidationAndResolution()
    {
        Assert.True(SecurityHelper.IsValidBindAddress(""));
        Assert.True(SecurityHelper.IsValidBindAddress("0.0.0.0"));
        Assert.True(SecurityHelper.IsValidBindAddress("100.64.0.10"));
        Assert.True(SecurityHelper.IsValidBindAddress("::1"));
        Assert.False(SecurityHelper.IsValidBindAddress("bad-ip"));
        Assert.Equal(IPAddress.Any, SecurityHelper.ResolveBindAddress(""));
        Assert.Equal(IPAddress.Parse("100.64.0.10"), SecurityHelper.ResolveBindAddress("100.64.0.10"));
    }

    [Fact]
    public void UsbipdService_ExtractRevisionFromDeviceId_ParsesHexRev()
    {
        Assert.Equal("0200", UsbipdService.ExtractRevisionFromDeviceId(@"USB\VID_0529&PID_0001&REV_0200\6&1234"));
        Assert.Equal("", UsbipdService.ExtractRevisionFromDeviceId(@"USB\VID_0529&PID_0001\6&1234"));
    }

    [Fact]
    public async Task DiscoveryResponderService_BindsSpecificLoopbackAddress()
    {
        using var service = new DiscoveryResponderService(port: 0, bindAddress: "127.0.0.1");
        service.Start();
        Assert.Equal(IPAddress.Loopback, service.BoundAddress);
        using var tcp = new TcpClient();
        await tcp.ConnectAsync(IPAddress.Loopback, service.Port);
        var cmd = Encoding.UTF8.GetBytes("STATUS\n");
        await tcp.GetStream().WriteAsync(cmd, 0, cmd.Length);
        using var reader = new StreamReader(tcp.GetStream(), Encoding.UTF8);
        var json = await reader.ReadLineAsync();
        Assert.Contains("\"status\":\"OK\"", json);
    }

    [Fact]
    public void FirewallService_BuildTcpRuleArguments_IncludesBindIpAndTlsPort()
    {
        var args = FirewallService.BuildTcpRuleArguments("USBAnywhere Server", "remoteip=10.0.0.5", "100.64.0.1", includeTlsPort: true);
        Assert.Contains("localport=3240,3241,3243", args);
        Assert.Contains("localip=100.64.0.1", args);
    }

    [Fact]
    public async Task PairingService_SingleUseRedeem_AndLockoutAfterFiveFailures()
    {
        var pairing = new PairingService();
        var (code, _) = pairing.CreateCode();
        Assert.Equal(6, code.Length);
        Assert.True(pairing.TryRedeem(code));
        Assert.False(pairing.TryRedeem(code)); // single use

        var (code2, _) = pairing.CreateCode();
        for (int i = 0; i < 5; i++) Assert.False(pairing.TryRedeem("000000" == code2 ? "111111" : "000000"));
        Assert.False(pairing.TryRedeem(code2)); // locked out

        // Live TCP PAIR test
        var (code3, _) = pairing.CreateCode();
        using var svc = new DiscoveryResponderService(port: 0, bindAddress: "127.0.0.1", pairingService: pairing);
        svc.Start();
        using var tcp = new TcpClient();
        await tcp.ConnectAsync(IPAddress.Loopback, svc.Port);
        var req = Encoding.UTF8.GetBytes($"PAIR {code3}\n");
        await tcp.GetStream().WriteAsync(req);
        using var r = new StreamReader(tcp.GetStream(), Encoding.UTF8);
        var resp = await r.ReadLineAsync();
        Assert.Contains("\"status\":\"OK\"", resp);
        Assert.Contains("\"tls_port\":", resp);
    }

    [Fact]
    public void TlsTunnelService_GeneratesSha256Fingerprint()
    {
        using var tls = new TlsTunnelService(listenPort: 0, targetPort: 3240, bindAddress: "127.0.0.1");
        Assert.Equal(64, tls.CertificateFingerprintSha256.Length);
    }

    [Fact]
    public async Task TlsTunnelService_ConfigureTunnelSocketAndLoopbackRoundTrip()
    {
        using var sample = new TcpClient();
        TlsTunnelService.ConfigureTunnelSocket(sample);
        Assert.True(sample.NoDelay);
        Assert.Equal(1, sample.Client.GetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive));

        var echo = new TcpListener(IPAddress.Loopback, 0);
        echo.Start();
        var targetPort = ((IPEndPoint)echo.LocalEndpoint).Port;
        using var cts = new System.Threading.CancellationTokenSource(System.TimeSpan.FromSeconds(5));
        var echoTask = Task.Run(async () =>
        {
            using var c = await echo.AcceptTcpClientAsync(cts.Token);
            var buf = new byte[4];
            var n = await c.GetStream().ReadAsync(buf, cts.Token);
            await c.GetStream().WriteAsync(buf.AsMemory(0, n), cts.Token);
        }, cts.Token);

        try
        {
            using var tls = new TlsTunnelService(listenPort: 0, targetPort: targetPort, bindAddress: "127.0.0.1");
            tls.Start();
            using var client = new TcpClient();
            await client.ConnectAsync(IPAddress.Loopback, tls.Port, cts.Token);
            using var ssl = new System.Net.Security.SslStream(
                client.GetStream(),
                false,
                (_, cert, _, _) => cert != null &&
                    System.Convert.ToHexString(cert.GetCertHash(System.Security.Cryptography.HashAlgorithmName.SHA256))
                        .ToLowerInvariant() == tls.CertificateFingerprintSha256);
            await ssl.AuthenticateAsClientAsync(new System.Net.Security.SslClientAuthenticationOptions
            {
                TargetHost = "127.0.0.1",
                EnabledSslProtocols = System.Security.Authentication.SslProtocols.Tls12 | System.Security.Authentication.SslProtocols.Tls13,
                AllowRenegotiation = false
            }, cts.Token);
            var payload = new byte[] { 0x4F, 0x4B, 0x21, 0x00 };
            await ssl.WriteAsync(payload, cts.Token);
            var reply = new byte[4];
            var read = await ssl.ReadAsync(reply, cts.Token);
            Assert.Equal(4, read);
            Assert.Equal(payload, reply);
            await echoTask;
        }
        finally
        {
            echo.Stop();
        }
    }

    [Fact]
    public void SessionIsolationService_EnforcesPortOwnershipAndAutoConnect()
    {
        var iso = new USBAnywhere.Server.Services.SessionIsolationService();
        iso.RegisterPortOwner(1, sessionId: 1);
        Assert.True(iso.CanSessionControlPort(1, sessionId: 1, enforceIsolation: true));
        Assert.False(iso.CanSessionControlPort(1, sessionId: 2, enforceIsolation: true));
        Assert.False(USBAnywhere.Server.Services.SessionIsolationService.EvaluateAutoConnect(false, true));
        Assert.True(USBAnywhere.Server.Services.SessionIsolationService.EvaluateAutoConnect(false, false));
    }

    [Theory]
    [InlineData("Wireless Gaming Headset, Dispositivo de entrada USB", "Wireless Gaming Headset")]
    [InlineData("Dispositivo de entrada USB", "")]
    [InlineData("Dispositivo de entrada USB, MS USB Display", "MS USB Display")]
    [InlineData("AURA LED Controller, Dispositivo de entrada USB", "AURA LED Controller")]
    [InlineData("Realtek Bluetooth 4.2 Adapter", "Realtek Bluetooth 4.2 Adapter")]
    [InlineData("TONOR TD510 Air S Mic, Dispositivo de entrada USB", "TONOR TD510 Air S Mic")]
    [InlineData("Creative Live! Cam Sync V3, Creative Live! Cam Sync V3 Mic", "Creative Live! Cam Sync V3")]
    public void UsbipdService_CleanUsbipdDescription_StripsGenericsAndCollapsesChildren(string raw, string expected)
    {
        Assert.Equal(expected, UsbipdService.CleanUsbipdDescription(raw));
    }

    [Fact]
    public void UsbipdService_ResolveBestDeviceName_PrioritizesSpecificNamesOverGenericWmi()
    {
        // Specific usbipd name wins even if WMI returned a longer generic label
        Assert.Equal(
            "Wireless Gaming Headset",
            UsbipdService.ResolveBestDeviceName("Wireless Gaming Headset, Dispositivo de entrada USB", "USB Composite Device", "Dispositivo de entrada USB"));

        // BusReported rescues all-generic HID devices
        Assert.Equal("USB Keyboard", UsbipdService.ResolveBestDeviceName("Dispositivo de entrada USB", "USB Keyboard", "Dispositivo de entrada USB"));
        Assert.Equal("Gaming KB", UsbipdService.ResolveBestDeviceName("Dispositivo de entrada USB", "Gaming KB", "Dispositivo de entrada USB"));
        Assert.Equal("USB GAMING MOUSE", UsbipdService.ResolveBestDeviceName("Dispositivo de entrada USB", "USB GAMING MOUSE", "Dispositivo de entrada USB"));

        // Non-generic WMI fallback when usbipd and BusReported are generic
        Assert.Equal("Custom Sensor", UsbipdService.ResolveBestDeviceName("Dispositivo de entrada USB", "USB Composite Device", "Custom Sensor"));
    }

    [Fact]
    public void UsbipdService_ExtractRevisionFromHardwareIds_FindsFirstRevision()
    {
        var ids = new[]
        {
            @"USB\VID_0B05&PID_19AF&MI_00",
            @"USB\VID_0B05&PID_19AF&REV_0100&MI_00"
        };
        Assert.Equal("0100", UsbipdService.ExtractRevisionFromHardwareIds(ids));
        Assert.Equal("", UsbipdService.ExtractRevisionFromHardwareIds(new[] { @"USB\VID_0B05&PID_19AF" }));
    }

    [Theory]
    [InlineData("AURA LED Controller", "💡", "RGB / LED", "Iluminación RGB")]
    [InlineData("Gaming KB", "⌨️", "Keyboard", "Teclado")]
    [InlineData("USB Keyboard", "⌨️", "Keyboard", "Teclado")]
    [InlineData("USB GAMING MOUSE", "🖱️", "Mouse", "Ratón")]
    [InlineData("TONOR TD510 Air S Mic", "🎤", "Microphone", "Micrófono")]
    [InlineData("Creative Live! Cam Sync V3, Creative Live! Cam Sync V3 Mic", "📹", "Camera", "Cámara / Webcam")]
    [InlineData("MS USB Display", "🖥️", "Display", "Pantalla")]
    [InlineData("Wireless Gaming Headset", "🎧", "Headset", "Auriculares")]
    public void DeviceIconHelper_ClassifiesRealWorldDevicesAccurately(string name, string icon, string typeEn, string typeEs)
    {
        Assert.Equal(icon, DeviceIconHelper.GetIcon(0, 0, name));
        Assert.Equal(typeEn, DeviceIconHelper.GetLocalizedTypeName(0, 0, name, "en"));
        Assert.Equal(typeEs, DeviceIconHelper.GetLocalizedTypeName(0, 0, name, "es"));
    }

    [Fact]
    public void LocalUsbDevice_ClassifiesUsingEnrichedNameWhenDescriptionIsGeneric()
    {
        var dev = new LocalUsbDevice
        {
            VendorId = 0x30FA,
            ProductId = 0x2350,
            Description = "Dispositivo de entrada USB",
            Name = "USB Keyboard"
        };
        Assert.Equal("⌨️", dev.Icon);
        Assert.Equal("Keyboard", dev.TypeName);
        Assert.Contains("USB Keyboard", dev.FullTooltip);
        Assert.Contains("Dispositivo de entrada USB", dev.FullTooltip);
    }

    [Fact]
    public void ServerUsbIdsService_FiltersGenericsAndCombinesVendorWithUsbClass()
    {
        var tmp = Path.Combine(Path.GetTempPath(), $"usbids_test_{Guid.NewGuid():N}.ids");
        try
        {
            File.WriteAllText(tmp, "9999  Acme Hardware\n\t0001  USB Input Device\n\t0002  Widget Pro\n");
            var svc = new ServerUsbIdsService(null, tmp, loadBuiltIn: true);

            Assert.Equal("QinHeng Electronics CH340 Serial", svc.ResolveName(0x1A86, 0x7523, UsbDeviceCategory.Serial));
            Assert.Null(svc.LookupProduct(0x9999, 0x0001));
            Assert.Equal("Acme Hardware Widget Pro", svc.ResolveName(0x9999, 0x0002, UsbDeviceCategory.Hid));
            Assert.Equal("Acme Hardware — Mouse", svc.ResolveName(0x9999, 0x0001, UsbDeviceCategory.Mouse));
        }
        finally
        {
            if (File.Exists(tmp)) File.Delete(tmp);
        }
    }

    [Fact]
    public void UsbipdService_ResolveUniversalDeviceName_FollowsAllSixLayersIndependentlyOfLocale()
    {
        var tmp = Path.Combine(Path.GetTempPath(), $"usbids_univ_{Guid.NewGuid():N}.ids");
        try
        {
            File.WriteAllText(tmp, "1234  VendorX\n\t5678  Model Y\n");
            var db = new ServerUsbIdsService(null, tmp, loadBuiltIn: false);

            // Foreign-locale OS placeholder ("جهاز إدخال USB") bypassed by Layer 1 (FriendlyName)
            var hw1 = new UsbHardwareMetadata("Real Friendly Name", "OEM Name", "iProduct Name", "0100", UsbDeviceCategory.Hid);
            Assert.Equal("Real Friendly Name", UsbipdService.ResolveUniversalDeviceName("جهاز إدخال USB", hw1, "جهاز إدخال USB", 0x1234, 0x5678, db));

            // Layer 2 (OEM INF DeviceDesc)
            var hw2 = new UsbHardwareMetadata(null, "Realtek Bluetooth 4.2 Adapter", "Bluetooth Radio", "0110", UsbDeviceCategory.Bluetooth);
            Assert.Equal("Realtek Bluetooth 4.2 Adapter", UsbipdService.ResolveUniversalDeviceName("USB 입력 장치", hw2, null, 0x1234, 0x5678, db));

            // Layer 3 (iProduct BusReported)
            var hw3 = new UsbHardwareMetadata(null, null, "Gaming KB", "4003", UsbDeviceCategory.Keyboard);
            Assert.Equal("Gaming KB", UsbipdService.ResolveUniversalDeviceName("USB 입력 장치", hw3, null, 0x1234, 0x5678, db));

            // Layer 5 (usb.ids / usb.ids.extra)
            var hw5 = new UsbHardwareMetadata(null, null, null, "", UsbDeviceCategory.Hid);
            Assert.Equal("VendorX Model Y", UsbipdService.ResolveUniversalDeviceName("USB 입력 장치", hw5, null, 0x1234, 0x5678, db));

            // Layer 6 (USB-IF class fallback when nothing else matches)
            var hw6 = new UsbHardwareMetadata(null, null, null, "", UsbDeviceCategory.Printer);
            Assert.Equal("USB Printer (ABCD:0001)", UsbipdService.ResolveUniversalDeviceName("Dispositivo de entrada USB", hw6, null, 0xABCD, 0x0001, db));
        }
        finally
        {
            if (File.Exists(tmp)) File.Delete(tmp);
        }
    }

    [Fact]
    public void DeviceIconHelper_UsesUsbClassFallbackWithoutOverridingSpecificText()
    {
        // Brand-only name falls back to USB-IF CompatibleIds class
        Assert.Equal("🖱️", DeviceIconHelper.GetIcon(0, 0, "Viper X7 Pro", UsbDeviceCategory.Mouse));
        Assert.Equal("Mouse", DeviceIconHelper.GetLocalizedTypeName(0, 0, "Viper X7 Pro", "en", UsbDeviceCategory.Mouse));
        Assert.Equal("Ratón", DeviceIconHelper.GetLocalizedTypeName(0, 0, "Viper X7 Pro", "es", UsbDeviceCategory.Mouse));

        // Text refinement ("Mic") beats broader USB-IF class ("Audio")
        Assert.Equal("🎤", DeviceIconHelper.GetIcon(0, 0, "TONOR TD510 Air S Mic", UsbDeviceCategory.Audio));
        Assert.Equal("Microphone", DeviceIconHelper.GetLocalizedTypeName(0, 0, "TONOR TD510 Air S Mic", "en", UsbDeviceCategory.Audio));
    }
}
