using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using USBAnywhere.Server.Services;
using Xunit;

namespace USBAnywhere.Server.Tests;

public class NativeVBoxServerTests
{
    private static string FindDriversDir()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            var candidate = Path.Combine(dir.FullName, "portable", "drivers");
            if (Directory.Exists(candidate)) return candidate;
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("portable/drivers not found upwards from test base directory.");
    }

    [Fact]
    public void KernelStructs_MatchExactPack4AbiSizes()
    {
        Assert.Equal(8, Marshal.SizeOf<VBoxUsbIoctl.USBSUP_VERSION>());
        Assert.Equal(4, Marshal.SizeOf<VBoxUsbIoctl.USBSUP_GETNUMDEV>());
        Assert.Equal(4, Marshal.SizeOf<VBoxUsbIoctl.USBFILTERFIELD>());
        Assert.Equal(312, Marshal.SizeOf<VBoxUsbIoctl.USBFILTER>());
        Assert.Equal(IntPtr.Size == 8 ? 12 : 8, Marshal.SizeOf<VBoxUsbIoctl.USBSUP_FLTADDOUT>());
        Assert.Equal(2, Marshal.SizeOf<VBoxUsbIoctl.USBSUP_CLAIMDEV>());
        Assert.Equal(1, Marshal.SizeOf<VBoxUsbIoctl.USBSUP_SET_CONFIG>());
        Assert.Equal(2, Marshal.SizeOf<VBoxUsbIoctl.USBSUP_SELECT_INTERFACE>());
        Assert.Equal(1, Marshal.SizeOf<VBoxUsbIoctl.USBSUP_CLEAR_ENDPOINT>());
        Assert.Equal(8, Marshal.SizeOf<VBoxUsbIoctl.USBSUP_ISOCPKT>());
        Assert.Equal(IntPtr.Size == 8 ? 104 : 96, Marshal.SizeOf<VBoxUsbIoctl.USBSUP_URB>());
    }

    [Fact]
    public void IoctlCodes_MatchOfficialVBoxAbi()
    {
        Assert.Equal(0x00229808u, VBoxUsbIoctl.SupUsbFltGetNumDevices);
        Assert.Equal(0x00229840u, VBoxUsbIoctl.SupUsbFltGetVersion);
        Assert.Equal(0x00229844u, VBoxUsbIoctl.SupUsbFltAddFilter);
        Assert.Equal(0x00229848u, VBoxUsbIoctl.SupUsbFltRemoveFilter);
        Assert.Equal(0x00229854u, VBoxUsbIoctl.SupUsbFltRunFilters);
        Assert.Equal(0x0022985Cu, VBoxUsbIoctl.SupUsbFltGetDevice);

        Assert.Equal(0x0022981Cu, VBoxUsbIoctl.SupUsbSendUrb);
        Assert.Equal(0x00229820u, VBoxUsbIoctl.SupUsbReset);
        Assert.Equal(0x00229824u, VBoxUsbIoctl.SupUsbSelectInterface);
        Assert.Equal(0x00229828u, VBoxUsbIoctl.SupUsbSetConfig);
        Assert.Equal(0x0022982Cu, VBoxUsbIoctl.SupUsbClaimDevice);
        Assert.Equal(0x00229830u, VBoxUsbIoctl.SupUsbReleaseDevice);
        Assert.Equal(0x00229838u, VBoxUsbIoctl.SupUsbClearEndpoint);
        Assert.Equal(0x0022983Cu, VBoxUsbIoctl.SupUsbGetVersion);
        Assert.Equal(0x00229840u, VBoxUsbIoctl.SupUsbAbortEndpoint);
    }

    [Fact]
    public void FilterBuilder_EncodesMagicFieldsAndSerialCorrectly()
    {
        var filter = VBoxUsbFilterBuilder.CreateCaptureFilter(0x046D, 0xC52B, 0x1203, 1, 4, "ABC123", oneShot: true);
        Assert.Equal(VBoxUsbIoctl.UsbFilterMagic, filter.Magic);
        Assert.Equal(VBoxUsbIoctl.UsbFilterTypeOneShotCapture, filter.FilterType);
        Assert.Equal(VBoxUsbIoctl.UsbFilterMatchNumExact, filter.Field0.Match);
        Assert.Equal((ushort)0x046D, filter.Field0.Value);
        Assert.Equal(VBoxUsbIoctl.UsbFilterMatchNumExact, filter.Field1.Match);
        Assert.Equal((ushort)0xC52B, filter.Field1.Value);
        Assert.Equal((ushort)0x1203, filter.Field2.Value);
        Assert.Equal((ushort)1, filter.Field6.Value);
        Assert.Equal((ushort)4, filter.Field7.Value);
        Assert.Equal(VBoxUsbIoctl.UsbFilterMatchStrExact, filter.Field10.Match);
        Assert.Equal((ushort)1, filter.Field10.Value);
        Assert.Equal((uint)7, filter.OffCurEnd);
        Assert.Equal(0, filter.StrTab[0]);
        Assert.Equal("ABC123", Encoding.UTF8.GetString(filter.StrTab, 1, 6));
        Assert.All(filter.StrTab[7..], b => Assert.Equal(0, b));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("A")]
    [InlineData("ABC123")]
    public void FilterBuilder_StringTableSatisfiesDriverValidation(string? serial)
    {
        var filter = VBoxUsbFilterBuilder.CreateCaptureFilter(0x046D, 0xC52B, serialNumber: serial);
        Assert.True(PassesUsbFilterValidate(filter));
    }

    [Fact]
    public void FilterBuilder_RejectsSerialThatDoesNotFit()
    {
        Assert.True(PassesUsbFilterValidate(VBoxUsbFilterBuilder.CreateCaptureFilter(1, 2, serialNumber: new string('x', 254))));
        Assert.Throws<ArgumentException>(() => VBoxUsbFilterBuilder.CreateCaptureFilter(1, 2, serialNumber: new string('x', 255)));
    }

    /// <summary>Mirrors the string table rules of USBFilterValidate() in VirtualBox USBFilter.cpp.</summary>
    private static bool PassesUsbFilterValidate(VBoxUsbIoctl.USBFILTER f)
    {
        bool usesString = f.Field10.Match == VBoxUsbIoctl.UsbFilterMatchStrExact;
        if (f.OffCurEnd >= f.StrTab.Length || f.StrTab[0] != 0) return false;
        if (usesString && f.Field10.Value > f.OffCurEnd) return false;

        int pos = 1;
        while (pos < f.OffCurEnd)
        {
            int end = Array.IndexOf(f.StrTab, (byte)0, pos);
            if (end < 0 || !usesString || f.Field10.Value != pos) return false;
            pos = end + 1;
        }
        if (pos - 1 != f.OffCurEnd) return false;
        return Array.TrueForAll(f.StrTab[pos..], b => b == 0);
    }

    private static NativeUsbDeviceInfo Device(uint hub, uint port, string serial = "") => new(
        $"{hub}-{port}", hub, port, 0x345F, 0x9132, "0100", serial, @"USB\VID_345F&PID_9132\X", "", "Twin",
        UsbDeviceCategory.Unknown, port);

    [Fact]
    public void CaptureFilter_TargetsOnlyThePhysicalPort_NotAnIdenticalTwin()
    {
        var five = VBoxUsbCaptureManager.BuildCaptureFilter(Device(1, 5, "SN1"));
        var seven = VBoxUsbCaptureManager.BuildCaptureFilter(Device(1, 7, "SN1"));
        Assert.Equal(VBoxUsbIoctl.UsbFilterMatchNumExact, five.Field7.Match);
        Assert.Equal((ushort)5, five.Field7.Value);
        Assert.Equal((ushort)7, seven.Field7.Value);
        // The driver never reports a bus number and compares serials case-sensitively: neither may be required.
        Assert.Equal(VBoxUsbIoctl.UsbFilterMatchIgnore, five.Field6.Match);
        Assert.Equal(VBoxUsbIoctl.UsbFilterMatchIgnore, five.Field10.Match);
        Assert.Throws<InvalidOperationException>(() => VBoxUsbCaptureManager.BuildCaptureFilter(Device(1, 0)));
    }

    [Fact]
    public void VBoxUsbAbiConstants_MatchOfficialHeaders()
    {
        Assert.Equal((ushort)7, VBoxUsbIoctl.UsbFilterMatchStrExact);
        Assert.Equal(0x00220444u, NativeUsbHubQuery.IOCTL_USB_HUB_CYCLE_PORT);
        Assert.Equal(0x3u, VBoxUsbCaptureManager.CmRemoveFlags);
        Assert.Equal(0u, VBoxUsbCaptureManager.CmSetupDevnodeReady);
    }

    [Fact]
    public void FilterBuilder_EncodesClassSubClassProtocol_WhenProvided()
    {
        var empty = VBoxUsbFilterBuilder.CreateCaptureFilter(0x0951, 0x1666);
        Assert.Equal(VBoxUsbIoctl.UsbFilterMatchIgnore, empty.Field3.Match);
        Assert.Equal(VBoxUsbIoctl.UsbFilterMatchIgnore, empty.Field4.Match);
        Assert.Equal(VBoxUsbIoctl.UsbFilterMatchIgnore, empty.Field5.Match);

        var hubDetails = new UsbHubDeviceDetails(
            5u, 0x0951, 0x1666, 0x0001, 0x08, 0x06, 0x50, 1, 1, Array.Empty<UsbInterfaceDescriptor>());
        var filter = VBoxUsbCaptureManager.BuildCaptureFilter(Device(1, 3), hubDetails);
        Assert.Equal(VBoxUsbIoctl.UsbFilterMatchNumExact, filter.Field2.Match);
        Assert.Equal((ushort)0x0001, filter.Field2.Value);
        Assert.Equal(VBoxUsbIoctl.UsbFilterMatchNumExact, filter.Field3.Match);
        Assert.Equal((ushort)0x08, filter.Field3.Value);
        Assert.Equal(VBoxUsbIoctl.UsbFilterMatchNumExact, filter.Field4.Match);
        Assert.Equal((ushort)0x06, filter.Field4.Value);
        Assert.Equal(VBoxUsbIoctl.UsbFilterMatchNumExact, filter.Field5.Match);
        Assert.Equal((ushort)0x50, filter.Field5.Value);
        Assert.Equal((ushort)3, filter.Field7.Value);
    }

    [Fact]
    public void PathService_DiagnosticReport_ReferencesBundledDriversNotUsbipdWin()
    {
        var report = PathService.GetDiagnosticReport();
        Assert.DoesNotContain("usbipd-win", report, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("drivers", report, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(0, false, 1u)] // low speed (mice)
    [InlineData(1, false, 2u)] // full speed
    [InlineData(2, false, 3u)] // high speed
    [InlineData(2, true, 5u)]  // Windows reports SuperSpeed devices as high speed unless EX_V2 is queried
    public void ToLinuxSpeed_MapsRealBusSpeed(byte windows, bool superSpeed, uint linux) =>
        Assert.Equal(linux, NativeUsbHubQuery.ToLinuxSpeed(windows, superSpeed));

    [Fact]
    public void ExportedDescriptor_AdvertisesWhatTheHubReports()
    {
        var config = new byte[]
        {
            9, 2, 34, 0, 2, 1, 0, 0x80, 50,
            9, 4, 0, 0, 0, 3, 1, 2, 0,
            9, 4, 0, 1, 0, 9, 9, 9, 0,
            7, 5, 0x81, 3, 8, 0, 10
        };
        var interfaces = NativeUsbHubQuery.ParseInterfaces(config);
        Assert.Equal(new[] { new UsbInterfaceDescriptor(3, 1, 2) }, interfaces);

        var exported = NativeUsbEnumerator.BuildExportedDescriptor(
            Device(1, 2), new UsbHubDeviceDetails(1, 0x30FA, 0x2350, 0x0100, 0xEF, 2, 1, 1, 1, interfaces));
        Assert.Equal(1u, exported.Speed);
        Assert.Equal((byte)0xEF, exported.DeviceClass);
        Assert.Equal(2u, exported.DevNum);
    }

    [Fact]
    public void RestoreCapturedIdentities_KeepsTheRealDeviceWhileAClientUsesIt()
    {
        var original = Device(1, 5);
        var stub = original with { VendorId = 0x80EE, ProductId = 0xCAFE, InstanceId = @"USB\VID_80EE&PID_CAFE\1" };
        var captured = new Dictionary<string, NativeUsbDeviceInfo> { ["1-5"] = original };

        Assert.Same(original, Assert.Single(UsbipdService.RestoreCapturedIdentities(new[] { stub }, captured)));
        // A different device in that port is never disguised as the captured one.
        var other = Device(1, 5) with { VendorId = 0x1111, InstanceId = "other" };
        Assert.Same(other, Assert.Single(UsbipdService.RestoreCapturedIdentities(new[] { other }, captured)));
    }

    [Fact]
    public void SharedDeviceRegistry_FollowsTheDevice_AndSurvivesRestart()
    {
        List<string> saved = new();
        int writes = 0;
        var registry = new SharedDeviceRegistry(null, ids => { saved = ids; writes++; });
        registry.Add(@"USB\VID_1&PID_1\A");
        registry.Add(@"usb\vid_1&pid_1\a");
        Assert.Equal(1, writes);

        var reloaded = new SharedDeviceRegistry(saved, _ => { });
        Assert.True(reloaded.IsShared(@"USB\VID_1&PID_1\a"));
        Assert.False(reloaded.IsShared(@"USB\VID_2&PID_2\B"));

        registry.Remove(@"USB\VID_1&PID_1\A");
        Assert.Empty(saved);
    }

    [Fact]
    public void FindInterfaceFor_MatchesByPort_BecauseCapturedDevicesLoseTheirVidPid()
    {
        var captured = new[]
        {
            new VBoxUsbInterfaceInfo(@"\\?\usb#vid_80ee&pid_cafe#a", 1, 7),
            new VBoxUsbInterfaceInfo(@"\\?\usb#vid_80ee&pid_cafe#b", 5, 5),
            new VBoxUsbInterfaceInfo(@"\\?\usb#vid_80ee&pid_cafe#c", 1, 5)
        };
        Assert.EndsWith("#c", VBoxUsbCaptureManager.FindInterfaceFor(captured, Device(1, 5))!.Path);
        Assert.Null(VBoxUsbCaptureManager.FindInterfaceFor(captured, Device(2, 5)));
    }

    [Theory]
    [InlineData("Port_#0004.Hub_#0005", true, 5u, 4u)]
    [InlineData("Port_#0000.Hub_#0005", false, 0u, 0u)]
    [InlineData("0000.0014.0000.007.000.000.000.000.000", false, 0u, 0u)]
    [InlineData(null, false, 0u, 0u)]
    public void TryParseLocation_OnlyAcceptsPhysicalPorts(string? text, bool ok, uint hub, uint port)
    {
        Assert.Equal(ok, NativeUsbEnumerator.TryParseLocation(text, out uint h, out uint p));
        if (ok) Assert.Equal((hub, port), (h, p));
    }

    [Fact]
    public void MapSupErrorToLinuxErrno_MapsStandardCodes()
    {
        Assert.Equal(0, VBoxUsbIoctl.MapSupErrorToLinuxErrno(VBoxUsbIoctl.ErrOk));
        Assert.Equal(-32, VBoxUsbIoctl.MapSupErrorToLinuxErrno(VBoxUsbIoctl.ErrStall));
        Assert.Equal(-71, VBoxUsbIoctl.MapSupErrorToLinuxErrno(VBoxUsbIoctl.ErrCrc));
        Assert.Equal(-110, VBoxUsbIoctl.MapSupErrorToLinuxErrno(VBoxUsbIoctl.ErrNac));
        Assert.Equal(-121, VBoxUsbIoctl.MapSupErrorToLinuxErrno(VBoxUsbIoctl.ErrUnderrun));
        Assert.Equal(-75, VBoxUsbIoctl.MapSupErrorToLinuxErrno(VBoxUsbIoctl.ErrOverrun));
    }

    [Fact]
    public void VerifyBundledDriversIntegrity_AllFourSignedVBoxFilesMatch()
    {
        var report = NativeVBoxDriverInstaller.VerifyBundledDriversIntegrity(FindDriversDir());
        Assert.True(report.AllValid, string.Join("; ", report.Errors));
        Assert.Empty(report.Errors);
    }

    [Fact]
    public void BundledDriversFolder_ContainsOnlySignedVBoxDrivers_AndZeroThirdPartyBinaries()
    {
        string dir = FindDriversDir();
        foreach (string forbidden in new[] { "usbipd.exe", "usbipd-win.msi", "Usbipd.PowerShell.dll", "README.md" })
            Assert.False(File.Exists(Path.Combine(dir, forbidden)), $"Unexpected third-party file still bundled: {forbidden}");

        var report = NativeVBoxDriverInstaller.VerifyBundledDriversIntegrity(dir);
        Assert.True(report.AllValid, string.Join("; ", report.Errors));

        var advisory = DriverInstaller.EvaluateVBoxUsbDriverInf(File.ReadAllText(Path.Combine(dir, "VBoxUSB.inf")));
        Assert.False(advisory.IsAffectedByVBox722Bsod, advisory.Advisory ?? "VBoxUSB.inf is older than 7.2.14.");
    }

    [Fact]
    public void NativeUsbEnumerator_PureHelpersParseCorrectly()
    {
        Assert.Equal("1-2.4", NativeUsbEnumerator.BuildBusId(1, new uint[] { 2, 4 }));
        Assert.True(NativeUsbEnumerator.TryParseVidPidRev(@"USB\VID_046D&PID_C52B&REV_1203\ABC", out var vid, out var pid, out var rev));
        Assert.Equal((ushort)0x046D, vid);
        Assert.Equal((ushort)0xC52B, pid);
        Assert.Equal("1203", rev);
        Assert.Equal("SN12345", NativeUsbEnumerator.ExtractSerialFromInstanceId(@"USB\VID_046D&PID_C52B\SN12345"));
        Assert.Equal(string.Empty, NativeUsbEnumerator.ExtractSerialFromInstanceId(@"USB\VID_046D&PID_C52B\6&1A2B3C&0&2"));
    }

    [Fact]
    public async Task NativeUsbipTcpServer_DevlistEmptyAndMultiDevice_WorkOverFragmentedTcp()
    {
        var exported = new List<ExportedUsbDescriptor>();
        await using var serverHost = new ServerFixture(() => exported, (_, _) => Task.FromResult<IUsbDeviceTransport?>(null));

        // 0 devices
        var emptyReply = await SendDevlistFragmentedAsync(serverHost.Port);
        Assert.True(UsbipWireGuard.TryParseOpRepDevlistHeader(emptyReply, out uint st0, out uint cnt0));
        Assert.Equal(0u, st0);
        Assert.Equal(0u, cnt0);

        // 2 devices with interfaces
        exported.Add(new ExportedUsbDescriptor("/usb/1-2", "1-2", 1, 2, 3, 0x046D, 0xC52B, 0x1203, 0, 0, 0, 1, 1,
            new[] { new UsbInterfaceDescriptor(3, 1, 2), new UsbInterfaceDescriptor(3, 0, 0) }));
        exported.Add(new ExportedUsbDescriptor("/usb/2-4", "2-4", 2, 4, 3, 0x0BDA, 0x8153, 0x3000, 0, 0, 0, 1, 1,
            new[] { new UsbInterfaceDescriptor(0xFF, 0xFF, 0) }));

        var multiReply = await SendDevlistFragmentedAsync(serverHost.Port);
        Assert.True(UsbipWireGuard.TryParseOpRepDevlistHeader(multiReply, out uint st2, out uint cnt2));
        Assert.Equal(0u, st2);
        Assert.Equal(2u, cnt2);
        Assert.Equal(12 + (312 + 8) + (312 + 4), multiReply.Length);
    }

    [Fact]
    public async Task NativeUsbipTcpServer_ImportSubmitAndUnlink_WorkEndToEnd()
    {
        var device = new ExportedUsbDescriptor("/usb/1-3", "1-3", 1, 3, 3, 0x1234, 0x5678, 0x0100, 0, 0, 0, 1, 1,
            new[] { new UsbInterfaceDescriptor(3, 0, 0) });

        var fake = new FakeUsbTransport();
        await using var serverHost = new ServerFixture(() => new[] { device }, (busId, _) =>
            Task.FromResult<IUsbDeviceTransport?>(busId == "1-3" ? fake : null));

        // Missing device rejected
        using (var missingClient = new TcpClient())
        {
            await missingClient.ConnectAsync(IPAddress.Loopback, serverHost.Port);
            var s = missingClient.GetStream();
            await s.WriteAsync(BuildImportRequest("9-9"));
            var hdr = new byte[8];
            Assert.True(await UsbipWireGuard.ReadExactAsync(s, hdr));
            Assert.Equal(1u, BinaryPrimitives.ReadUInt32BigEndian(hdr.AsSpan(4, 4)));
        }

        using var client = new TcpClient { NoDelay = true };
        await client.ConnectAsync(IPAddress.Loopback, serverHost.Port);
        using var stream = client.GetStream();

        await WriteChunkedAsync(stream, BuildImportRequest("1-3"), 3);
        var repHdr = new byte[8];
        Assert.True(await UsbipWireGuard.ReadExactAsync(stream, repHdr));
        Assert.Equal(0u, BinaryPrimitives.ReadUInt32BigEndian(repHdr.AsSpan(4, 4)));
        var repDev = new byte[312];
        Assert.True(await UsbipWireGuard.ReadExactAsync(stream, repDev));

        // Busy rejection while already imported
        using (var busyClient = new TcpClient())
        {
            await busyClient.ConnectAsync(IPAddress.Loopback, serverHost.Port);
            var bs = busyClient.GetStream();
            await bs.WriteAsync(BuildImportRequest("1-3"));
            var bh = new byte[8];
            Assert.True(await UsbipWireGuard.ReadExactAsync(bs, bh));
            Assert.Equal(1u, BinaryPrimitives.ReadUInt32BigEndian(bh.AsSpan(4, 4)));
        }

        // Control IN CMD_SUBMIT
        var submitIn = new byte[48];
        BinaryPrimitives.WriteUInt32BigEndian(submitIn.AsSpan(0, 4), NativeUsbipTcpServer.CmdSubmit);
        BinaryPrimitives.WriteUInt32BigEndian(submitIn.AsSpan(4, 4), 1u);
        BinaryPrimitives.WriteUInt32BigEndian(submitIn.AsSpan(12, 4), 1u); // IN
        BinaryPrimitives.WriteUInt32BigEndian(submitIn.AsSpan(24, 4), 4u);
        await stream.WriteAsync(submitIn);
        var retIn = new byte[48];
        Assert.True(await UsbipWireGuard.ReadExactAsync(stream, retIn));
        Assert.Equal(NativeUsbipTcpServer.RetSubmit, BinaryPrimitives.ReadUInt32BigEndian(retIn.AsSpan(0, 4)));
        Assert.Equal(4u, BinaryPrimitives.ReadUInt32BigEndian(retIn.AsSpan(24, 4)));
        var inPayload = new byte[4];
        Assert.True(await UsbipWireGuard.ReadExactAsync(stream, inPayload));
        Assert.Equal(new byte[] { 0xDE, 0xAD, 0xBE, 0xEF }, inPayload);

        // Bulk OUT + ZLP
        var submitOut = new byte[48];
        BinaryPrimitives.WriteUInt32BigEndian(submitOut.AsSpan(0, 4), NativeUsbipTcpServer.CmdSubmit);
        BinaryPrimitives.WriteUInt32BigEndian(submitOut.AsSpan(4, 4), 2u);
        BinaryPrimitives.WriteUInt32BigEndian(submitOut.AsSpan(12, 4), 0u); // OUT
        BinaryPrimitives.WriteUInt32BigEndian(submitOut.AsSpan(16, 4), 1u); // EP1
        BinaryPrimitives.WriteUInt32BigEndian(submitOut.AsSpan(24, 4), 0u); // ZLP
        await stream.WriteAsync(submitOut);
        var retOut = new byte[48];
        Assert.True(await UsbipWireGuard.ReadExactAsync(stream, retOut));
        Assert.Equal(0u, BinaryPrimitives.ReadUInt32BigEndian(retOut.AsSpan(24, 4)));

        // Slow URB + CMD_UNLINK
        fake.DelayNext = true;
        var slowSubmit = new byte[48];
        BinaryPrimitives.WriteUInt32BigEndian(slowSubmit.AsSpan(0, 4), NativeUsbipTcpServer.CmdSubmit);
        BinaryPrimitives.WriteUInt32BigEndian(slowSubmit.AsSpan(4, 4), 99u);
        BinaryPrimitives.WriteUInt32BigEndian(slowSubmit.AsSpan(12, 4), 1u);
        BinaryPrimitives.WriteUInt32BigEndian(slowSubmit.AsSpan(16, 4), 2u);
        BinaryPrimitives.WriteUInt32BigEndian(slowSubmit.AsSpan(24, 4), 8u);
        await stream.WriteAsync(slowSubmit);
        await fake.SlowStarted.Task.WaitAsync(TimeSpan.FromSeconds(3));

        var unlink = new byte[48];
        BinaryPrimitives.WriteUInt32BigEndian(unlink.AsSpan(0, 4), NativeUsbipTcpServer.CmdUnlink);
        BinaryPrimitives.WriteUInt32BigEndian(unlink.AsSpan(4, 4), 100u);
        BinaryPrimitives.WriteUInt32BigEndian(unlink.AsSpan(20, 4), 99u);
        await stream.WriteAsync(unlink);

        var unlinkReply = new byte[48];
        Assert.True(await UsbipWireGuard.ReadExactAsync(stream, unlinkReply));
        Assert.Equal(NativeUsbipTcpServer.RetUnlink, BinaryPrimitives.ReadUInt32BigEndian(unlinkReply.AsSpan(0, 4)));
        Assert.Equal(-104, BinaryPrimitives.ReadInt32BigEndian(unlinkReply.AsSpan(20, 4)));
        Assert.True(await fake.SlowCancelled.Task.WaitAsync(TimeSpan.FromSeconds(2)));
    }

    [Fact]
    public void ValidateIsoPackets_RejectsMalformedAndAcceptsValidDescriptors()
    {
        Assert.True(NativeUsbipTcpServer.ValidateIsoPackets(
            new[] { new UsbIsoPacketDescriptor(0, 192), new UsbIsoPacketDescriptor(192, 192) }, 384));
        Assert.False(NativeUsbipTcpServer.ValidateIsoPackets(Array.Empty<UsbIsoPacketDescriptor>(), 384));
        Assert.False(NativeUsbipTcpServer.ValidateIsoPackets(
            new[] { new UsbIsoPacketDescriptor(300, 192) }, 384)); // out of bounds
        Assert.False(NativeUsbipTcpServer.ValidateIsoPackets(
            new[] { new UsbIsoPacketDescriptor(192, 64), new UsbIsoPacketDescriptor(64, 64) }, 384)); // non-monotonic
        Assert.False(NativeUsbipTcpServer.ValidateIsoPackets(
            new[] { new UsbIsoPacketDescriptor(0, 70000) }, 100000)); // > ushort.MaxValue
    }

    [Fact]
    public async Task NativeUsbipTcpServer_InvalidIsoAndDuplicateSeqAndException_ReturnErrors()
    {
        var desc = new ExportedUsbDescriptor(
            Path: "/usb/1-2", BusId: "1-2", BusNum: 1, DevNum: 2, Speed: 3,
            VendorId: 0x046D, ProductId: 0xC52B, BcdDevice: 0x0100,
            DeviceClass: 0, DeviceSubClass: 0, DeviceProtocol: 0,
            ConfigurationValue: 1, NumConfigurations: 1,
            Interfaces: new[] { new UsbInterfaceDescriptor(3, 1, 2) });

        var fake = new FakeUsbTransport { ThrowNext = true };
        await using var server = new ServerFixture(() => new[] { desc }, (_, _) => Task.FromResult<IUsbDeviceTransport?>(fake));

        using var tcp = new TcpClient();
        await tcp.ConnectAsync(IPAddress.Loopback, server.Port);
        using var stream = tcp.GetStream();

        await stream.WriteAsync(BuildImportRequest("1-2"));
        var importReply = new byte[8 + NativeUsbipTcpServer.ExportedDeviceRecordSize];
        Assert.True(await UsbipWireGuard.ReadExactAsync(stream, importReply));
        Assert.Equal(0u, BinaryPrimitives.ReadUInt32BigEndian(importReply.AsSpan(4, 4)));

        // Transport exception must still return RET_SUBMIT (-32), not hang
        var submitThrow = new byte[48];
        BinaryPrimitives.WriteUInt32BigEndian(submitThrow.AsSpan(0, 4), NativeUsbipTcpServer.CmdSubmit);
        BinaryPrimitives.WriteUInt32BigEndian(submitThrow.AsSpan(4, 4), 11u);
        BinaryPrimitives.WriteUInt32BigEndian(submitThrow.AsSpan(12, 4), 1u);
        BinaryPrimitives.WriteUInt32BigEndian(submitThrow.AsSpan(24, 4), 4u);
        await stream.WriteAsync(submitThrow);
        var retThrow = new byte[48];
        Assert.True(await UsbipWireGuard.ReadExactAsync(stream, retThrow));
        Assert.Equal(NativeUsbipTcpServer.ErrPipe, BinaryPrimitives.ReadInt32BigEndian(retThrow.AsSpan(20, 4)));

        // Invalid ISO packet descriptor (offset + length > transfer_buffer_length) -> -22
        var submitIso = new byte[48 + 16];
        BinaryPrimitives.WriteUInt32BigEndian(submitIso.AsSpan(0, 4), NativeUsbipTcpServer.CmdSubmit);
        BinaryPrimitives.WriteUInt32BigEndian(submitIso.AsSpan(4, 4), 12u);
        BinaryPrimitives.WriteUInt32BigEndian(submitIso.AsSpan(12, 4), 1u);
        BinaryPrimitives.WriteUInt32BigEndian(submitIso.AsSpan(16, 4), 3u);
        BinaryPrimitives.WriteUInt32BigEndian(submitIso.AsSpan(24, 4), 100u);
        BinaryPrimitives.WriteInt32BigEndian(submitIso.AsSpan(32, 4), 1); // number_of_packets (offset 32)
        BinaryPrimitives.WriteUInt32BigEndian(submitIso.AsSpan(48, 4), 80u);
        BinaryPrimitives.WriteUInt32BigEndian(submitIso.AsSpan(52, 4), 40u); // 80+40 > 100
        await stream.WriteAsync(submitIso);
        var retIso = new byte[48];
        Assert.True(await UsbipWireGuard.ReadExactAsync(stream, retIso));
        Assert.Equal(NativeUsbipTcpServer.ErrInvalid, BinaryPrimitives.ReadInt32BigEndian(retIso.AsSpan(20, 4)));

        // Duplicate seqNum while first URB is in-flight -> -22
        fake.DelayNext = true;
        var dup1 = new byte[48];
        BinaryPrimitives.WriteUInt32BigEndian(dup1.AsSpan(0, 4), NativeUsbipTcpServer.CmdSubmit);
        BinaryPrimitives.WriteUInt32BigEndian(dup1.AsSpan(4, 4), 55u);
        BinaryPrimitives.WriteUInt32BigEndian(dup1.AsSpan(12, 4), 1u);
        BinaryPrimitives.WriteUInt32BigEndian(dup1.AsSpan(16, 4), 2u);
        BinaryPrimitives.WriteUInt32BigEndian(dup1.AsSpan(24, 4), 4u);
        await stream.WriteAsync(dup1);
        await fake.SlowStarted.Task.WaitAsync(TimeSpan.FromSeconds(3));
        await stream.WriteAsync(dup1);
        var retDup = new byte[48];
        Assert.True(await UsbipWireGuard.ReadExactAsync(stream, retDup));
        Assert.Equal(NativeUsbipTcpServer.ErrInvalid, BinaryPrimitives.ReadInt32BigEndian(retDup.AsSpan(20, 4)));
    }

    [Fact]
    public async Task NativeUsbipTcpServer_UnresponsiveTransportOnDisconnect_ReleasesBusIdWithinBoundedTeardown()
    {
        var desc = new ExportedUsbDescriptor(
            Path: "/usb/1-9", BusId: "1-9", BusNum: 1, DevNum: 9, Speed: 3,
            VendorId: 0x046D, ProductId: 0xC52B, BcdDevice: 0x0100,
            DeviceClass: 0, DeviceSubClass: 0, DeviceProtocol: 0,
            ConfigurationValue: 1, NumConfigurations: 1,
            Interfaces: new[] { new UsbInterfaceDescriptor(3, 1, 2) });

        var stuck = new UnresponsiveUsbTransport();
        var second = new FakeUsbTransport();
        int openCount = 0;
        await using var server = new ServerFixture(
            () => new[] { desc },
            (_, _) => Task.FromResult<IUsbDeviceTransport?>(Interlocked.Increment(ref openCount) == 1 ? stuck : second));

        using (var tcp1 = new TcpClient())
        {
            await tcp1.ConnectAsync(IPAddress.Loopback, server.Port);
            var s1 = tcp1.GetStream();
            await s1.WriteAsync(BuildImportRequest("1-9"));
            var imp1 = new byte[8 + NativeUsbipTcpServer.ExportedDeviceRecordSize];
            Assert.True(await UsbipWireGuard.ReadExactAsync(s1, imp1));
            Assert.Equal(0u, BinaryPrimitives.ReadUInt32BigEndian(imp1.AsSpan(4, 4)));

            var submit = new byte[48];
            BinaryPrimitives.WriteUInt32BigEndian(submit.AsSpan(0, 4), NativeUsbipTcpServer.CmdSubmit);
            BinaryPrimitives.WriteUInt32BigEndian(submit.AsSpan(4, 4), 1u);
            BinaryPrimitives.WriteUInt32BigEndian(submit.AsSpan(12, 4), 1u);
            BinaryPrimitives.WriteUInt32BigEndian(submit.AsSpan(16, 4), 2u);
            BinaryPrimitives.WriteUInt32BigEndian(submit.AsSpan(24, 4), 4u);
            await s1.WriteAsync(submit);
            await stuck.Started.Task.WaitAsync(TimeSpan.FromSeconds(3));
        } // abrupt disconnect while URB ignores cancellation

        // Poll up to 6s for bounded teardown to release the BusId lock
        bool reimported = false;
        var deadline = DateTime.UtcNow.AddSeconds(6);
        while (DateTime.UtcNow < deadline && !reimported)
        {
            using var tcp2 = new TcpClient();
            await tcp2.ConnectAsync(IPAddress.Loopback, server.Port);
            var s2 = tcp2.GetStream();
            await s2.WriteAsync(BuildImportRequest("1-9"));
            var hdr2 = new byte[8];
            if (await UsbipWireGuard.ReadExactAsync(s2, hdr2) &&
                BinaryPrimitives.ReadUInt32BigEndian(hdr2.AsSpan(4, 4)) == 0u)
            {
                reimported = true;
                break;
            }
            await Task.Delay(250);
        }
        Assert.True(reimported);
        stuck.Release();
    }

    private sealed class UnresponsiveUsbTransport : IUsbDeviceTransport
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource<UsbUrbResult> _never = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<UsbUrbResult> SubmitUrbAsync(UsbUrbRequest request, CancellationToken ct)
        {
            Started.TrySetResult();
            return _never.Task;
        }

        public void Release() => _never.TrySetResult(new UsbUrbResult { Status = -104 });
        public Task<bool> CancelEndpointAsync(byte endpointAddress, CancellationToken ct) => Task.FromResult(false);
        public Task<bool> SetConfigurationAsync(byte configurationValue, CancellationToken ct) => Task.FromResult(true);
        public Task<bool> SelectInterfaceAsync(byte interfaceNumber, byte alternateSetting, CancellationToken ct) => Task.FromResult(true);
        public Task<bool> ClearEndpointHaltAsync(byte endpointAddress, CancellationToken ct) => Task.FromResult(true);
        public Task<bool> ResetDeviceAsync(CancellationToken ct) => Task.FromResult(true);
        public void Dispose() { }
    }

    [Fact]
    public async Task NativeUsbipTcpServer_AuthorizeClient_DeniesUnauthorizedImport()
    {
        var desc = new ExportedUsbDescriptor(
            Path: "/usb/1-2", BusId: "1-2", BusNum: 1, DevNum: 2, Speed: 3,
            VendorId: 0x046D, ProductId: 0xC52B, BcdDevice: 0x0100,
            DeviceClass: 0, DeviceSubClass: 0, DeviceProtocol: 0,
            ConfigurationValue: 1, NumConfigurations: 1,
            Interfaces: new[] { new UsbInterfaceDescriptor(3, 1, 2) });

        using var server = new NativeUsbipTcpServer(
            () => new[] { desc },
            (_, _) => Task.FromResult<IUsbDeviceTransport?>(new FakeUsbTransport()),
            authorizeClient: (_, busId) => busId == null);
        server.Start(IPAddress.Loopback, 0);
        try
        {
            using var tcp = new TcpClient();
            await tcp.ConnectAsync(IPAddress.Loopback, server.BoundPort);
            using var stream = tcp.GetStream();
            await stream.WriteAsync(BuildImportRequest("1-2"));
            var reply = new byte[8];
            Assert.True(await UsbipWireGuard.ReadExactAsync(stream, reply));
            Assert.Equal(1u, BinaryPrimitives.ReadUInt32BigEndian(reply.AsSpan(4, 4)));
        }
        finally
        {
            await server.StopAsync();
        }
    }

    [Fact]
    public async Task NativeUsbipTcpServer_DisconnectDuringImportReply_StillNotifiesDetachedAndDisposesTransport()
    {
        var desc = new ExportedUsbDescriptor(
            Path: "/usb/1-4", BusId: "1-4", BusNum: 1, DevNum: 4, Speed: 3,
            VendorId: 0x046D, ProductId: 0xC52B, BcdDevice: 0x0100,
            DeviceClass: 0, DeviceSubClass: 0, DeviceProtocol: 0,
            ConfigurationValue: 1, NumConfigurations: 1,
            Interfaces: new[] { new UsbInterfaceDescriptor(3, 1, 2) });

        var openStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var allowOpenFinish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var detached = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var transport = new UnresponsiveUsbTransport();

        using var server = new NativeUsbipTcpServer(
            () => new[] { desc },
            async (_, _) =>
            {
                openStarted.TrySetResult();
                await allowOpenFinish.Task;
                return transport;
            },
            onDeviceAttachmentChanged: (_, ip) =>
            {
                if (ip == null) detached.TrySetResult(ip);
            });
        server.Start(IPAddress.Loopback, 0);
        try
        {
            using (var tcp = new TcpClient())
            {
                await tcp.ConnectAsync(IPAddress.Loopback, server.BoundPort);
                var stream = tcp.GetStream();
                await stream.WriteAsync(BuildImportRequest("1-4"));
                await openStarted.Task.WaitAsync(TimeSpan.FromSeconds(3));
            } // close socket before server sends OP_REP_IMPORT

            allowOpenFinish.TrySetResult();
            await detached.Task.WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally
        {
            await server.StopAsync();
        }
    }

    private static byte[] BuildImportRequest(string busId)
    {
        var req = new byte[40];
        BinaryPrimitives.WriteUInt16BigEndian(req.AsSpan(0, 2), UsbipWireGuard.ProtocolVersion);
        BinaryPrimitives.WriteUInt16BigEndian(req.AsSpan(2, 2), NativeUsbipTcpServer.OpReqImport);
        Encoding.ASCII.GetBytes(busId).CopyTo(req, 8);
        return req;
    }

    private static async Task<byte[]> SendDevlistFragmentedAsync(int port)
    {
        using var tcp = new TcpClient();
        await tcp.ConnectAsync(IPAddress.Loopback, port);
        using var stream = tcp.GetStream();
        await WriteChunkedAsync(stream, new byte[] { 0x01, 0x11, 0x80, 0x05, 0, 0, 0, 0 }, 3);
        using var ms = new MemoryStream();
        await stream.CopyToAsync(ms);
        return ms.ToArray();
    }

    private static async Task WriteChunkedAsync(Stream stream, byte[] data, int chunkSize)
    {
        for (int off = 0; off < data.Length; off += chunkSize)
        {
            int n = Math.Min(chunkSize, data.Length - off);
            await stream.WriteAsync(data.AsMemory(off, n));
            await stream.FlushAsync();
        }
    }

    private sealed class ServerFixture : IAsyncDisposable
    {
        private readonly NativeUsbipTcpServer _server;
        public int Port => _server.BoundPort;

        public ServerFixture(
            Func<IReadOnlyList<ExportedUsbDescriptor>> listExported,
            Func<string, CancellationToken, Task<IUsbDeviceTransport?>> openTransport)
        {
            _server = new NativeUsbipTcpServer(listExported, openTransport);
            _server.Start(IPAddress.Loopback, 0);
        }

        public async ValueTask DisposeAsync()
        {
            await _server.StopAsync();
            _server.Dispose();
        }
    }

    private sealed class FakeUsbTransport : IUsbDeviceTransport
    {
        public bool DelayNext { get; set; }
        public bool ThrowNext { get; set; }
        public bool CancelCalled { get; private set; }
        public TaskCompletionSource SlowStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<bool> SlowCancelled { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<UsbUrbResult> SubmitUrbAsync(UsbUrbRequest request, CancellationToken ct)
        {
            if (ThrowNext)
            {
                ThrowNext = false;
                throw new InvalidOperationException("Simulated transport failure");
            }
            if (DelayNext)
            {
                DelayNext = false;
                SlowStarted.TrySetResult();
                try { await Task.Delay(Timeout.Infinite, ct); }
                catch (OperationCanceledException)
                {
                    SlowCancelled.TrySetResult(true);
                    return new UsbUrbResult { Status = -104 };
                }
            }

            if (request.IsIn)
                return new UsbUrbResult { Status = 0, ActualLength = 4, InData = new byte[] { 0xDE, 0xAD, 0xBE, 0xEF } };
            return new UsbUrbResult { Status = 0, ActualLength = request.TransferBufferLength };
        }

        public Task<bool> CancelEndpointAsync(byte endpointAddress, CancellationToken ct)
        {
            CancelCalled = true;
            return Task.FromResult(true);
        }

        public Task<bool> SetConfigurationAsync(byte configurationValue, CancellationToken ct) => Task.FromResult(true);
        public Task<bool> SelectInterfaceAsync(byte interfaceNumber, byte alternateSetting, CancellationToken ct) => Task.FromResult(true);
        public Task<bool> ClearEndpointHaltAsync(byte endpointAddress, CancellationToken ct) => Task.FromResult(true);
        public Task<bool> ResetDeviceAsync(CancellationToken ct) => Task.FromResult(true);
        public void Dispose() { }
    }

    [Fact]
    public void VBoxUsbIoctl_MapWin32ErrorToLinuxErrno_MapsInvalidDeviceStateToEnodev()
    {
        Assert.Equal(-19, VBoxUsbIoctl.MapWin32ErrorToLinuxErrno(22));   // ERROR_BAD_COMMAND / STATUS_INVALID_DEVICE_STATE
        Assert.Equal(-19, VBoxUsbIoctl.MapWin32ErrorToLinuxErrno(433));  // ERROR_NO_SUCH_DEVICE
        Assert.Equal(-19, VBoxUsbIoctl.MapWin32ErrorToLinuxErrno(1167)); // ERROR_DEVICE_NOT_CONNECTED
        Assert.Equal(-104, VBoxUsbIoctl.MapWin32ErrorToLinuxErrno(995)); // ERROR_OPERATION_ABORTED
        Assert.Equal(-71, VBoxUsbIoctl.MapWin32ErrorToLinuxErrno(31));   // ERROR_GEN_FAILURE -> -EPROTO
    }

    [Theory]
    [InlineData(5u, @"PCI\VEN_1912&DEV_0014&SUBSYS_00000000&REV_03\4&388E5746&0&00E3", true)]
    [InlineData(5u, @"PCI\VEN_1912&DEV_0015\4&1111&0&00", true)]
    [InlineData(5u, @"PCI\VEN_1B6F&DEV_7023\4&1111&0&00", true)]
    [InlineData(3u, @"PCI\VEN_1912&DEV_0014\4&1111&0&00", false)]
    [InlineData(2u, @"PCI\VEN_1912&DEV_0014\4&1111&0&00", false)]
    [InlineData(1u, @"PCI\VEN_1912&DEV_0014\4&1111&0&00", false)]
    [InlineData(5u, @"PCI\VEN_8086&DEV_7AE0&SUBSYS_86941043&REV_11\3&11583659&0&A0", false)]
    [InlineData(5u, @"PCI\VEN_1022&DEV_149C\4&1111&0&00", false)]
    [InlineData(5u, null, false)]
    public void SuperSpeedKeepAlive_Gating_OnlyActivatesOnSuperSpeedLpmErrataControllers(
        uint linuxSpeed, string? controllerId, bool expected)
    {
        Assert.Equal(expected, VBoxUsbCaptureManager.ShouldEnableSuperSpeedIdleKeepAlive(linuxSpeed, controllerId));
    }

    [Fact]
    public async Task SuperSpeedIdleKeepAliveTransport_SendsGetStatusOnlyAfterSetConfigAndIdle()
    {
        var fake = new RecordingTransport();
        using var wrapper = new SuperSpeedIdleKeepAliveTransport(fake, idleThresholdMs: 25, pollIntervalMs: 10);

        await Task.Delay(80);
        Assert.Equal(0, fake.KeepAliveCount);

        var setCfg1 = new UsbUrbRequest
        {
            SeqNum = 1,
            TransferType = UsbTransferType.Control,
            EndpointAddress = 0x00,
            IsIn = false,
            SetupPacket = new byte[] { 0x00, 0x09, 0x01, 0x00, 0x00, 0x00, 0x00, 0x00 }
        };
        Assert.Equal(0, (await wrapper.SubmitUrbAsync(setCfg1, CancellationToken.None)).Status);

        await Task.Delay(120);
        Assert.True(fake.KeepAliveCount >= 1, $"Expected >=1 synthetic GET_STATUS keep-alive, got {fake.KeepAliveCount}.");

        var setCfg0 = new UsbUrbRequest
        {
            SeqNum = 2,
            TransferType = UsbTransferType.Control,
            EndpointAddress = 0x00,
            IsIn = false,
            SetupPacket = new byte[] { 0x00, 0x09, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00 }
        };
        Assert.Equal(0, (await wrapper.SubmitUrbAsync(setCfg0, CancellationToken.None)).Status);
        int countAfterDeconfig = fake.KeepAliveCount;

        await Task.Delay(80);
        Assert.Equal(countAfterDeconfig, fake.KeepAliveCount);
    }

    [Fact]
    public async Task SuperSpeedIdleKeepAliveTransport_StopsOnEnodev()
    {
        var fake = new RecordingTransport { KeepAliveStatus = -19 };
        using var wrapper = new SuperSpeedIdleKeepAliveTransport(fake, idleThresholdMs: 20, pollIntervalMs: 10);

        var setCfg1 = new UsbUrbRequest
        {
            SeqNum = 1,
            TransferType = UsbTransferType.Control,
            EndpointAddress = 0x00,
            IsIn = false,
            SetupPacket = new byte[] { 0x00, 0x09, 0x01, 0x00, 0x00, 0x00, 0x00, 0x00 }
        };
        await wrapper.SubmitUrbAsync(setCfg1, CancellationToken.None);

        await Task.Delay(100);
        int countAfterFirstEnodev = fake.KeepAliveCount;
        Assert.InRange(countAfterFirstEnodev, 1, 2);

        await Task.Delay(80);
        Assert.Equal(countAfterFirstEnodev, fake.KeepAliveCount);
    }

    private sealed class RecordingTransport : IUsbDeviceTransport
    {
        private int _keepAliveCount;
        public int KeepAliveCount => Volatile.Read(ref _keepAliveCount);
        public int KeepAliveStatus { get; set; }

        public Task<UsbUrbResult> SubmitUrbAsync(UsbUrbRequest request, CancellationToken ct)
        {
            if (request.SeqNum == 0 &&
                request.EndpointAddress == 0x80 &&
                request.TransferBufferLength == 2 &&
                request.SetupPacket is { Length: 8 } s &&
                s[0] == 0x80 && s[1] == 0x00)
            {
                Interlocked.Increment(ref _keepAliveCount);
                return Task.FromResult(new UsbUrbResult
                {
                    Status = KeepAliveStatus,
                    ActualLength = KeepAliveStatus == 0 ? 2u : 0u,
                    InData = KeepAliveStatus == 0 ? new byte[] { 0x08, 0x00 } : null
                });
            }

            return Task.FromResult(new UsbUrbResult { Status = 0, ActualLength = request.TransferBufferLength });
        }

        public Task<bool> CancelEndpointAsync(byte endpointAddress, CancellationToken ct) => Task.FromResult(true);
        public Task<bool> SetConfigurationAsync(byte configurationValue, CancellationToken ct) => Task.FromResult(true);
        public Task<bool> SelectInterfaceAsync(byte interfaceNumber, byte alternateSetting, CancellationToken ct) => Task.FromResult(true);
        public Task<bool> ClearEndpointHaltAsync(byte endpointAddress, CancellationToken ct) => Task.FromResult(true);
        public Task<bool> ResetDeviceAsync(CancellationToken ct) => Task.FromResult(true);
        public void Dispose() { }
    }

    [Theory]
    [InlineData(false, false, false, true, false, false, false, true)]   // fresh missing
    [InlineData(true, true, false, true, true, true, true, true)]         // legacy usbipd present
    [InlineData(false, true, false, true, true, true, true, false)]       // up-to-date
    [InlineData(false, true, false, true, false, true, true, true)]       // outdated VBoxUSBMon.sys
    [InlineData(false, true, false, true, true, true, false, true)]       // outdated VBoxUSB.sys
    [InlineData(false, true, false, true, true, false, false, false)]     // VBoxUSB.sys absent right after fresh install
    [InlineData(false, true, true, true, false, false, false, false)]     // foreign VirtualBox never touched
    [InlineData(false, false, false, false, false, false, false, false)]  // missing bundled files
    public void NativeVBoxDriverInstaller_EvaluateNeedsDriverUpdate_CoversAllCases(
        bool legacyPresent,
        bool serviceInstalled,
        bool isForeign,
        bool bundledPresent,
        bool monMatches,
        bool usbExists,
        bool usbMatches,
        bool expected)
    {
        Assert.Equal(expected, NativeVBoxDriverInstaller.EvaluateNeedsDriverUpdate(
            legacyPresent, serviceInstalled, isForeign, bundledPresent, monMatches, usbExists, usbMatches));
    }
}
