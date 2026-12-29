// USBAnywhere Server - Native Win32 IOCTL client for signed VBoxUSBMon.sys & VBoxUSB.sys
// Copyright (c) 2025-2026 oscarlosu-lab - https://github.com/oscarlosu-lab/USBAnywhere-Server
// Licensed under GPL v3

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

namespace USBAnywhere.Server.Services;

public enum UsbTransferType
{
    Control = 0,
    Isochronous = 1,
    Bulk = 2,
    Interrupt = 3
}

public sealed record UsbIsoPacketDescriptor(
    uint Offset,
    uint Length,
    uint ActualLength = 0,
    int Status = 0);

public sealed class UsbUrbRequest
{
    public uint SeqNum { get; init; }
    public UsbTransferType TransferType { get; init; }
    public byte EndpointAddress { get; init; }
    public bool IsIn { get; init; }
    public uint TransferFlags { get; init; }
    public uint TransferBufferLength { get; init; }
    public byte[]? SetupPacket { get; init; }
    public byte[]? OutData { get; init; }
    public UsbIsoPacketDescriptor[]? IsoPackets { get; init; }
    public uint StartFrame { get; init; }
    public ushort MaxPacketSize { get; init; }
}

public sealed class UsbUrbResult
{
    public int Status { get; init; }
    public uint ActualLength { get; init; }
    public uint ErrorCount { get; init; }
    public uint StartFrame { get; init; }
    public byte[]? InData { get; init; }
    public UsbIsoPacketDescriptor[]? IsoPackets { get; init; }
}

public interface IUsbDeviceTransport : IDisposable
{
    /// <summary>Must start the transfer before returning: callers rely on call order being submission order.</summary>
    Task<UsbUrbResult> SubmitUrbAsync(UsbUrbRequest request, CancellationToken ct);
    Task<bool> CancelEndpointAsync(byte endpointAddress, CancellationToken ct);
    Task<bool> SetConfigurationAsync(byte configurationValue, CancellationToken ct);
    Task<bool> SelectInterfaceAsync(byte interfaceNumber, byte alternateSetting, CancellationToken ct);
    Task<bool> ClearEndpointHaltAsync(byte endpointAddress, CancellationToken ct);
    Task<bool> ResetDeviceAsync(CancellationToken ct);
}

public sealed record VBoxUsbVersion(uint Major, uint Minor);

public sealed record VBoxUsbProbeResult(
    bool Reachable,
    VBoxUsbVersion? Version,
    int Win32Error,
    string? ErrorMessage);

public static class VBoxUsbIoctl
{
    public static readonly Guid VBoxUsbDeviceInterfaceGuid = new("00873FDF-CAFE-80EE-AA5E-00C04FB1720B");
    public const string VBoxUsbMonDevicePath = @"\\.\VBoxUSBMon";
    public const string VBoxUsbMonServiceName = "VBoxUSBMon";
    public const uint VBoxUsbMonMajorVersion = 5u;
    public const uint VBoxUsbDrvMajorVersion = 5u;
    public const uint UsbFilterMagic = 0x19670408u;

    // CTL_CODE(FILE_DEVICE_UNKNOWN=0x22, fn, METHOD_BUFFERED=0, FILE_WRITE_ACCESS=2)
    private static uint CtlCode(uint function) => 0x00228000u | (function << 2);

    // VBoxUSBMon (filter monitor driver) IOCTLs
    public static readonly uint SupUsbFltGetNumDevices = CtlCode(0x602);
    public static readonly uint SupUsbFltGetVersion = CtlCode(0x610);
    public static readonly uint SupUsbFltAddFilter = CtlCode(0x611);
    public static readonly uint SupUsbFltRemoveFilter = CtlCode(0x612);
    public static readonly uint SupUsbFltRunFilters = CtlCode(0x615);
    public static readonly uint SupUsbFltGetDevice = CtlCode(0x617);

    // VBoxUSB (device proxy driver) IOCTLs
    public static readonly uint SupUsbGetDevice = CtlCode(0x603);
    public static readonly uint SupUsbSendUrb = CtlCode(0x607);
    public static readonly uint SupUsbReset = CtlCode(0x608);
    public static readonly uint SupUsbSelectInterface = CtlCode(0x609);
    public static readonly uint SupUsbSetConfig = CtlCode(0x60A);
    public static readonly uint SupUsbClaimDevice = CtlCode(0x60B);
    public static readonly uint SupUsbReleaseDevice = CtlCode(0x60C);
    public static readonly uint SupUsbIsOperational = CtlCode(0x60D);
    public static readonly uint SupUsbClearEndpoint = CtlCode(0x60E);
    public static readonly uint SupUsbGetVersion = CtlCode(0x60F);
    public static readonly uint SupUsbAbortEndpoint = CtlCode(0x610);

    // USBFILTER constants
    public const int UsbFilterTypeOneShotCapture = 2;
    public const int UsbFilterTypeCapture = 4;
    public const ushort UsbFilterMatchIgnore = 1;
    public const ushort UsbFilterMatchNumExact = 3;
    public const ushort UsbFilterMatchStrExact = 7;
    public const int UsbFilterIdxVendorId = 0;
    public const int UsbFilterIdxProductId = 1;
    public const int UsbFilterIdxDeviceRev = 2;
    public const int UsbFilterIdxDeviceClass = 3;
    public const int UsbFilterIdxDeviceSubClass = 4;
    public const int UsbFilterIdxDeviceProtocol = 5;
    public const int UsbFilterIdxBus = 6;
    public const int UsbFilterIdxPort = 7;
    public const int UsbFilterIdxSerialNumberStr = 10;
    public const int UsbFilterFieldCount = 11;
    public const int UsbFilterStrTabSize = 256;

    // USBSUP_TRANSFER_TYPE
    public const int XferTypeCtrl = 0;
    public const int XferTypeIsoc = 1;
    public const int XferTypeBulk = 2;
    public const int XferTypeIntr = 3;
    public const int XferTypeMsg = 4;

    // USBSUP_DIRECTION
    public const int DirSetup = 0;
    public const int DirIn = 1;
    public const int DirOut = 2;

    // USBSUP_XFER_FLAG
    public const int FlagNone = 0;
    public const int FlagShortOk = 1;

    // USBSUP_ERROR
    public const int ErrOk = 0;
    public const int ErrStall = 1;
    public const int ErrDnr = 2;
    public const int ErrCrc = 3;
    public const int ErrNac = 4;
    public const int ErrUnderrun = 5;
    public const int ErrOverrun = 6;

    public const int MaxIsoPacketsPerUrb = 8;

    public static int MapSupErrorToLinuxErrno(int supError) => supError switch
    {
        ErrOk => 0,
        ErrStall => -32,     // -EPIPE
        ErrDnr => -71,       // -EPROTO
        ErrCrc => -71,       // -EPROTO
        ErrNac => -110,      // -ETIMEDOUT
        ErrUnderrun => -121, // -EREMOTEIO
        ErrOverrun => -75,   // -EOVERFLOW
        _ => -71
    };

