// USBAnywhere Server - Native Win32 SCM & PnP installer for untouched signed VBoxUSB drivers
// Copyright (c) 2025-2026 oscarlosu-lab - https://github.com/oscarlosu-lab/USBAnywhere-Server
// Licensed under GPL v3

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace USBAnywhere.Server.Services;

public sealed record DriverIntegrityReport(bool AllValid, IReadOnlyList<string> Errors);

public static class NativeVBoxDriverInstaller
{
    public const string VBoxUsbMonServiceName = "VBoxUSBMon";
    public const string RebootRequiredMessage = "Restart Windows to finish replacing usbipd-win.";
    public const int RebootRequiredExitCode = 3010;

    public static readonly IReadOnlyDictionary<string, string> PinnedDriverHashes =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["VBoxUSB.cat"] = "292027C2F0E27BB97573DAD8DC3AB81840701DDC4E76D8B038FC75D479FB0F35",
            ["VBoxUSB.inf"] = "01DB85862DD521042C95968A53823AC8DB66400AB19F399FE938274F62CB89B2",
            ["VBoxUSB.sys"] = "015F76C5D2BD48012A41983F67C645B4905B93E7E1CF9136617FB8AB9FED708C",
            ["VBoxUSBMon.sys"] = "50CB6AF6F2B95F09045D9F5E1D301143165C8C74563C7DE55BE9F900F9D712D0"
        };

    private const uint SC_MANAGER_CONNECT = 0x0001;
    private const uint SC_MANAGER_CREATE_SERVICE = 0x0002;
    private const uint SERVICE_QUERY_CONFIG = 0x0001;
    private const uint SERVICE_CHANGE_CONFIG = 0x0002;
    private const uint SERVICE_QUERY_STATUS = 0x0004;
    private const uint SERVICE_START = 0x0010;
    private const uint SERVICE_STOP = 0x0020;
    private const uint DELETE = 0x00010000;
    private const uint SERVICE_NO_CHANGE = 0xFFFFFFFF;
    private const uint SERVICE_KERNEL_DRIVER = 0x00000001;
    private const uint SERVICE_DEMAND_START = 0x00000003;
    private const uint SERVICE_DISABLED = 0x00000004;
    private const uint SERVICE_ERROR_NORMAL = 0x00000001;
    private const uint SERVICE_CONTROL_STOP = 0x00000001;
    private const uint SERVICE_STOPPED = 0x00000001;
    private const uint SERVICE_RUNNING = 0x00000004;
    private const string LegacyUsbipdServiceName = "usbipd";
    private const int ERROR_SERVICE_EXISTS = 1073;
    private const int ERROR_SERVICE_ALREADY_RUNNING = 1056;
    private const int ERROR_SERVICE_DOES_NOT_EXIST = 1060;

    [StructLayout(LayoutKind.Sequential)]
    private struct SERVICE_STATUS
    {
        public uint dwServiceType;
        public uint dwCurrentState;
        public uint dwControlsAccepted;
        public uint dwWin32ExitCode;
        public uint dwServiceSpecificExitCode;
        public uint dwCheckPoint;
        public uint dwWaitHint;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct QUERY_SERVICE_CONFIGW
    {
        public uint dwServiceType;
        public uint dwStartType;
        public uint dwErrorControl;
        public IntPtr lpBinaryPathName;
        public IntPtr lpLoadOrderGroup;
        public uint dwTagId;
        public IntPtr lpDependencies;
        public IntPtr lpServiceStartName;
        public IntPtr lpDisplayName;
    }

    public static DriverIntegrityReport VerifyBundledDriversIntegrity(string driversDir)
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(driversDir) || !Directory.Exists(driversDir))
        {
            errors.Add($"Drivers directory not found: {driversDir}");
            return new DriverIntegrityReport(false, errors);
        }

        foreach (var (fileName, expectedHash) in PinnedDriverHashes)
        {
            string fullPath = Path.Combine(driversDir, fileName);
            if (!File.Exists(fullPath))
            {
                errors.Add($"Missing signed driver file: {fileName}");
                continue;
            }

            using var sha = SHA256.Create();
            using var stream = File.OpenRead(fullPath);
            string actual = BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "");
            if (!string.Equals(actual, expectedHash, StringComparison.OrdinalIgnoreCase))
                errors.Add($"Hash mismatch for {fileName}: expected {expectedHash}, got {actual}");
        }

        return new DriverIntegrityReport(errors.Count == 0, errors);
    }

    public static bool IsVBoxUsbMonServiceInstalled()
    {
        if (!OperatingSystem.IsWindows()) return false;
        IntPtr scm = OpenSCManagerW(null, null, SC_MANAGER_CONNECT);
        if (scm == IntPtr.Zero) return false;
        try
        {
            IntPtr svc = OpenServiceW(scm, VBoxUsbMonServiceName, SERVICE_QUERY_STATUS);
            if (svc == IntPtr.Zero) return false;
            CloseServiceHandle(svc);
            return true;
        }
        finally { CloseServiceHandle(scm); }
    }

    public static bool IsVBoxUsbMonServiceRunning()
    {
        if (!OperatingSystem.IsWindows()) return false;
        IntPtr scm = OpenSCManagerW(null, null, SC_MANAGER_CONNECT);
        if (scm == IntPtr.Zero) return false;
        try
        {
            IntPtr svc = OpenServiceW(scm, VBoxUsbMonServiceName, SERVICE_QUERY_STATUS);
            if (svc == IntPtr.Zero) return false;
            try
            {
                return QueryServiceStatus(svc, out var status) && status.dwCurrentState == SERVICE_RUNNING;
            }
            finally { CloseServiceHandle(svc); }
        }
        finally { CloseServiceHandle(scm); }
    }

    /// <summary>
    /// Starts the installed VBoxUSBMon driver. It is a demand-start service, so Windows leaves it stopped after
    /// every reboot. Needs administrator rights.
    /// </summary>
    public static bool TryStartVBoxUsbMonService()
    {
        if (!OperatingSystem.IsWindows()) return false;
        IntPtr scm = OpenSCManagerW(null, null, SC_MANAGER_CONNECT);
        if (scm == IntPtr.Zero) return false;
        try
        {
            IntPtr svc = OpenServiceW(scm, VBoxUsbMonServiceName, SERVICE_START);
            if (svc == IntPtr.Zero) return false;
            try
            {
                return StartServiceW(svc, 0, null) || Marshal.GetLastWin32Error() == ERROR_SERVICE_ALREADY_RUNNING;
            }
            finally { CloseServiceHandle(svc); }
        }
        finally { CloseServiceHandle(scm); }
    }

    public static bool IsVBoxUsbMonReachable() => VBoxUsbMonClient.TryProbeVersion().Reachable;

    public static bool EvaluateNeedsDriverUpdate(
        bool legacyUsbipdPresent,
        bool serviceInstalled,
        bool isForeignVirtualBox,
        bool bundledFilesPresent,
        bool monitorSysMatches,
        bool vboxUsbSysExists,
        bool vboxUsbSysMatches)
    {
        if (!bundledFilesPresent) return false;
        if (legacyUsbipdPresent) return true;
        if (isForeignVirtualBox) return false;
        if (!serviceInstalled) return true;
        if (!monitorSysMatches) return true;
        if (vboxUsbSysExists && !vboxUsbSysMatches) return true;
        return false;
    }

    public static bool NeedsDriverUpdate(string driversDir)
    {
        if (!OperatingSystem.IsWindows() || string.IsNullOrWhiteSpace(driversDir) || !Directory.Exists(driversDir))
            return false;

        string bundledMon = Path.Combine(driversDir, "VBoxUSBMon.sys");
        string bundledUsb = Path.Combine(driversDir, "VBoxUSB.sys");
        string bundledInf = Path.Combine(driversDir, "VBoxUSB.inf");
        string bundledCat = Path.Combine(driversDir, "VBoxUSB.cat");
        bool bundledOk = File.Exists(bundledMon) && File.Exists(bundledUsb) && File.Exists(bundledInf) && File.Exists(bundledCat);
        if (!bundledOk)
            return false;

        bool legacyPresent = LegacyUsbipdRemover.IsInstalled() || IsLegacyUsbipdMonitorPresent();
        string sysMonDst = Path.Combine(Environment.SystemDirectory, "drivers", "VBoxUSBMon.sys");
        string sysUsbDst = Path.Combine(Environment.SystemDirectory, "drivers", "VBoxUSB.sys");

        bool serviceInstalled = false;
        bool isForeign = false;
        IntPtr scm = OpenSCManagerW(null, null, SC_MANAGER_CONNECT);
        if (scm != IntPtr.Zero)
        {
            try
            {
                IntPtr svc = OpenServiceW(scm, VBoxUsbMonServiceName, SERVICE_QUERY_CONFIG);
                if (svc != IntPtr.Zero)
                {
                    serviceInstalled = true;
                    try
                    {
                        string? existingBin = TryGetServiceBinaryPath(svc);
                        isForeign = IsForeignVirtualBoxPath(existingBin, sysMonDst);
                    }
                    finally { CloseServiceHandle(svc); }
                }
            }
            finally { CloseServiceHandle(scm); }
        }

        bool monMatches = File.Exists(sysMonDst) && FilesEqual(bundledMon, sysMonDst);
        bool usbExists = File.Exists(sysUsbDst);
        bool usbMatches = usbExists && FilesEqual(bundledUsb, sysUsbDst);

        return EvaluateNeedsDriverUpdate(
            legacyPresent, serviceInstalled, isForeign, bundledOk, monMatches, usbExists, usbMatches);
    }

    public static (bool Success, string Message) InstallSignedDrivers(string driversDir)
    {
        if (!OperatingSystem.IsWindows())
            return (false, "Only supported on Windows.");
        if (!Environment.Is64BitProcess)
            return (false, "64-bit process is required for VBoxUSB driver installation.");

        var legacy = LegacyUsbipdRemover.Remove();
        if (!legacy.Success)
            return (false, legacy.Message);
        if (legacy.RebootRequired)
            return (false, RebootRequiredMessage);

        string sysDst = Path.Combine(Environment.SystemDirectory, "drivers", "VBoxUSBMon.sys");
        string stagingDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            "Temp",
            $"usbanywhere_drv_{Guid.NewGuid():N}");

        try
        {
            // Anti-TOCTOU: copy all 4 signed files into an admin-only staging folder and verify those copies.
            Directory.CreateDirectory(stagingDir);
            foreach (string fileName in PinnedDriverHashes.Keys)
            {
                string src = Path.Combine(driversDir, fileName);
                if (!File.Exists(src))
                    return (false, $"Missing signed driver file: {fileName}");
                File.Copy(src, Path.Combine(stagingDir, fileName), overwrite: true);
            }

            var integrity = VerifyBundledDriversIntegrity(stagingDir);
            if (!integrity.AllValid)
                return (false, $"Driver integrity check failed: {string.Join("; ", integrity.Errors)}");

            string infPath = Path.Combine(stagingDir, "VBoxUSB.inf");
            string sysSrc = Path.Combine(stagingDir, "VBoxUSBMon.sys");

            int pnpExit = RunPnputil(new[] { "/add-driver", infPath, "/install" });
            if (pnpExit != 0 && pnpExit != 3010)
                return (false, $"pnputil failed installing VBoxUSB.inf (exit {pnpExit}).");

            IntPtr scm = OpenSCManagerW(null, null, SC_MANAGER_CONNECT | SC_MANAGER_CREATE_SERVICE);
            if (scm == IntPtr.Zero)
                return (false, $"OpenSCManagerW failed (Win32 {Marshal.GetLastWin32Error()}).");

            try
            {
                IntPtr existingSvc = OpenServiceW(scm, VBoxUsbMonServiceName, SERVICE_QUERY_CONFIG | SERVICE_QUERY_STATUS | SERVICE_START);
                if (existingSvc != IntPtr.Zero)
                {
                    try
                    {
                        string? existingBin = TryGetServiceBinaryPath(existingSvc);
                        bool isForeign = IsForeignVirtualBoxPath(existingBin, sysDst);
                        if (!isForeign)
                        {
                            try
                            {
                                if (!File.Exists(sysDst) || !FilesEqual(sysSrc, sysDst))
                                    File.Copy(sysSrc, sysDst, overwrite: true);
                            }
                            catch (IOException) when (IsVBoxUsbMonServiceRunning())
                            {
                                // Driver is already loaded in memory; continue and reuse active service.
                            }
                            catch (Exception ex)
                            {
                                return (false, $"Failed copying VBoxUSBMon.sys: {ex.Message}");
                            }
                        }

                        if (!StartServiceW(existingSvc, 0, null))
                        {
                            int startErr = Marshal.GetLastWin32Error();
                            if (startErr != ERROR_SERVICE_ALREADY_RUNNING)
                                return (false, $"StartServiceW failed (Win32 {startErr}).");
                        }

                        return isForeign
                            ? (true, "Reused existing VirtualBox VBoxUSBMon service without modifying it.")
                            : (true, "Signed VBoxUSB & VBoxUSBMon drivers verified and started.");
                    }
                    finally { CloseServiceHandle(existingSvc); }
                }

                try
                {
                    if (!File.Exists(sysDst) || !FilesEqual(sysSrc, sysDst))
                        File.Copy(sysSrc, sysDst, overwrite: true);
                }
                catch (Exception ex)
                {
                    return (false, $"Failed copying VBoxUSBMon.sys: {ex.Message}");
                }

                IntPtr svc = CreateServiceW(
                    scm,
                    VBoxUsbMonServiceName,
                    "VirtualBox USB Monitor Service",
                    SERVICE_QUERY_STATUS | SERVICE_START,
                    SERVICE_KERNEL_DRIVER,
                    SERVICE_DEMAND_START,
                    SERVICE_ERROR_NORMAL,
                    sysDst,
                    null, IntPtr.Zero, null, null, null);

                if (svc == IntPtr.Zero)
                    return (false, $"CreateServiceW failed (Win32 {Marshal.GetLastWin32Error()}).");

                try
                {
                    if (!StartServiceW(svc, 0, null))
                    {
                        int startErr = Marshal.GetLastWin32Error();
                        if (startErr != ERROR_SERVICE_ALREADY_RUNNING)
                            return (false, $"StartServiceW failed (Win32 {startErr}).");
                    }
                }
                finally { CloseServiceHandle(svc); }
            }
            finally { CloseServiceHandle(scm); }

            return (true, "Signed VBoxUSB & VBoxUSBMon drivers installed and started.");
        }
        finally
        {
            try { if (Directory.Exists(stagingDir)) Directory.Delete(stagingDir, recursive: true); } catch { }
        }
    }

    public static (bool Success, string Message) UninstallVBoxUsbMonService()
    {
        if (!OperatingSystem.IsWindows())
            return (false, "Only supported on Windows.");

        IntPtr scm = OpenSCManagerW(null, null, SC_MANAGER_CONNECT);
        if (scm == IntPtr.Zero)
            return (false, $"OpenSCManagerW failed (Win32 {Marshal.GetLastWin32Error()}).");

        try
        {
            IntPtr svc = OpenServiceW(scm, VBoxUsbMonServiceName, SERVICE_QUERY_CONFIG | SERVICE_QUERY_STATUS | SERVICE_STOP | DELETE);
            if (svc == IntPtr.Zero)
                return (true, "VBoxUSBMon service is not installed.");

            try
            {
                string sysDst = Path.Combine(Environment.SystemDirectory, "drivers", "VBoxUSBMon.sys");
                string? existingBin = TryGetServiceBinaryPath(svc);
                if (IsForeignVirtualBoxPath(existingBin, sysDst))
                    return (true, "Preserved existing VirtualBox VBoxUSBMon service.");

                ControlService(svc, SERVICE_CONTROL_STOP, out _);
                if (!DeleteService(svc))
                    return (false, $"DeleteService failed (Win32 {Marshal.GetLastWin32Error()}).");
                return (true, "VBoxUSBMon service stopped and removed.");
            }
            finally { CloseServiceHandle(svc); }
        }
        finally { CloseServiceHandle(scm); }
    }

    /// <summary>
    /// Deletes the monitor service usbipd-win may leave behind. Returns false when Windows keeps it until the next
    /// restart (driver still loaded). The service of a real VirtualBox installation is never touched.
    /// </summary>
    public static bool RemoveLegacyMonitorService()
    {
        for (int attempt = 0; attempt < 20; attempt++)
        {
            IntPtr scm = OpenSCManagerW(null, null, SC_MANAGER_CONNECT);
            if (scm == IntPtr.Zero) return false;
            try
            {
                IntPtr svc = OpenServiceW(scm, VBoxUsbMonServiceName, SERVICE_QUERY_CONFIG | SERVICE_QUERY_STATUS | SERVICE_STOP | DELETE);
                if (svc == IntPtr.Zero)
                    return Marshal.GetLastWin32Error() == ERROR_SERVICE_DOES_NOT_EXIST;
                try
                {
                    if (!IsUsbipdWinPath(TryGetServiceBinaryPath(svc))) return true;
                    ControlService(svc, SERVICE_CONTROL_STOP, out _);
                    DeleteService(svc);
                }
                finally { CloseServiceHandle(svc); }
            }
            finally { CloseServiceHandle(scm); }
            System.Threading.Thread.Sleep(250);
        }
        return false;
    }

    /// <summary>True when a leftover VBoxUSBMon service still points inside usbipd-win.</summary>
    public static bool IsLegacyUsbipdMonitorPresent()
    {
        if (!OperatingSystem.IsWindows()) return false;
        IntPtr scm = OpenSCManagerW(null, null, SC_MANAGER_CONNECT);
        if (scm == IntPtr.Zero) return false;
        try
        {
            IntPtr svc = OpenServiceW(scm, VBoxUsbMonServiceName, SERVICE_QUERY_CONFIG);
            if (svc == IntPtr.Zero) return false;
            try
            {
                return IsUsbipdWinPath(TryGetServiceBinaryPath(svc));
            }
            finally { CloseServiceHandle(svc); }
        }
        finally { CloseServiceHandle(scm); }
    }

    /// <summary>
    /// Disables and stops legacy usbipd, then attempts to stop usbipd-win's VBoxUSBMon within stopWaitMs.
    /// Returns false if VBoxUSBMon remains RUNNING or STOP_PENDING so callers request a reboot instead of
    /// hanging msiexec for minutes with Error 1921.
    /// </summary>
    public static bool PrepareLegacyServicesForUninstall(int stopWaitMs = 5000)
    {
        if (!OperatingSystem.IsWindows()) return true;
        IntPtr scm = OpenSCManagerW(null, null, SC_MANAGER_CONNECT);
        if (scm == IntPtr.Zero) return true;
        try
        {
            IntPtr usbipdSvc = OpenServiceW(scm, LegacyUsbipdServiceName, SERVICE_CHANGE_CONFIG | SERVICE_STOP | SERVICE_QUERY_STATUS);
            if (usbipdSvc != IntPtr.Zero)
            {
                try
                {
                    ChangeServiceConfigW(
                        usbipdSvc,
                        SERVICE_NO_CHANGE,
                        SERVICE_DISABLED,
                        SERVICE_NO_CHANGE,
                        null, null, IntPtr.Zero, null, null, null, null);
                    ControlService(usbipdSvc, SERVICE_CONTROL_STOP, out _);
                    WaitForServiceState(usbipdSvc, SERVICE_STOPPED, stopWaitMs, 200);
                }
                finally { CloseServiceHandle(usbipdSvc); }
            }

            IntPtr monSvc = OpenServiceW(scm, VBoxUsbMonServiceName, SERVICE_QUERY_CONFIG | SERVICE_QUERY_STATUS | SERVICE_STOP);
            if (monSvc == IntPtr.Zero)
                return true;
            try
            {
                if (!IsUsbipdWinPath(TryGetServiceBinaryPath(monSvc)))
                    return true;
                if (QueryServiceStatus(monSvc, out var status) && status.dwCurrentState == SERVICE_STOPPED)
                    return true;
                ControlService(monSvc, SERVICE_CONTROL_STOP, out _);
                return WaitForServiceState(monSvc, SERVICE_STOPPED, stopWaitMs, 250);
            }
            finally { CloseServiceHandle(monSvc); }
        }
        finally { CloseServiceHandle(scm); }
    }

    private static bool WaitForServiceState(IntPtr svc, uint desiredState, int timeoutMs, int pollMs)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (true)
        {
            if (QueryServiceStatus(svc, out var status) && status.dwCurrentState == desiredState)
                return true;
            if (DateTime.UtcNow >= deadline)
                return false;
            System.Threading.Thread.Sleep(pollMs);
        }
    }

    public static bool IsUsbipdWinPath(string? binaryPath) =>
        binaryPath != null && binaryPath.Contains(@"\usbipd-win\", StringComparison.OrdinalIgnoreCase);

    private static bool IsForeignVirtualBoxPath(string? binaryPath, string expectedSysPath)
    {
        if (string.IsNullOrWhiteSpace(binaryPath))
            return false;
        string normalized = binaryPath.Trim().Trim('"');
        if (normalized.Contains("VirtualBox", StringComparison.OrdinalIgnoreCase))
            return true;
        return !normalized.EndsWith(@"\drivers\VBoxUSBMon.sys", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(normalized, expectedSysPath, StringComparison.OrdinalIgnoreCase);
    }

    private static string? TryGetServiceBinaryPath(IntPtr svc)
    {
        QueryServiceConfigW(svc, IntPtr.Zero, 0, out uint needed);
        if (needed == 0 || needed > 32768)
            return null;
        IntPtr buf = Marshal.AllocHGlobal((int)needed);
        try
        {
            if (!QueryServiceConfigW(svc, buf, needed, out _))
                return null;
            var cfg = Marshal.PtrToStructure<QUERY_SERVICE_CONFIGW>(buf);
            return cfg.lpBinaryPathName != IntPtr.Zero ? Marshal.PtrToStringUni(cfg.lpBinaryPathName) : null;
        }
        finally
        {
            Marshal.FreeHGlobal(buf);
        }
    }

    private static bool FilesEqual(string pathA, string pathB)
    {
        using var sha = SHA256.Create();
        using var sA = File.OpenRead(pathA);
        using var sB = File.OpenRead(pathB);
        var hA = sha.ComputeHash(sA);
        sha.Initialize();
        var hB = sha.ComputeHash(sB);
        return hA.AsSpan().SequenceEqual(hB);
    }

    private static int RunPnputil(string[] args)
    {
        string exe = Path.Combine(Environment.SystemDirectory, "pnputil.exe");
        if (!File.Exists(exe))
            return -1;
        var psi = new ProcessStartInfo
        {
            FileName = exe,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var proc = Process.Start(psi);
        if (proc == null) return -1;
        if (!proc.WaitForExit(30000))
        {
            try { proc.Kill(entireProcessTree: true); } catch { }
            return -1;
        }
        return proc.ExitCode;
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    private static extern IntPtr OpenSCManagerW(string? lpMachineName, string? lpDatabaseName, uint dwDesiredAccess);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    private static extern IntPtr OpenServiceW(IntPtr hSCManager, string lpServiceName, uint dwDesiredAccess);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    private static extern IntPtr CreateServiceW(
        IntPtr hSCManager,
        string lpServiceName,
        string lpDisplayName,
        uint dwDesiredAccess,
        uint dwServiceType,
        uint dwStartType,
        uint dwErrorControl,
        string lpBinaryPathName,
        string? lpLoadOrderGroup,
        IntPtr lpdwTagId,
        string? lpDependencies,
        string? lpServiceStartName,
        string? lpPassword);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool StartServiceW(IntPtr hService, uint dwNumServiceArgs, string[]? lpServiceArgVectors);

    [DllImport("advapi32.dll", SetLastError = true, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ControlService(IntPtr hService, uint dwControl, out SERVICE_STATUS lpServiceStatus);

    [DllImport("advapi32.dll", SetLastError = true, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteService(IntPtr hService);

    [DllImport("advapi32.dll", SetLastError = true, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryServiceStatus(IntPtr hService, out SERVICE_STATUS lpServiceStatus);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryServiceConfigW(
        IntPtr hService,
        IntPtr lpServiceConfig,
        uint cbBufSize,
        out uint pcbBytesNeeded);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ChangeServiceConfigW(
        IntPtr hService,
        uint dwServiceType,
        uint dwStartType,
        uint dwErrorControl,
        string? lpBinaryPathName,
        string? lpLoadOrderGroup,
        IntPtr lpdwTagId,
        string? lpDependencies,
        string? lpServiceStartName,
        string? lpPassword,
        string? lpDisplayName);

    [DllImport("advapi32.dll", SetLastError = true, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseServiceHandle(IntPtr hSCObject);
}
