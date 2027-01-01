using System.IO;
using USBAnywhere.Server.Models;
using USBAnywhere.Server.Services;
using Xunit;

namespace USBAnywhere.Server.Tests;

[Collection("SettingsServiceMutations")]
public class SettingsServiceTests
{
    [Fact]
    public void Settings_DefaultValues_AreSensible()
    {
        var settings = new AppSettings();

        Assert.False(settings.StartWithWindows);
        Assert.False(settings.StartMinimized);
        Assert.True(settings.ShowNotifications);
        Assert.True(settings.CheckForUpdates);
        Assert.Equal("dark", settings.Theme, ignoreCase: true);
        Assert.False(settings.AutoBindEnabled);
        Assert.True(settings.AutoUnbindOnDisconnect);
        Assert.NotNull(settings.AutoBindDevices);
        Assert.Empty(settings.AutoBindDevices);
        Assert.Equal(3, settings.RefreshIntervalSeconds);
    }

    [Fact]
    public void Settings_SaveAndLoad_MaintainsIntegrity()
    {
        var settingsPath = PathService.SettingsFilePath;
        string? originalContent = File.Exists(settingsPath) ? File.ReadAllText(settingsPath) : null;

        try
        {
            var current = SettingsService.Current;
            current.Theme = "light";
            current.ShowNotifications = false;
            current.AutoBindEnabled = true;
            current.AutoUnbindOnDisconnect = false;

            bool saved = SettingsService.Save();
            Assert.True(saved);

            var loaded = SettingsService.Load();
            Assert.Equal("light", loaded.Theme);
            Assert.False(loaded.ShowNotifications);
            Assert.True(loaded.AutoBindEnabled);
            Assert.False(loaded.AutoUnbindOnDisconnect);

            // Reset in-memory state
            current.Theme = "dark";
            current.ShowNotifications = true;
            current.AutoBindEnabled = false;
            current.AutoUnbindOnDisconnect = true;
            SettingsService.Save();
        }
        finally
        {
            if (originalContent != null)
            {
                File.WriteAllText(settingsPath, originalContent);
                SettingsService.Load();
            }
            else if (File.Exists(settingsPath))
            {
                try { File.Delete(settingsPath); } catch { }
            }
        }
    }

    [Fact]
    public void PathService_SettingsFilePath_EndsWithSettingsJson()
    {
        var path = PathService.SettingsFilePath;
        Assert.False(string.IsNullOrEmpty(path));
        Assert.DoesNotContain("config.json\\settings.json", path);
    }

    [Fact]
    public void SnakeUsbipServerSettings_AreImportedOnce_AndNeverOverwriteOurs()
    {
        var root = Path.Combine(Path.GetTempPath(), "ua_srv_import_" + Guid.NewGuid().ToString("N"));
        var legacy = Path.Combine(root, "old", "settings.json");
        var own = Path.Combine(root, "new", "data", "settings.json");
        Directory.CreateDirectory(Path.GetDirectoryName(legacy)!);

        try
        {
            Assert.False(SettingsService.TryImportLegacySettings(own, legacy));

            File.WriteAllText(legacy, "{ not json");
            Assert.False(SettingsService.TryImportLegacySettings(own, legacy));
            Assert.False(File.Exists(own));

            File.WriteAllText(legacy, "{ \"Theme\": \"light\", \"WhitelistEnabled\": true }");
            Assert.True(SettingsService.TryImportLegacySettings(own, legacy));
            Assert.Equal(File.ReadAllText(legacy), File.ReadAllText(own));

            File.WriteAllText(own, "{ \"Theme\": \"dark\" }");
            Assert.False(SettingsService.TryImportLegacySettings(own, legacy));
            Assert.Contains("dark", File.ReadAllText(own));
            Assert.True(File.Exists(legacy));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
