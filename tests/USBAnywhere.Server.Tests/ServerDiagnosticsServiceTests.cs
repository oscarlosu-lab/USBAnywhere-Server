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
                byte[] bytes = new UTF8Encoding(false).GetBytes("[12:00:00.000] [INFO] Server active\n");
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
                    recentUiLogs: new[] { "ui line 1" },
                    primaryIp: "198.51.100.50",
                    devices: devices,
                    settings: settings,
                    logsDirectory: tempRoot,
                    appVersion: "3.5.5",
                    pathDiagnosticsText: "Mode: Portable",
                    usbipdRawList: "BUSID  VID:PID  DEVICE");

                Assert.True(File.Exists(created));
            }

            using var zip = ZipFile.OpenRead(outZip);
            Assert.NotNull(zip.GetEntry("summary.txt"));
            Assert.NotNull(zip.GetEntry("ui_activity.log"));
            Assert.NotNull(zip.GetEntry("usbipd_list.txt"));
            Assert.NotNull(zip.GetEntry("usbanywhere-server_test.log"));

            using var sr = new StreamReader(zip.GetEntry("summary.txt")!.Open(), Encoding.UTF8);
            string summary = sr.ReadToEnd();
            Assert.Contains("3.5.5", summary);
            Assert.Contains("HasControlToken: True", summary);
            Assert.Contains("HasWebhook: True", summary);
            Assert.DoesNotContain("9876", summary);
            Assert.DoesNotContain("SUPER_SECRET_TOKEN_XYZ", summary);
            Assert.DoesNotContain("https://hooks.example.com/secret", summary);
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
}
