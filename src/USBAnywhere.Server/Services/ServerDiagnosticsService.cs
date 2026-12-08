// ─────────────────────────────────────────────────────────────────────────────
// USBAnywhere Server - Diagnostic Bundle Exporter
// Copyright (c) 2025-2026 oscarlosu-lab - https://github.com/oscarlosu-lab/USBAnywhere-Server
// Licensed under GPL v3
// ─────────────────────────────────────────────────────────────────────────────

using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Text;
using USBAnywhere.Server.Models;

namespace USBAnywhere.Server.Services;

public static class ServerDiagnosticsService
{
    public static string GetDefaultDiagnosticZipPath(string? preferredDirectory = null)
    {
        string? dir = !string.IsNullOrWhiteSpace(preferredDirectory) ? preferredDirectory : null;
        if (string.IsNullOrWhiteSpace(dir))
        {
            string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            dir = !string.IsNullOrWhiteSpace(desktop) && Directory.Exists(desktop)
                ? desktop
                : Path.GetTempPath();
        }
        return Path.Combine(dir, $"USBAnywhere_Server_Diagnostics_{DateTime.Now:yyyyMMdd_HHmmss}.zip");
    }

    public static string ExportDiagnosticBundle(
        string? outputZipPath = null,
        IEnumerable<string>? recentUiLogs = null,
        string? primaryIp = null,
        IReadOnlyList<LocalUsbDevice>? devices = null,
        AppSettings? settings = null,
        string? logsDirectory = null,
        string? appVersion = null,
        string? pathDiagnosticsText = null,
        string? usbipdRawList = null)
    {
        string targetZip = string.IsNullOrWhiteSpace(outputZipPath)
            ? GetDefaultDiagnosticZipPath()
            : outputZipPath;

        string? parentDir = Path.GetDirectoryName(targetZip);
        if (!string.IsNullOrEmpty(parentDir))
            Directory.CreateDirectory(parentDir);

        string staging = Path.Combine(Path.GetTempPath(), $"USBAnywhere_srv_diag_{Guid.NewGuid():N}");
        Directory.CreateDirectory(staging);

        try
        {
            string resolvedVersion = string.IsNullOrWhiteSpace(appVersion)
                ? (typeof(ServerDiagnosticsService).Assembly.GetName().Version?.ToString(3) ?? "unknown")
                : appVersion;
            string resolvedLogsDir = !string.IsNullOrWhiteSpace(logsDirectory)
                ? logsDirectory
                : PathService.LogPath;

            var sb = new StringBuilder();
            sb.AppendLine($"=== USBAnywhere Server Diagnostic Report ({DateTimeOffset.Now:O}) ===");
            sb.AppendLine($"Version: {resolvedVersion}");
            sb.AppendLine($"OS: {Environment.OSVersion} ({(Environment.Is64BitOperatingSystem ? "64-bit" : "32-bit")})");
            sb.AppendLine($"Primary IP: {(string.IsNullOrWhiteSpace(primaryIp) ? "unknown" : primaryIp)}");
            sb.AppendLine($"Logs Directory: {resolvedLogsDir}");
            sb.AppendLine();
            sb.AppendLine(string.IsNullOrWhiteSpace(pathDiagnosticsText)
                ? PathService.GetDiagnosticReport()
                : pathDiagnosticsText);
            sb.AppendLine();

            if (settings != null)
            {
                sb.AppendLine("Settings (Redacted):");
                sb.AppendLine($"  AutoBindEnabled: {settings.AutoBindEnabled}");
                sb.AppendLine($"  AutoBindDevicesCount: {settings.AutoBindDevices?.Count ?? 0}");
                sb.AppendLine($"  AutoUnbindOnDisconnect: {settings.AutoUnbindOnDisconnect}");
                sb.AppendLine($"  BindAddress: {(string.IsNullOrWhiteSpace(settings.BindAddress) ? "0.0.0.0" : settings.BindAddress)}");
                sb.AppendLine($"  TlsTunnelEnabled: {settings.TlsTunnelEnabled}");
                sb.AppendLine($"  TlsPort: {settings.TlsPort}");
                sb.AppendLine($"  EnforceSessionIsolation: {settings.EnforceSessionIsolation}");
                sb.AppendLine($"  WhitelistEnabled: {settings.WhitelistEnabled}");
                sb.AppendLine($"  WhitelistedIPsCount: {settings.WhitelistedIPs?.Count ?? 0}");
                sb.AppendLine($"  RequirePIN: {settings.RequirePIN}");
                sb.AppendLine($"  HasControlToken: {!string.IsNullOrWhiteSpace(settings.ControlToken)}");
                sb.AppendLine($"  HasWebhook: {!string.IsNullOrWhiteSpace(settings.WebhookUrl)}");
                sb.AppendLine();
            }

            sb.AppendLine($"Devices: {devices?.Count ?? 0}");
            if (devices != null)
            {
                foreach (var d in devices)
                {
                    sb.AppendLine($"  {d.BusId} [{d.VidPid}] {d.Description} | Status={d.Status} | Exported={d.IsExported} | Rev={d.Revision}");
                }
            }
            sb.AppendLine();

            if (recentUiLogs != null)
            {
                File.WriteAllText(
                    Path.Combine(staging, "ui_activity.log"),
                    string.Join(Environment.NewLine, recentUiLogs),
                    new UTF8Encoding(false));
            }

            if (!string.IsNullOrWhiteSpace(usbipdRawList))
            {
                File.WriteAllText(
                    Path.Combine(staging, "usbipd_list.txt"),
                    usbipdRawList,
                    new UTF8Encoding(false));
            }

            var includedLogs = new List<string>();
            var copyWarnings = new List<string>();
            if (Directory.Exists(resolvedLogsDir))
            {
                foreach (string logFile in Directory.GetFiles(resolvedLogsDir, "*.log").OrderByDescending(File.GetLastWriteTimeUtc).Take(3))
                {
                    string fileName = Path.GetFileName(logFile);
                    try
                    {
                        CopyFileShared(logFile, Path.Combine(staging, fileName));
                        includedLogs.Add(fileName);
                    }
                    catch (Exception ex)
                    {
                        copyWarnings.Add($"{fileName}: {ex.Message}");
                    }
                }
            }

            sb.AppendLine($"Included Log Files: {(includedLogs.Count > 0 ? string.Join(", ", includedLogs) : "none")}");
            if (copyWarnings.Count > 0)
            {
                sb.AppendLine("Log Copy Warnings:");
                foreach (string w in copyWarnings)
                    sb.AppendLine($"  {w}");
            }

            File.WriteAllText(Path.Combine(staging, "summary.txt"), sb.ToString(), new UTF8Encoding(false));

            if (File.Exists(targetZip))
                File.Delete(targetZip);
            ZipFile.CreateFromDirectory(staging, targetZip);
            return targetZip;
        }
        finally
        {
            try { if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true); } catch { }
        }
    }

    public static async Task<string?> TryCaptureUsbipdListAsync(CancellationToken ct = default)
    {
        try
        {
            string programFilesPath = @"C:\Program Files\usbipd-win\usbipd.exe";
            string exe = File.Exists(programFilesPath) ? programFilesPath : "usbipd";
            var psi = new ProcessStartInfo
            {
                FileName = exe,
                Arguments = "list",
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            using var proc = Process.Start(psi);
            if (proc == null)
                return null;

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(3000);
            string stdout = await proc.StandardOutput.ReadToEndAsync(timeoutCts.Token);
            string stderr = await proc.StandardError.ReadToEndAsync(timeoutCts.Token);
            await proc.WaitForExitAsync(timeoutCts.Token);
            string combined = string.IsNullOrWhiteSpace(stderr) ? stdout : $"{stdout}\n[stderr]\n{stderr}";
            return string.IsNullOrWhiteSpace(combined) ? null : combined.Trim();
        }
        catch
        {
            return null;
        }
    }

    private static void CopyFileShared(string sourcePath, string destinationPath)
    {
        using var src = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var dst = new FileStream(destinationPath, FileMode.Create, FileAccess.Write, FileShare.None);
        src.CopyTo(dst);
    }
}