    /// <summary>Maps a Win32 error from SEND_URB to a Linux errno: cancelled, removed/invalid state, or protocol error.</summary>
    public static int MapWin32ErrorToLinuxErrno(int error) => error switch
    {
        995 => -104,                  // ERROR_OPERATION_ABORTED -> -ECONNRESET
        433 or 1167 or 22 => -19,     // ERROR_NO_SUCH_DEVICE / ERROR_DEVICE_NOT_CONNECTED / ERROR_BAD_COMMAND (STATUS_INVALID_DEVICE_STATE) -> -ENODEV
        _ => -71                      // -EPROTO
    };

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    public struct USBSUP_VERSION
    {
        public uint Major;
        public uint Minor;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    public struct USBSUP_GETNUMDEV
    {
        public uint DeviceCount;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    public struct USBFILTERFIELD
    {
        public ushort Match;
        public ushort Value;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    public struct USBFILTER
    {
        public uint Magic;
        public int FilterType;
        public USBFILTERFIELD Field0;
        public USBFILTERFIELD Field1;
        public USBFILTERFIELD Field2;
        public USBFILTERFIELD Field3;
        public USBFILTERFIELD Field4;
        public USBFILTERFIELD Field5;
        public USBFILTERFIELD Field6;
        public USBFILTERFIELD Field7;
        public USBFILTERFIELD Field8;
        public USBFILTERFIELD Field9;
        public USBFILTERFIELD Field10;
        public uint OffCurEnd;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = UsbFilterStrTabSize)]
        public byte[] StrTab;

        public static USBFILTER CreateEmpty(int filterType) => new()
        {
            Magic = UsbFilterMagic,
            FilterType = filterType,
            Field0 = new USBFILTERFIELD { Match = UsbFilterMatchIgnore },
            Field1 = new USBFILTERFIELD { Match = UsbFilterMatchIgnore },
            Field2 = new USBFILTERFIELD { Match = UsbFilterMatchIgnore },
            Field3 = new USBFILTERFIELD { Match = UsbFilterMatchIgnore },
            Field4 = new USBFILTERFIELD { Match = UsbFilterMatchIgnore },
            Field5 = new USBFILTERFIELD { Match = UsbFilterMatchIgnore },
            Field6 = new USBFILTERFIELD { Match = UsbFilterMatchIgnore },
            Field7 = new USBFILTERFIELD { Match = UsbFilterMatchIgnore },
            Field8 = new USBFILTERFIELD { Match = UsbFilterMatchIgnore },
            Field9 = new USBFILTERFIELD { Match = UsbFilterMatchIgnore },
            Field10 = new USBFILTERFIELD { Match = UsbFilterMatchIgnore },
            OffCurEnd = 0,
            StrTab = new byte[UsbFilterStrTabSize]
        };

        public void SetField(int index, ushort match, ushort value)
        {
            var f = new USBFILTERFIELD { Match = match, Value = value };
            switch (index)
            {
                case 0: Field0 = f; break;
                case 1: Field1 = f; break;
                case 2: Field2 = f; break;
                case 3: Field3 = f; break;
                case 4: Field4 = f; break;
                case 5: Field5 = f; break;
                case 6: Field6 = f; break;
                case 7: Field7 = f; break;
                case 8: Field8 = f; break;
                case 9: Field9 = f; break;
                case 10: Field10 = f; break;
                default: throw new ArgumentOutOfRangeException(nameof(index));
            }
        }
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    public struct USBSUP_FLTADDOUT
    {
        public UIntPtr Id;
        public int Rc;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    public struct USBSUP_CLAIMDEV
    {
        public byte InterfaceNumber;
        public byte Claimed;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    public struct USBSUP_SET_CONFIG
    {
        public byte ConfigurationValue;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    public struct USBSUP_SELECT_INTERFACE
    {
        public byte InterfaceNumber;
        public byte AlternateSetting;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    public struct USBSUP_CLEAR_ENDPOINT
    {
        public byte Endpoint;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    public struct USBSUP_ISOCPKT
    {
        public ushort Length;
        public ushort Offset;
        public int Status;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    public struct USBSUP_URB
    {
        public int Type;
        public uint Endpoint;
        public int Direction;
        public int Flags;
        public int Error;
        public UIntPtr Length;
        public IntPtr Buffer;
        public uint NumIsoPackets;
        public USBSUP_ISOCPKT Iso0;
        public USBSUP_ISOCPKT Iso1;
        public USBSUP_ISOCPKT Iso2;
        public USBSUP_ISOCPKT Iso3;
        public USBSUP_ISOCPKT Iso4;
        public USBSUP_ISOCPKT Iso5;
        public USBSUP_ISOCPKT Iso6;
        public USBSUP_ISOCPKT Iso7;

        public USBSUP_ISOCPKT GetIsoPacket(int index) => index switch
        {
            0 => Iso0,
            1 => Iso1,
            2 => Iso2,
            3 => Iso3,
            4 => Iso4,
            5 => Iso5,
            6 => Iso6,
            7 => Iso7,
            _ => throw new ArgumentOutOfRangeException(nameof(index))
        };

        public void SetIsoPacket(int index, USBSUP_ISOCPKT pkt)
        {
            switch (index)
            {
                case 0: Iso0 = pkt; break;
                case 1: Iso1 = pkt; break;
                case 2: Iso2 = pkt; break;
                case 3: Iso3 = pkt; break;
                case 4: Iso4 = pkt; break;
                case 5: Iso5 = pkt; break;
                case 6: Iso6 = pkt; break;
                case 7: Iso7 = pkt; break;
                default: throw new ArgumentOutOfRangeException(nameof(index));
            }
        }
    }
}

public static class VBoxUsbFilterBuilder
{
    public static VBoxUsbIoctl.USBFILTER CreateCaptureFilter(
        ushort vendorId,
        ushort productId,
        ushort? bcdDevice = null,
        ushort? busNumber = null,
        ushort? portNumber = null,
        string? serialNumber = null,
        bool oneShot = false,
        byte? deviceClass = null,
        byte? deviceSubClass = null,
        byte? deviceProtocol = null)
    {
        var filter = VBoxUsbIoctl.USBFILTER.CreateEmpty(
            oneShot ? VBoxUsbIoctl.UsbFilterTypeOneShotCapture : VBoxUsbIoctl.UsbFilterTypeCapture);

        filter.SetField(VBoxUsbIoctl.UsbFilterIdxVendorId, VBoxUsbIoctl.UsbFilterMatchNumExact, vendorId);
        filter.SetField(VBoxUsbIoctl.UsbFilterIdxProductId, VBoxUsbIoctl.UsbFilterMatchNumExact, productId);

        if (bcdDevice.HasValue)
            filter.SetField(VBoxUsbIoctl.UsbFilterIdxDeviceRev, VBoxUsbIoctl.UsbFilterMatchNumExact, bcdDevice.Value);
        if (deviceClass.HasValue)
            filter.SetField(VBoxUsbIoctl.UsbFilterIdxDeviceClass, VBoxUsbIoctl.UsbFilterMatchNumExact, deviceClass.Value);
        if (deviceSubClass.HasValue)
            filter.SetField(VBoxUsbIoctl.UsbFilterIdxDeviceSubClass, VBoxUsbIoctl.UsbFilterMatchNumExact, deviceSubClass.Value);
        if (deviceProtocol.HasValue)
            filter.SetField(VBoxUsbIoctl.UsbFilterIdxDeviceProtocol, VBoxUsbIoctl.UsbFilterMatchNumExact, deviceProtocol.Value);
        if (busNumber.HasValue)
            filter.SetField(VBoxUsbIoctl.UsbFilterIdxBus, VBoxUsbIoctl.UsbFilterMatchNumExact, busNumber.Value);
        if (portNumber.HasValue)
            filter.SetField(VBoxUsbIoctl.UsbFilterIdxPort, VBoxUsbIoctl.UsbFilterMatchNumExact, portNumber.Value);

        if (!string.IsNullOrEmpty(serialNumber))
        {
            // String table layout enforced by USBFilterValidate(): offset 0 is the reserved empty string,
            // the first real string starts at offset 1 and offCurEnd points at its terminator.
            byte[] utf8 = Encoding.UTF8.GetBytes(serialNumber);
            if (utf8.Length + 2 > VBoxUsbIoctl.UsbFilterStrTabSize)
                throw new ArgumentException("Serial number does not fit in the USBFILTER string table.", nameof(serialNumber));
            Array.Copy(utf8, 0, filter.StrTab, 1, utf8.Length);
            filter.SetField(VBoxUsbIoctl.UsbFilterIdxSerialNumberStr, VBoxUsbIoctl.UsbFilterMatchStrExact, 1);
            filter.OffCurEnd = (uint)(utf8.Length + 1);
        }

        return filter;
    }
}

internal static class VBoxUsbWin32
{
    public const uint GENERIC_READ = 0x80000000;
    public const uint GENERIC_WRITE = 0x40000000;
    public const uint FILE_SHARE_READ = 0x00000001;
    public const uint FILE_SHARE_WRITE = 0x00000002;
    public const uint OPEN_EXISTING = 3;
    public const uint FILE_ATTRIBUTE_NORMAL = 0x80;
    public const uint FILE_FLAG_OVERLAPPED = 0x40000000;
    public const int ERROR_IO_PENDING = 997;
    public const int ERROR_OPERATION_ABORTED = 995;
    public const int ERROR_BAD_COMMAND = 22;
    public const int ERROR_NO_SUCH_DEVICE = 433;
    public const int ERROR_DEVICE_NOT_CONNECTED = 1167;

    /// <summary>Maps a failed SEND_URB to a Linux errno: cancelled, unplugged/invalid state or generic protocol error.</summary>
    public static int MapWin32ToLinuxErrno(int error) => VBoxUsbIoctl.MapWin32ErrorToLinuxErrno(error);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    public static extern SafeFileHandle CreateFileW(
        string lpFileName,
        uint dwDesiredAccess,
        uint dwShareMode,
        IntPtr lpSecurityAttributes,
        uint dwCreationDisposition,
        uint dwFlagsAndAttributes,
        IntPtr hTemplateFile);

    [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool DeviceIoControl(
        SafeFileHandle hDevice,
        uint dwIoControlCode,
        IntPtr lpInBuffer,
        uint nInBufferSize,
        IntPtr lpOutBuffer,
        uint nOutBufferSize,
        out uint lpBytesReturned,
        IntPtr lpOverlapped);

    [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetOverlappedResult(
        SafeFileHandle hFile,
        IntPtr lpOverlapped,
        out uint lpNumberOfBytesTransferred,
        [MarshalAs(UnmanagedType.Bool)] bool bWait);

    [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool CancelIoEx(SafeFileHandle hFile, IntPtr lpOverlapped);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    public static extern IntPtr CreateEventW(
        IntPtr lpEventAttributes,
        [MarshalAs(UnmanagedType.Bool)] bool bManualReset,
        [MarshalAs(UnmanagedType.Bool)] bool bInitialState,
        string? lpName);

    [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool CloseHandle(IntPtr hObject);

    [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
    public static extern uint WaitForSingleObject(IntPtr hHandle, uint dwMilliseconds);
}

/// <summary>
/// Safe Win32 client for the signed VBoxUSBMon.sys filter monitor driver (\\.\VBoxUSBMon).
/// Tracks every added filter ID and removes them on Dispose().
/// </summary>
public sealed class VBoxUsbMonClient : IDisposable
{
    private readonly SafeFileHandle _handle;
    private readonly object _filterLock = new();
    private readonly HashSet<UIntPtr> _activeFilters = new();
    private bool _disposed;

    public VBoxUsbVersion Version { get; }

    private VBoxUsbMonClient(SafeFileHandle handle, VBoxUsbVersion version)
    {
        _handle = handle;
        Version = version;
    }

    public static VBoxUsbProbeResult TryProbeVersion()
    {
        if (!OperatingSystem.IsWindows())
            return new VBoxUsbProbeResult(false, null, 0, "Not running on Windows.");

        using var handle = VBoxUsbWin32.CreateFileW(
            VBoxUsbIoctl.VBoxUsbMonDevicePath,
            VBoxUsbWin32.GENERIC_READ | VBoxUsbWin32.GENERIC_WRITE,
            VBoxUsbWin32.FILE_SHARE_READ | VBoxUsbWin32.FILE_SHARE_WRITE,
            IntPtr.Zero,
            VBoxUsbWin32.OPEN_EXISTING,
            VBoxUsbWin32.FILE_ATTRIBUTE_NORMAL,
            IntPtr.Zero);

        if (handle.IsInvalid)
        {
            int err = Marshal.GetLastWin32Error();
            return new VBoxUsbProbeResult(false, null, err, $"Failed to open {VBoxUsbIoctl.VBoxUsbMonDevicePath} (Win32 {err}).");
        }

        if (!TryGetVersion(handle, out var version, out int verErr))
            return new VBoxUsbProbeResult(false, null, verErr, $"SUPUSBFLT_IOCTL_GET_VERSION failed (Win32 {verErr}).");

        return new VBoxUsbProbeResult(true, version, 0, null);
    }

    public static VBoxUsbMonClient Open()
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("VBoxUSBMon is only supported on Windows.");

        var handle = VBoxUsbWin32.CreateFileW(
            VBoxUsbIoctl.VBoxUsbMonDevicePath,
            VBoxUsbWin32.GENERIC_READ | VBoxUsbWin32.GENERIC_WRITE,
            VBoxUsbWin32.FILE_SHARE_READ | VBoxUsbWin32.FILE_SHARE_WRITE,
            IntPtr.Zero,
            VBoxUsbWin32.OPEN_EXISTING,
            VBoxUsbWin32.FILE_ATTRIBUTE_NORMAL,
            IntPtr.Zero);

        if (handle.IsInvalid)
        {
            int err = Marshal.GetLastWin32Error();
            handle.Dispose();
            throw new Win32Exception(err, $"Unable to open {VBoxUsbIoctl.VBoxUsbMonDevicePath}.");
        }

        if (!TryGetVersion(handle, out var version, out int verErr))
        {
            handle.Dispose();
            throw new Win32Exception(verErr, "SUPUSBFLT_IOCTL_GET_VERSION failed.");
        }

        if (version.Major != VBoxUsbIoctl.VBoxUsbMonMajorVersion)
        {
            handle.Dispose();
            throw new InvalidOperationException(
                $"Unsupported VBoxUSBMon ABI version {version.Major}.{version.Minor} (expected {VBoxUsbIoctl.VBoxUsbMonMajorVersion}.x).");
        }

        return new VBoxUsbMonClient(handle, version);
    }

    private static bool TryGetVersion(SafeFileHandle handle, out VBoxUsbVersion version, out int win32Error)
    {
        version = new VBoxUsbVersion(0, 0);
        int size = Marshal.SizeOf<VBoxUsbIoctl.USBSUP_VERSION>();
        IntPtr ptr = Marshal.AllocHGlobal(size);
        try
        {
            if (!VBoxUsbWin32.DeviceIoControl(
                    handle,
                    VBoxUsbIoctl.SupUsbFltGetVersion,
                    IntPtr.Zero, 0,
                    ptr, (uint)size,
                    out _, IntPtr.Zero))
            {
                win32Error = Marshal.GetLastWin32Error();
                return false;
            }
            var res = Marshal.PtrToStructure<VBoxUsbIoctl.USBSUP_VERSION>(ptr);
            version = new VBoxUsbVersion(res.Major, res.Minor);
            win32Error = 0;
            return true;
        }
        finally
        {
            Marshal.FreeHGlobal(ptr);
        }
    }

    public uint GetDeviceCount()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        int size = Marshal.SizeOf<VBoxUsbIoctl.USBSUP_GETNUMDEV>();
        IntPtr ptr = Marshal.AllocHGlobal(size);
        try
        {
            if (!VBoxUsbWin32.DeviceIoControl(
                    _handle,
                    VBoxUsbIoctl.SupUsbFltGetNumDevices,
                    IntPtr.Zero, 0,
                    ptr, (uint)size,
                    out _, IntPtr.Zero))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error());
            }
            return Marshal.PtrToStructure<VBoxUsbIoctl.USBSUP_GETNUMDEV>(ptr).DeviceCount;
        }
        finally
        {
            Marshal.FreeHGlobal(ptr);
        }
    }

    public UIntPtr AddFilter(VBoxUsbIoctl.USBFILTER filter)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        int inSize = Marshal.SizeOf<VBoxUsbIoctl.USBFILTER>();
        int outSize = Marshal.SizeOf<VBoxUsbIoctl.USBSUP_FLTADDOUT>();
        IntPtr inPtr = Marshal.AllocHGlobal(inSize);
        IntPtr outPtr = Marshal.AllocHGlobal(outSize);
        try
        {
            Marshal.StructureToPtr(filter, inPtr, false);
            if (!VBoxUsbWin32.DeviceIoControl(
                    _handle,
                    VBoxUsbIoctl.SupUsbFltAddFilter,
                    inPtr, (uint)inSize,
                    outPtr, (uint)outSize,
                    out _, IntPtr.Zero))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "SUPUSBFLT_IOCTL_ADD_FILTER failed.");
            }
            var addOut = Marshal.PtrToStructure<VBoxUsbIoctl.USBSUP_FLTADDOUT>(outPtr);
            if (addOut.Rc != 0)
                throw new InvalidOperationException($"VBoxUSBMon ADD_FILTER returned rc={addOut.Rc}.");

            lock (_filterLock)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                _activeFilters.Add(addOut.Id);
            }
            return addOut.Id;
        }
        finally
        {
            Marshal.FreeHGlobal(inPtr);
            Marshal.FreeHGlobal(outPtr);
        }
    }

    public bool RemoveFilter(UIntPtr filterId)
    {
        if (_disposed) return false;
        int size = UIntPtr.Size;
        IntPtr ptr = Marshal.AllocHGlobal(size);
        IntPtr outPtr = Marshal.AllocHGlobal(sizeof(int));
        try
        {
            if (UIntPtr.Size == 8)
                Marshal.WriteInt64(ptr, unchecked((long)filterId.ToUInt64()));
            else
                Marshal.WriteInt32(ptr, unchecked((int)filterId.ToUInt32()));
            Marshal.WriteInt32(outPtr, -1);

            bool ok = VBoxUsbWin32.DeviceIoControl(
                _handle,
                VBoxUsbIoctl.SupUsbFltRemoveFilter,
                ptr, (uint)size,
                outPtr, sizeof(int),
                out _, IntPtr.Zero);

            lock (_filterLock)
            {
                _activeFilters.Remove(filterId);
            }
            return ok && Marshal.ReadInt32(outPtr) == 0;
        }
        finally
        {
            Marshal.FreeHGlobal(ptr);
            Marshal.FreeHGlobal(outPtr);
        }
    }

    public bool RunFilters()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return VBoxUsbWin32.DeviceIoControl(
            _handle,
            VBoxUsbIoctl.SupUsbFltRunFilters,
            IntPtr.Zero, 0,
            IntPtr.Zero, 0,
            out _, IntPtr.Zero);
    }

    public void Dispose()
    {
        List<UIntPtr> toRemove;
        lock (_filterLock)
        {
            if (_disposed) return;
            _disposed = true;
            toRemove = new List<UIntPtr>(_activeFilters);
            _activeFilters.Clear();
        }
        foreach (var id in toRemove)
        {
            try { RemoveFilterInternal(id); } catch { }
        }
        _handle.Dispose();
    }

    private bool RemoveFilterInternal(UIntPtr filterId)
    {
        int size = UIntPtr.Size;
        IntPtr ptr = Marshal.AllocHGlobal(size);
        IntPtr outPtr = Marshal.AllocHGlobal(sizeof(int));
        try
        {
            if (UIntPtr.Size == 8)
                Marshal.WriteInt64(ptr, unchecked((long)filterId.ToUInt64()));
            else
                Marshal.WriteInt32(ptr, unchecked((int)filterId.ToUInt32()));
            Marshal.WriteInt32(outPtr, -1);

            bool ok = VBoxUsbWin32.DeviceIoControl(
                _handle,
                VBoxUsbIoctl.SupUsbFltRemoveFilter,
                ptr, (uint)size,
                outPtr, sizeof(int),
                out _, IntPtr.Zero);
            return ok && Marshal.ReadInt32(outPtr) == 0;
        }
        finally
        {
            Marshal.FreeHGlobal(ptr);
            Marshal.FreeHGlobal(outPtr);
        }
    }
}

/// <summary>
/// Overlapped Win32 IOCTL transport for a captured device handle exposed by VBoxUSB.sys.
/// Pins URB and payload memory until GetOverlappedResult completes (BSOD-safe on cancellation).
/// </summary>
public sealed class VBoxUsbDeviceClient : IUsbDeviceTransport
{
    private readonly SafeFileHandle _handle;
    private readonly bool _claimed;
    private bool _disposed;

    public VBoxUsbVersion Version { get; }

    private VBoxUsbDeviceClient(SafeFileHandle handle, VBoxUsbVersion version, bool claimed)
    {
        _handle = handle;
        Version = version;
        _claimed = claimed;
    }

    public static VBoxUsbDeviceClient Open(string deviceInterfacePath)
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("VBoxUSB device access is only supported on Windows.");
        if (string.IsNullOrWhiteSpace(deviceInterfacePath))
            throw new ArgumentException("Device interface path is required.", nameof(deviceInterfacePath));

        var handle = VBoxUsbWin32.CreateFileW(
            deviceInterfacePath,
            VBoxUsbWin32.GENERIC_READ | VBoxUsbWin32.GENERIC_WRITE,
            VBoxUsbWin32.FILE_SHARE_READ | VBoxUsbWin32.FILE_SHARE_WRITE,
            IntPtr.Zero,
            VBoxUsbWin32.OPEN_EXISTING,
            VBoxUsbWin32.FILE_ATTRIBUTE_NORMAL | VBoxUsbWin32.FILE_FLAG_OVERLAPPED,
            IntPtr.Zero);

        if (handle.IsInvalid)
        {
            int err = Marshal.GetLastWin32Error();
            handle.Dispose();
            throw new Win32Exception(err, $"Unable to open VBoxUSB device '{deviceInterfacePath}'.");
        }

        int verSize = Marshal.SizeOf<VBoxUsbIoctl.USBSUP_VERSION>();
        IntPtr verPtr = Marshal.AllocHGlobal(verSize);
        VBoxUsbVersion version;
        try
        {
            if (!SendIoctlOverlapped(
                    handle,
                    VBoxUsbIoctl.SupUsbGetVersion,
                    IntPtr.Zero, 0,
                    verPtr, (uint)verSize,
                    out _, out int err))
            {
                handle.Dispose();
                throw new Win32Exception(err, "SUPUSB_IOCTL_GET_VERSION failed.");
            }
            var v = Marshal.PtrToStructure<VBoxUsbIoctl.USBSUP_VERSION>(verPtr);
            version = new VBoxUsbVersion(v.Major, v.Minor);
        }
        finally
        {
            Marshal.FreeHGlobal(verPtr);
        }

        if (version.Major != VBoxUsbIoctl.VBoxUsbDrvMajorVersion)
        {
            handle.Dispose();
            throw new InvalidOperationException(
                $"Unsupported VBoxUSB ABI version {version.Major}.{version.Minor} (expected {VBoxUsbIoctl.VBoxUsbDrvMajorVersion}.x).");
        }

        // GET_DEVICE makes the driver cache the high-speed flag it needs to schedule isochronous frames.
        IntPtr devPtr = Marshal.AllocHGlobal(IntPtr.Size);
        try
        {
            Marshal.WriteIntPtr(devPtr, IntPtr.Zero);
            if (!SendIoctlOverlapped(
                    handle,
                    VBoxUsbIoctl.SupUsbGetDevice,
                    devPtr, (uint)IntPtr.Size,
                    devPtr, (uint)IntPtr.Size,
                    out _, out int devErr))
            {
                handle.Dispose();
                throw new Win32Exception(devErr, "SUPUSB_IOCTL_GET_DEVICE failed.");
            }
        }
        finally
        {
            Marshal.FreeHGlobal(devPtr);
        }

        bool claimed = false;
        int claimErr = 0;
        int claimSize = Marshal.SizeOf<VBoxUsbIoctl.USBSUP_CLAIMDEV>();
        IntPtr claimPtr = Marshal.AllocHGlobal(claimSize);
        try
        {
            Marshal.StructureToPtr(new VBoxUsbIoctl.USBSUP_CLAIMDEV { InterfaceNumber = 0 }, claimPtr, false);
            if (SendIoctlOverlapped(
                    handle,
                    VBoxUsbIoctl.SupUsbClaimDevice,
                    claimPtr, (uint)claimSize,
                    claimPtr, (uint)claimSize,
                    out _, out claimErr))
            {
                claimed = Marshal.PtrToStructure<VBoxUsbIoctl.USBSUP_CLAIMDEV>(claimPtr).Claimed != 0;
            }
        }
        finally
        {
            Marshal.FreeHGlobal(claimPtr);
        }

        if (!claimed)
        {
            handle.Dispose();
            throw new InvalidOperationException($"Failed to claim VBoxUSB device interface 0 (Win32 {claimErr}).");
        }

        return new VBoxUsbDeviceClient(handle, version, claimed);
    }

    private static bool SendIoctlOverlapped(
        SafeFileHandle handle,
        uint ioctl,
        IntPtr inBuf,
        uint inSize,
        IntPtr outBuf,
        uint outSize,
        out uint bytesReturned,
        out int win32Error)
    {
        bytesReturned = 0;
        win32Error = 0;
        int ovlSize = Marshal.SizeOf<NativeOverlapped>();
        IntPtr ovlPtr = Marshal.AllocHGlobal(ovlSize);
        IntPtr hEvent = VBoxUsbWin32.CreateEventW(IntPtr.Zero, true, false, null);
        try
        {
            if (hEvent == IntPtr.Zero)
            {
                win32Error = Marshal.GetLastWin32Error();
                return false;
            }
            for (int i = 0; i < ovlSize; i++) Marshal.WriteByte(ovlPtr, i, 0);
            Marshal.StructureToPtr(new NativeOverlapped { EventHandle = hEvent }, ovlPtr, false);

            bool ok = VBoxUsbWin32.DeviceIoControl(
                handle, ioctl, inBuf, inSize, outBuf, outSize, out bytesReturned, ovlPtr);
            if (!ok)
            {
                int err = Marshal.GetLastWin32Error();
                if (err != VBoxUsbWin32.ERROR_IO_PENDING)
                {
                    win32Error = err;
                    return false;
                }
                if (!VBoxUsbWin32.GetOverlappedResult(handle, ovlPtr, out bytesReturned, true))
                {
                    win32Error = Marshal.GetLastWin32Error();
                    return false;
                }
            }
            return true;
        }
        finally
        {
            if (hEvent != IntPtr.Zero) VBoxUsbWin32.CloseHandle(hEvent);
            Marshal.FreeHGlobal(ovlPtr);
        }
    }

    public Task<UsbUrbResult> SubmitUrbAsync(UsbUrbRequest request, CancellationToken ct)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (request.TransferType == UsbTransferType.Control && request.SetupPacket is { Length: 8 })
        {
            byte bmRequestType = request.SetupPacket[0];
            byte bRequest = request.SetupPacket[1];
            ushort wValue = (ushort)(request.SetupPacket[2] | (request.SetupPacket[3] << 8));
            ushort wIndex = (ushort)(request.SetupPacket[4] | (request.SetupPacket[5] << 8));

            if (bmRequestType == 0x00 && bRequest == 0x09) // SET_CONFIGURATION
                return SetConfigAsUrbResultAsync((byte)(wValue & 0xFF), ct);
            if (bmRequestType == 0x01 && bRequest == 0x0B) // SET_INTERFACE
                return SelectInterfaceAsUrbResultAsync((byte)(wIndex & 0xFF), (byte)(wValue & 0xFF), ct);
            if (bmRequestType == 0x02 && bRequest == 0x01 && wValue == 0x0000) // CLEAR_FEATURE(ENDPOINT_HALT)
                return ClearHaltAsUrbResultAsync((byte)(wIndex & 0xFF), ct);
        }

        if (request.TransferType == UsbTransferType.Isochronous && request.IsoPackets is { Length: > VBoxUsbIoctl.MaxIsoPacketsPerUrb })
            return SubmitChunkedIsoAsync(request, ct);

        bool needsZlp = request.TransferType == UsbTransferType.Bulk
            && !request.IsIn
            && (request.TransferFlags & 0x0040u) != 0
            && request.TransferBufferLength > 0
            && request.MaxPacketSize > 0
            && (request.TransferBufferLength % request.MaxPacketSize) == 0;

        if (!needsZlp)
            return SubmitSingleUrbAsync(request, ct);

        return SubmitBulkOutWithZlpAsync(request, ct);
    }

    private async Task<UsbUrbResult> SubmitBulkOutWithZlpAsync(UsbUrbRequest request, CancellationToken ct)
    {
        var zlpReq = new UsbUrbRequest
        {
            SeqNum = request.SeqNum,
            TransferType = UsbTransferType.Bulk,
            EndpointAddress = request.EndpointAddress,
            IsIn = false,
            TransferFlags = request.TransferFlags & ~0x0040u,
            TransferBufferLength = 0,
            OutData = Array.Empty<byte>()
        };

        // Queue both before awaiting, so no later URB can slip in between the data and its terminator.
        var data = SubmitSingleUrbAsync(request, ct);
        var terminator = SubmitSingleUrbAsync(zlpReq, ct);
        var first = await data.ConfigureAwait(false);
        var second = await terminator.ConfigureAwait(false);
        return first.Status != 0 || second.Status == 0
            ? first
            : new UsbUrbResult { Status = second.Status, ActualLength = first.ActualLength };
    }

    private async Task<UsbUrbResult> SetConfigAsUrbResultAsync(byte configVal, CancellationToken ct)
    {
        bool ok = await SetConfigurationAsync(configVal, ct).ConfigureAwait(false);
        return new UsbUrbResult { Status = ok ? 0 : -32 };
    }

    private async Task<UsbUrbResult> SelectInterfaceAsUrbResultAsync(byte iface, byte alt, CancellationToken ct)
    {
        bool ok = await SelectInterfaceAsync(iface, alt, ct).ConfigureAwait(false);
        return new UsbUrbResult { Status = ok ? 0 : -32 };
    }

    private async Task<UsbUrbResult> ClearHaltAsUrbResultAsync(byte ep, CancellationToken ct)
    {
        bool ok = await ClearEndpointHaltAsync(ep, ct).ConfigureAwait(false);
        return new UsbUrbResult { Status = ok ? 0 : -32 };
    }

    private async Task<UsbUrbResult> SubmitChunkedIsoAsync(UsbUrbRequest request, CancellationToken ct)
    {
        var allPackets = request.IsoPackets!;
        var results = new UsbIsoPacketDescriptor[allPackets.Length];
        using var packedInStream = request.IsIn ? new MemoryStream() : null;
        uint errorCount = 0;
        int overallStatus = 0;

        // Queue every chunk up front: waiting for one before sending the next leaves gaps in the stream.
        var chunks = new List<(int Offset, int Count, Task<UsbUrbResult> Task)>();
        for (int offset = 0; offset < allPackets.Length; offset += VBoxUsbIoctl.MaxIsoPacketsPerUrb)
        {
            int count = Math.Min(VBoxUsbIoctl.MaxIsoPacketsPerUrb, allPackets.Length - offset);
            var chunkDescriptors = new UsbIsoPacketDescriptor[count];
            uint baseOff = allPackets[offset].Offset;
            uint chunkLen = 0;
            for (int i = 0; i < count; i++)
            {
                var p = allPackets[offset + i];
                chunkDescriptors[i] = new UsbIsoPacketDescriptor(p.Offset - baseOff, p.Length);
                chunkLen = Math.Max(chunkLen, (p.Offset - baseOff) + p.Length);
            }

            byte[]? chunkOut = null;
            if (!request.IsIn && request.OutData != null && baseOff < request.OutData.Length)
            {
                int copyLen = (int)Math.Min(chunkLen, (uint)(request.OutData.Length - baseOff));
                chunkOut = new byte[copyLen];
                Array.Copy(request.OutData, baseOff, chunkOut, 0, copyLen);
            }

            var chunkReq = new UsbUrbRequest
            {
                SeqNum = request.SeqNum,
                TransferType = UsbTransferType.Isochronous,
                EndpointAddress = request.EndpointAddress,
                IsIn = request.IsIn,
                TransferFlags = request.TransferFlags,
                TransferBufferLength = chunkLen,
                OutData = chunkOut,
                IsoPackets = chunkDescriptors,
                StartFrame = request.StartFrame
            };

            chunks.Add((offset, count, SubmitSingleUrbAsync(chunkReq, ct)));
        }

        foreach (var (offset, count, task) in chunks)
        {
            var chunkRes = await task.ConfigureAwait(false);
            if (chunkRes.Status != 0 && overallStatus == 0)
                overallStatus = chunkRes.Status;
            errorCount += chunkRes.ErrorCount;

            if (packedInStream != null && chunkRes.InData is { Length: > 0 })
                packedInStream.Write(chunkRes.InData, 0, chunkRes.InData.Length);

            if (chunkRes.IsoPackets != null && chunkRes.IsoPackets.Length == count)
            {
                for (int i = 0; i < count; i++)
                {
                    var rp = chunkRes.IsoPackets[i];
                    results[offset + i] = new UsbIsoPacketDescriptor(allPackets[offset + i].Offset, allPackets[offset + i].Length, rp.ActualLength, rp.Status);
                }
            }
            else
            {
                int fallbackStatus = chunkRes.Status != 0 ? chunkRes.Status : -71;
                for (int i = 0; i < count; i++)
                {
                    results[offset + i] = new UsbIsoPacketDescriptor(allPackets[offset + i].Offset, allPackets[offset + i].Length, 0, fallbackStatus);
                    errorCount++;
                }
            }
        }

        byte[]? combinedIn = packedInStream?.ToArray();
        return new UsbUrbResult
        {
            Status = overallStatus,
            ActualLength = (uint)(combinedIn?.Length ?? 0),
            ErrorCount = errorCount,
            StartFrame = request.StartFrame,
            InData = combinedIn,
            IsoPackets = results
        };
    }

    private Task<UsbUrbResult> SubmitSingleUrbAsync(UsbUrbRequest request, CancellationToken ct)
    {
        bool isControlMsg = request.TransferType == UsbTransferType.Control;
        int setupLen = isControlMsg ? 8 : 0;
        uint dataLen = request.TransferBufferLength;
        byte[] payload = new byte[setupLen + (int)dataLen];

        if (isControlMsg && request.SetupPacket != null)
            Array.Copy(request.SetupPacket, 0, payload, 0, Math.Min(8, request.SetupPacket.Length));
        if (!request.IsIn && request.OutData != null)
            Array.Copy(request.OutData, 0, payload, setupLen, Math.Min(request.OutData.Length, (int)dataLen));

        var urb = new VBoxUsbIoctl.USBSUP_URB
        {
            Type = request.TransferType switch
            {
                UsbTransferType.Control => VBoxUsbIoctl.XferTypeMsg,
                UsbTransferType.Isochronous => VBoxUsbIoctl.XferTypeIsoc,
                UsbTransferType.Bulk => VBoxUsbIoctl.XferTypeBulk,
                UsbTransferType.Interrupt => VBoxUsbIoctl.XferTypeIntr,
                _ => VBoxUsbIoctl.XferTypeBulk
            },
            Endpoint = (uint)(request.EndpointAddress & 0x0F),
            Direction = request.IsIn ? VBoxUsbIoctl.DirIn : VBoxUsbIoctl.DirOut,
            Flags = (request.IsIn && (request.TransferFlags & 0x0001u) == 0) ? VBoxUsbIoctl.FlagShortOk : VBoxUsbIoctl.FlagNone,
            Error = VBoxUsbIoctl.ErrOk,
            Length = (UIntPtr)payload.Length
        };

        int isoCount = request.IsoPackets?.Length ?? 0;
        if (isoCount > VBoxUsbIoctl.MaxIsoPacketsPerUrb)
            throw new ArgumentOutOfRangeException(nameof(request), "Iso packet chunk exceeds driver limit of 8.");
        urb.NumIsoPackets = (uint)isoCount;
        for (int i = 0; i < isoCount; i++)
        {
            var d = request.IsoPackets![i];
            urb.SetIsoPacket(i, new VBoxUsbIoctl.USBSUP_ISOCPKT
            {
                Length = (ushort)Math.Min(d.Length, ushort.MaxValue),
                Offset = (ushort)Math.Min(d.Offset, ushort.MaxValue),
                Status = VBoxUsbIoctl.ErrOk
            });
        }

        int urbSize = Marshal.SizeOf<VBoxUsbIoctl.USBSUP_URB>();
        int ovlSize = Marshal.SizeOf<NativeOverlapped>();
        GCHandle payloadHandle = GCHandle.Alloc(payload, GCHandleType.Pinned);
        IntPtr urbPtr = Marshal.AllocHGlobal(urbSize);
        IntPtr ovlPtr = Marshal.AllocHGlobal(ovlSize);
        var evt = new ManualResetEvent(false);

        void CleanupNative()
        {
            evt.Dispose();
            Marshal.FreeHGlobal(ovlPtr);
            Marshal.FreeHGlobal(urbPtr);
            if (payloadHandle.IsAllocated) payloadHandle.Free();
        }

        try
        {
            urb.Buffer = payload.Length > 0 ? payloadHandle.AddrOfPinnedObject() : IntPtr.Zero;
            Marshal.StructureToPtr(urb, urbPtr, false);
            for (int i = 0; i < ovlSize; i++) Marshal.WriteByte(ovlPtr, i, 0);
            Marshal.StructureToPtr(new NativeOverlapped { EventHandle = evt.SafeWaitHandle.DangerousGetHandle() }, ovlPtr, false);

            bool completedSync = VBoxUsbWin32.DeviceIoControl(
                _handle,
                VBoxUsbIoctl.SupUsbSendUrb,
                urbPtr, (uint)urbSize,
                urbPtr, (uint)urbSize,
                out _, ovlPtr);

            if (completedSync)
            {
                var syncResult = ParseCompletedUrb(request, isControlMsg, setupLen, dataLen, isoCount, payload, urbPtr);
                CleanupNative();
                return Task.FromResult(syncResult);
            }

            int err = Marshal.GetLastWin32Error();
            if (err != VBoxUsbWin32.ERROR_IO_PENDING)
            {
                if (isControlMsg && err != VBoxUsbWin32.ERROR_OPERATION_ABORTED)
                    LogService.Info($"VBoxUSB EP0 SUBMIT failed synchronously: win32={err} ep={request.EndpointAddress:X2} isIn={request.IsIn} len={dataLen}");
                CleanupNative();
                return Task.FromResult(new UsbUrbResult { Status = VBoxUsbWin32.MapWin32ToLinuxErrno(err) });
            }

            var tcs = new TaskCompletionSource<UsbUrbResult>(TaskCreationOptions.RunContinuationsAsynchronously);
            CancellationTokenRegistration ctReg = ct.Register(() =>
            {
                if (!_disposed)
                    VBoxUsbWin32.CancelIoEx(_handle, ovlPtr);
            });

            var regLock = new object();
            RegisteredWaitHandle? regWait = null;
            bool completedBeforeAssign = false;
            RegisteredWaitHandle createdWait = ThreadPool.RegisterWaitForSingleObject(
                evt,
                (_, _) =>
                {
                    UsbUrbResult res;
                    try
                    {
                        // Dispose cancellation registration BEFORE freeing ovlPtr so no CancelIoEx races teardown.
                        ctReg.Dispose();
                        RegisteredWaitHandle? toUnregister;
                        lock (regLock)
                        {
                            toUnregister = regWait;
                            if (toUnregister == null)
                                completedBeforeAssign = true;
                        }
                        toUnregister?.Unregister(null);

                        if (!VBoxUsbWin32.GetOverlappedResult(_handle, ovlPtr, out _, false))
                        {
                            int ovlErr = Marshal.GetLastWin32Error();
                            if (isControlMsg && ovlErr != VBoxUsbWin32.ERROR_OPERATION_ABORTED)
                                LogService.Info($"VBoxUSB EP0 OVERLAPPED failed: win32={ovlErr} ep={request.EndpointAddress:X2} isIn={request.IsIn} len={dataLen}");
                            res = new UsbUrbResult { Status = VBoxUsbWin32.MapWin32ToLinuxErrno(ovlErr) };
                        }
                        else
                        {
                            res = ParseCompletedUrb(request, isControlMsg, setupLen, dataLen, isoCount, payload, urbPtr);
                        }
                    }
                    catch
                    {
                        res = new UsbUrbResult { Status = -71 };
                    }
                    finally
                    {
                        CleanupNative();
                    }
                    tcs.TrySetResult(res);
                },
                null,
                Timeout.Infinite,
                executeOnlyOnce: true);

            lock (regLock)
            {
                if (completedBeforeAssign)
                    createdWait.Unregister(null);
                else
                    regWait = createdWait;
            }

            return tcs.Task;
        }
        catch
        {
            CleanupNative();
            throw;
        }
    }

    private static UsbUrbResult ParseCompletedUrb(
        UsbUrbRequest request,
        bool isControlMsg,
        int setupLen,
        uint dataLen,
        int isoCount,
        byte[] payload,
        IntPtr urbPtr)
    {
        var outUrb = Marshal.PtrToStructure<VBoxUsbIoctl.USBSUP_URB>(urbPtr);
        int status = VBoxUsbIoctl.MapSupErrorToLinuxErrno(outUrb.Error);
        if (isControlMsg && status != 0)
            LogService.Info($"VBoxUSB EP0 URB error: supError={outUrb.Error} errno={status} ep={request.EndpointAddress:X2} isIn={request.IsIn} reqLen={dataLen} retLen={outUrb.Length.ToUInt64()}");
        ulong returnedLen = outUrb.Length.ToUInt64();
        uint actualLen = isControlMsg
            ? (uint)Math.Min(returnedLen >= (ulong)setupLen ? returnedLen - (ulong)setupLen : 0, dataLen)
            : (uint)Math.Min(returnedLen, dataLen);

        UsbIsoPacketDescriptor[]? isoOut = null;
        uint errCount = 0;
        byte[]? inData = null;

        if (isoCount > 0)
        {
            isoOut = new UsbIsoPacketDescriptor[isoCount];
            using var packedIn = request.IsIn ? new MemoryStream() : null;
            for (int i = 0; i < isoCount; i++)
            {
                var p = outUrb.GetIsoPacket(i);
                var reqPkt = request.IsoPackets![i];
                int pStatus = VBoxUsbIoctl.MapSupErrorToLinuxErrno(p.Status);
                if (pStatus != 0) errCount++;
                uint pktActual = Math.Min(p.Length, reqPkt.Length);
                isoOut[i] = new UsbIsoPacketDescriptor(reqPkt.Offset, reqPkt.Length, pktActual, pStatus);

                if (packedIn != null && pktActual > 0)
                {
                    int srcOffset = setupLen + (int)reqPkt.Offset;
                    if (srcOffset >= 0 && srcOffset < payload.Length)
                    {
                        int safeCount = (int)Math.Min(pktActual, (uint)(payload.Length - srcOffset));
                        packedIn.Write(payload, srcOffset, safeCount);
                    }
                }
            }
            if (packedIn != null)
            {
                inData = packedIn.ToArray();
                actualLen = (uint)inData.Length;
            }
        }
        else if (request.IsIn && actualLen > 0)
        {
            int safeCount = (int)Math.Min(actualLen, (uint)Math.Max(0, payload.Length - setupLen));
            inData = new byte[safeCount];
            Array.Copy(payload, setupLen, inData, 0, safeCount);
            actualLen = (uint)safeCount;
        }

        return new UsbUrbResult
        {
            Status = status,
            ActualLength = actualLen,
            ErrorCount = errCount,
            StartFrame = request.StartFrame,
            InData = inData,
            IsoPackets = isoOut
        };
    }

    public Task<bool> CancelEndpointAsync(byte endpointAddress, CancellationToken ct) =>
        SendSingleByteIoctlAsync(VBoxUsbIoctl.SupUsbAbortEndpoint, endpointAddress);

    public Task<bool> SetConfigurationAsync(byte configurationValue, CancellationToken ct) =>
        SendSingleByteIoctlAsync(VBoxUsbIoctl.SupUsbSetConfig, configurationValue);

    public Task<bool> ClearEndpointHaltAsync(byte endpointAddress, CancellationToken ct) =>
        SendSingleByteIoctlAsync(VBoxUsbIoctl.SupUsbClearEndpoint, endpointAddress);

    public Task<bool> SelectInterfaceAsync(byte interfaceNumber, byte alternateSetting, CancellationToken ct) =>
        Task.Run(() =>
        {
            if (_disposed) return false;
            int size = Marshal.SizeOf<VBoxUsbIoctl.USBSUP_SELECT_INTERFACE>();
            IntPtr ptr = Marshal.AllocHGlobal(size);
            try
            {
                Marshal.StructureToPtr(new VBoxUsbIoctl.USBSUP_SELECT_INTERFACE
                {
                    InterfaceNumber = interfaceNumber,
                    AlternateSetting = alternateSetting
                }, ptr, false);
                return SendIoctlOverlapped(
                    _handle, VBoxUsbIoctl.SupUsbSelectInterface, ptr, (uint)size, IntPtr.Zero, 0, out _, out _);
            }
            finally { Marshal.FreeHGlobal(ptr); }
        }, CancellationToken.None);

    public Task<bool> ResetDeviceAsync(CancellationToken ct) =>
        Task.Run(() =>
            !_disposed && SendIoctlOverlapped(
                _handle, VBoxUsbIoctl.SupUsbReset, IntPtr.Zero, 0, IntPtr.Zero, 0, out _, out _),
            CancellationToken.None);

    private Task<bool> SendSingleByteIoctlAsync(uint ioctl, byte value) =>
        Task.Run(() =>
        {
            if (_disposed) return false;
            IntPtr ptr = Marshal.AllocHGlobal(1);
            try
            {
                Marshal.WriteByte(ptr, 0, value);
                return SendIoctlOverlapped(_handle, ioctl, ptr, 1, IntPtr.Zero, 0, out _, out _);
            }
            finally { Marshal.FreeHGlobal(ptr); }
        }, CancellationToken.None);

    public void Dispose()
    {
        if (_disposed) return;
        if (_claimed && !_handle.IsInvalid)
        {
            int size = Marshal.SizeOf<VBoxUsbIoctl.USBSUP_CLAIMDEV>();
            IntPtr ptr = Marshal.AllocHGlobal(size);
            try
            {
                Marshal.StructureToPtr(new VBoxUsbIoctl.USBSUP_CLAIMDEV { InterfaceNumber = 0 }, ptr, false);
                SendIoctlOverlapped(
                    _handle, VBoxUsbIoctl.SupUsbReleaseDevice, ptr, (uint)size, ptr, (uint)size, out _, out _);
            }
            catch { }
            finally { Marshal.FreeHGlobal(ptr); }
        }
        _disposed = true;
        _handle.Dispose();
    }
}
