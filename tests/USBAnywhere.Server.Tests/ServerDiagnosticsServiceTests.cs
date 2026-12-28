using System.IO;
using System.IO.Compression;
using System.Text;
using USBAnywhere.Server.Models;
using USBAnywhere.Server.Services;
using Xunit;

namespace USBAnywhere.Server.Tests;

public class ServerDiagnosticsServiceTests
{
    [Fact]
    public void ExportDiagnosticBundle_CreatesValidZip_IncludesLockedLog_AndRedactsSecrets()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), $"USBAnywhere_SrvDiagTest_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);
        string lockedLog = Path.Combine(tempRoot, "usbanywhere-server_test.log");
        string outZip = Path.Combine(tempRoot, "server_diag.zip");

        try
        {
            using (var lockWriter = new FileStream(lockedLog, FileMode.Create, FileAccess.Write, FileShare.ReadWrite))
            {
                byte[] bytes = new UTF8Encoding(false).GetBytes("[12:00:00.000] [INFO] Server active 192.168.1.47 C:\\Users\\alice\\logs Authorization: Bearer SECRET_JWT\n");
                lockWriter.Write(bytes, 0, bytes.Length);
                lockWriter.Flush();

                var settings = new AppSettings
                {
                    PIN = "9876",
                    ControlToken = "SUPER_SECRET_TOKEN_XYZ",
                    WebhookUrl = "https://hooks.example.com/secret",
                    TlsTunnelEnabled = true,
                    TlsPort = 3243
                };

                var devices = new List<LocalUsbDevice>
                {
                    new()
                    {
                        BusId = "1-2",
                        VendorId = 0x34A4,
                        ProductId = 0x0001,
                        Description = "Pimax Dream Air",
                        Status = "Shared",
                        IsExported = true
                    }
                };

                string created = ServerDiagnosticsService.ExportDiagnosticBundle(
                    outputZipPath: outZip,
                    recentUiLogs: new[] { "ui line 1 192.168.1.47 Authorization: Bearer SECRET_JWT" },
                    primaryIp: "192.168.1.47",
                    devices: devices,
                    settings: settings,
                    logsDirectory: tempRoot,
                    appVersion: "3.5.8",
                    pathDiagnosticsText: @"Mode: Portable C:\Users\alice\app",
                    usbipdRawList: "BUSID  VID:PID  DEVICE");

                Assert.True(File.Exists(created));
            }

            using var zip = ZipFile.OpenRead(outZip);
            Assert.NotNull(zip.GetEntry("summary.txt"));
            Assert.NotNull(zip.GetEntry("ui_activity.log"));
            Assert.NotNull(zip.GetEntry("usbipd_list.txt"));
            Assert.NotNull(zip.GetEntry("usbanywhere-server_test.log"));

            foreach (string entryName in new[] { "summary.txt", "ui_activity.log", "usbanywhere-server_test.log" })
            {
                using var srEntry = new StreamReader(zip.GetEntry(entryName)!.Open(), Encoding.UTF8);
                string text = srEntry.ReadToEnd();
                Assert.DoesNotContain("192.168.1.47", text);
                Assert.DoesNotContain("alice", text);
                Assert.DoesNotContain("SECRET_JWT", text);
                Assert.DoesNotContain("9876", text);
                Assert.DoesNotContain("SUPER_SECRET_TOKEN_XYZ", text);
                Assert.DoesNotContain("https://hooks.example.com/secret", text);
            }

            using var sr = new StreamReader(zip.GetEntry("summary.txt")!.Open(), Encoding.UTF8);
            string summary = sr.ReadToEnd();
            Assert.Contains("3.5.8", summary);
            Assert.Contains("HasControlToken: True", summary);
            Assert.Contains("HasWebhook: True", summary);
        }
        finally
        {
            if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Fact]
    public void GetDefaultDiagnosticZipPath_UsesExpectedPrefix()
    {
        string path = ServerDiagnosticsService.GetDefaultDiagnosticZipPath(Path.GetTempPath());
        Assert.EndsWith(".zip", path);
        Assert.StartsWith("USBAnywhere_Server_Diagnostics_", Path.GetFileName(path));
    }

    [Theory]
    [InlineData("es", "btn_export_log")]
    [InlineData("es", "tooltip_export_log")]
    [InlineData("es", "log_diagnostics_exported")]
    [InlineData("es", "diag_export_title")]
    [InlineData("es", "diag_export_prompt")]
    [InlineData("es", "diag_export_failed")]
    [InlineData("es", "diag_quick_export_footer")]
    [InlineData("en", "btn_export_log")]
    [InlineData("en", "tooltip_export_log")]
    [InlineData("en", "log_diagnostics_exported")]
    [InlineData("en", "diag_export_title")]
    [InlineData("en", "diag_export_prompt")]
    [InlineData("en", "diag_export_failed")]
    [InlineData("en", "diag_quick_export_footer")]
    public void LocalizationService_ServerDiagnosticKeys_ExistInBothLanguages(string lang, string key)
    {
        var loc = new LocalizationService();
        string val = loc.GetText(key, lang);
        Assert.NotEqual(key, val);
        Assert.False(string.IsNullOrWhiteSpace(val));
    }

    [Fact]
    public void BuildRedactedMarkdownReport_RedactsSerialsPathsLanIpsAndSecrets()
    {
        var devices = new List<LocalUsbDevice>
        {
            new()
            {
                BusId = "1-3",
                VendorId = 0x046D,
                ProductId = 0xC52B,
                Serial = "DEV123456789",
                Description = @"Mouse at C:\Users\alice\file",
                Status = "Shared"
            }
        };

        string md = ServerDiagnosticsService.BuildRedactedMarkdownReport(
            appName: "USBAnywhere Server",
            appVersion: "3.7.1",
            isPortableMode: true,
            driverStatusText: "Installed",
            devices: devices,
            settings: new AppSettings { PIN = "4321", ControlToken = "TOK999", WebhookUrl = "https://hooks.example.com/x" },
            recentUiLogs: new[] { "Connected 192.168.1.99 token=ABC123" });

        Assert.Contains("# USBAnywhere Server Diagnostic Report", md);
        Assert.Contains("DE****89", md);
        Assert.DoesNotContain("DEV123456789", md);
        Assert.DoesNotContain("192.168.1.99", md);
        Assert.DoesNotContain("alice", md);
        Assert.DoesNotContain("4321", md);
        Assert.DoesNotContain("TOK999", md);
        Assert.DoesNotContain("ABC123", md);
        Assert.DoesNotContain("https://hooks.example.com/x", md);
    }

    [Fact]
    public void BuildGitHubIssueUrl_IsValidAndBounded()
    {
        string url = ServerDiagnosticsService.BuildGitHubIssueUrl(
            "oscarlosu-lab/USBAnywhere-Server", "USBAnywhere Server", "3.7.1", new string('a', 4000));
        Assert.StartsWith("https://github.com/oscarlosu-lab/USBAnywhere-Server/issues/new?", url);
        Assert.True(url.Length < 1900);
    }
}
