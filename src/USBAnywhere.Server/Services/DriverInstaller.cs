/*
 * USBAnywhere Server - Driver Installation Module
 * Copyright (c) 2025-2026 oscarlosu-lab - https://github.com/oscarlosu-lab/USBAnywhere-Server
 * GPL v3 License
 */

using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Security.Principal;
using Microsoft.Win32;

namespace USBAnywhere.Server.Services;

/// <summary>
/// Installs and removes the signed USB capture drivers used by the built-in server
/// </summary>
public class DriverInstaller
{
    public event EventHandler<string>? LogMessage;

    /// <summary>Set when Windows must restart before the new drivers can load.</summary>
    public bool RebootRequired { get; private set; }

    /// <summary>True when the drivers are ours to use and match the bundled signed binaries.</summary>
    public bool IsReady() => IsUsbipdInstalled() && !LegacyUsbipdRemover.IsInstalled() && !NeedsDriverUpdate();

    public bool NeedsDriverUpdate() =>
        NativeVBoxDriverInstaller.NeedsDriverUpdate(
            Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "drivers"));

    public bool IsUsbipdInstalled() =>
        NativeVBoxDriverInstaller.IsVBoxUsbMonServiceInstalled() ||
        NativeVBoxDriverInstaller.IsVBoxUsbMonReachable();

    public static (Version? DriverVersion, bool IsAffectedByVBox722Bsod, string? Advisory) EvaluateVBoxUsbDriverInf(string? infContent)
    {
        if (string.IsNullOrWhiteSpace(infContent))
            return (null, false, null);

        var m = System.Text.RegularExpressions.Regex.Match(
            infContent,
            @"DriverVer\s*=\s*\d{2}/\d{2}/\d{4}\s*,\s*([0-9]+\.[0-9]+\.[0-9]+(?:\.[0-9]+)?)",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        if (!m.Success || !Version.TryParse(m.Groups[1].Value, out var ver))
            return (null, false, null);

        bool affected = ver < new Version(7, 2, 14);
        string? advisory = affected
            ? $"VBoxUSB.inf version {ver} is older than 7.2.14 and may trigger Win11 BSODs; update VirtualBox USB drivers to >= 7.2.14."
            : null;
        return (ver, affected, advisory);
    }

    public static string? GetInstalledUsbipdPath()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\usbipd-win");
            using var devices = key?.OpenSubKey("Devices");
            var folder = key?.GetValue("APPLICATIONFOLDER") as string;
            return ResolveInstalledUsbipdPath(
                hasDevicesSubkey: devices != null,
                applicationFolder: folder,
                programFilesFolder: Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                fileExists: File.Exists);
        }
        catch
        {
            return null;
        }
    }

    public static string? ResolveInstalledUsbipdPath(
        bool hasDevicesSubkey,
        string? applicationFolder,
        string programFilesFolder,
        Func<string, bool> fileExists)
    {
        if (!hasDevicesSubkey)
        {
            return null;
        }

        var folder = string.IsNullOrWhiteSpace(applicationFolder)
            ? Path.Combine(programFilesFolder, "usbipd-win")
            : applicationFolder.Trim();

        var path = Path.Combine(folder, "usbipd.exe");
        return Path.IsPathFullyQualified(path) && fileExists(path) ? path : null;
    }

    public bool IsRunningAsAdmin()
    {
        using var identity = WindowsIdentity.GetCurrent();
        var principal = new WindowsPrincipal(identity);
        return principal.IsInRole(WindowsBuiltInRole.Administrator);
    }

    public async Task<bool> InstallUsbipdAsync()
    {
        var driversDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "drivers");
        var infPath = Path.Combine(driversDir, "VBoxUSB.inf");

        if (!File.Exists(infPath))
        {
            Log("❌ Signed VBoxUSB.inf driver not found in drivers folder");
            return false;
        }

        try
        {
            var adv = EvaluateVBoxUsbDriverInf(File.ReadAllText(infPath));
            if (!string.IsNullOrWhiteSpace(adv.Advisory))
                Log($"⚠️ {adv.Advisory}");
        }
        catch { }

        Log("📦 Installing signed VBoxUSB kernel drivers (native Win32 SCM/PnP)...");

        try
        {
            if (IsRunningAsAdmin())
            {
                var (ok, msg) = await Task.Run(() => NativeVBoxDriverInstaller.InstallSignedDrivers(driversDir));
                RebootRequired = msg == NativeVBoxDriverInstaller.RebootRequiredMessage;
                Log(ok ? $"✅ {msg}" : $"❌ {msg}");
                return ok;
            }

            var exePath = Environment.ProcessPath;
            if (string.IsNullOrEmpty(exePath)) return false;

            var psi = new ProcessStartInfo
            {
                FileName = exePath,
                Arguments = "--install-vbox-drivers",
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden
            };

            using var process = Process.Start(psi);
            if (process == null) return false;
            await process.WaitForExitAsync();

            if (process.ExitCode == 0)
            {
                Log("✅ Signed VBoxUSB kernel drivers installed and started!");
                return true;
            }

            RebootRequired = process.ExitCode == NativeVBoxDriverInstaller.RebootRequiredExitCode;
            Log($"❌ Driver installation failed with exit code: {process.ExitCode}");
            return false;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            Log("⚠️ Administrator elevation cancelled by user");
            return false;
        }
        catch (Exception ex)
        {
            Log($"❌ Installation error: {ex.Message}");
            return false;
        }
    }

    private void Log(string message) =>
        LogMessage?.Invoke(this, message);

    public async Task<bool> UninstallUsbipdAsync()
    {
        Log("🗑️ Removing VBoxUSBMon driver service...");

        try
        {
            if (IsRunningAsAdmin())
            {
                var (ok, msg) = await Task.Run(() => NativeVBoxDriverInstaller.UninstallVBoxUsbMonService());
                Log(ok ? $"✅ {msg}" : $"❌ {msg}");
                return ok;
            }

            var exePath = Environment.ProcessPath;
            if (string.IsNullOrEmpty(exePath)) return false;

            var psi = new ProcessStartInfo
            {
                FileName = exePath,
                Arguments = "--uninstall-vbox-drivers",
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden
            };

            using var process = Process.Start(psi);
            if (process == null) return false;
            await process.WaitForExitAsync();

            if (process.ExitCode == 0)
            {
                Log("✅ VBoxUSBMon driver service removed.");
                return true;
            }
            return false;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            Log("⚠️ Administrator elevation cancelled by user");
            return false;
        }
        catch (Exception ex)
        {
            Log($"❌ Uninstall failed: {ex.Message}");
            return false;
        }
    }
}
