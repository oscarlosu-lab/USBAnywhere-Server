// USBAnywhere Server - Replaces a previous usbipd-win installation
// Copyright (c) 2025-2026 oscarlosu-lab - https://github.com/oscarlosu-lab/USBAnywhere-Server
// Licensed under GPL v3

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace USBAnywhere.Server.Services;

/// <summary>
/// usbipd-win owns TCP 3240 and the USB monitor driver, so it cannot run next to the built-in server.
/// Removal happens in the same elevated step that installs our drivers, after the user agrees.
/// </summary>
public static class LegacyUsbipdRemover
{
    private const string UninstallKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";
    private const int UninstallTimeoutMs = 180_000;

    public sealed record Steps(
        Func<string?> FindProductCode,
        Func<bool> ReleaseDevices,
        Func<string, int> Uninstall,
        Func<bool> RemoveLeftoverMonitor,
        Func<bool>? PrepareForUninstall = null);

    public static bool IsInstalled() => OperatingSystem.IsWindows() && FindProductCode() != null;

    /// <summary>Only the exact product, and only as an MSI: nothing else may ever be uninstalled from here.</summary>
    public static string? MatchProductCode(IEnumerable<(string KeyName, string? DisplayName, bool IsMsi)> entries) =>
        entries.FirstOrDefault(e =>
            e.IsMsi &&
            string.Equals(e.DisplayName?.Trim(), "usbipd-win", StringComparison.OrdinalIgnoreCase) &&
            Regex.IsMatch(e.KeyName, @"^\{[0-9A-Fa-f]{8}(-[0-9A-Fa-f]{4}){3}-[0-9A-Fa-f]{12}\}$")).KeyName;

    public static string? FindProductCode()
    {
        try
        {
            using var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var root = hklm.OpenSubKey(UninstallKey);
            if (root == null) return null;
            return MatchProductCode(root.GetSubKeyNames().Select(name =>
            {
                using var key = root.OpenSubKey(name);
                return (name, key?.GetValue("DisplayName") as string, key?.GetValue("WindowsInstaller") is 1);
            }).ToList());
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Must run elevated. Does nothing when usbipd-win is not installed.</summary>
    public static (bool Success, bool RebootRequired, string Message) Remove(Steps? steps = null)
    {
        bool usedDefaultSteps = steps == null;
        steps ??= new Steps(
            FindProductCode,
            ReleaseDevices,
            Uninstall,
            NativeVBoxDriverInstaller.RemoveLegacyMonitorService,
            () => NativeVBoxDriverInstaller.PrepareLegacyServicesForUninstall());

        string? productCode = steps.FindProductCode();
        if (productCode == null)
        {
            if (usedDefaultSteps && NativeVBoxDriverInstaller.IsLegacyUsbipdMonitorPresent())
            {
                if (!steps.PrepareForUninstall!())
                    return (true, true, NativeVBoxDriverInstaller.RebootRequiredMessage);
                bool cleanLeftover = steps.RemoveLeftoverMonitor();
                return (true, !cleanLeftover, "usbipd-win legacy monitor removed.");
            }
            return (true, false, "usbipd-win is not installed.");
        }

        // Best effort: gives force-bound devices back to their Windows driver before the tool disappears.
        steps.ReleaseDevices();

        // Fail fast to reboot if VBoxUSBMon stays STOP_PENDING instead of letting msiexec hang for minutes.
        if (steps.PrepareForUninstall != null && !steps.PrepareForUninstall())
            return (true, true, NativeVBoxDriverInstaller.RebootRequiredMessage);

        int exit = steps.Uninstall(productCode);
        if (exit != 0 && exit != 3010 && exit != 1605)
            return (false, false, $"usbipd-win could not be removed (msiexec exit {exit}).");

        bool clean = steps.RemoveLeftoverMonitor();
        return (true, exit == 3010 || !clean, "usbipd-win removed.");
    }

    private static bool ReleaseDevices()
    {
        string? exe = DriverInstaller.GetInstalledUsbipdPath();
        return exe != null && Run(exe, 30_000, "unbind", "--all") == 0;
    }

    private static int Uninstall(string productCode) =>
        Run(Path.Combine(Environment.SystemDirectory, "msiexec.exe"), UninstallTimeoutMs, "/x", productCode, "/qn", "/norestart");

    private static int Run(string exe, int timeoutMs, params string[] args)
    {
        try
        {
            var psi = new ProcessStartInfo { FileName = exe, UseShellExecute = false, CreateNoWindow = true };
            foreach (var a in args) psi.ArgumentList.Add(a);
            using var process = Process.Start(psi);
            // On timeout leave msiexec alone: killing it halfway would corrupt the installation.
            return process != null && process.WaitForExit(timeoutMs) ? process.ExitCode : -1;
        }
        catch
        {
            return -1;
        }
    }
}
