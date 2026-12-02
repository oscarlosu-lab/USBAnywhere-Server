using System.IO;
using USBAnywhere.Server.Services;
using Xunit;

namespace USBAnywhere.Server.Tests;

public class AsInvokerElevationTests
{
    [Fact]
    public void AppManifest_DeclaresAsInvoker_NotRequireAdministrator()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        string? manifestPath = null;
        while (dir != null)
        {
            var candidate = Path.Combine(dir.FullName, "src", "USBAnywhere.Server", "app.manifest");
            if (File.Exists(candidate))
            {
                manifestPath = candidate;
                break;
            }
            dir = dir.Parent;
        }

        Assert.NotNull(manifestPath);
        var manifest = File.ReadAllText(manifestPath!);
        Assert.Contains("level=\"asInvoker\"", manifest);
        Assert.DoesNotContain("requireAdministrator", manifest);
    }

    [Fact]
    public void BuildAdminCommandStartInfo_WhenAdmin_UsesDirectNonShellExecution()
    {
        var psi = UsbipdService.BuildAdminCommandStartInfo("usbipd.exe", "bind --busid=1-1 --force", isAdmin: true);

        Assert.False(psi.UseShellExecute);
        Assert.True(psi.RedirectStandardError);
        Assert.True(psi.CreateNoWindow);
        Assert.Equal(string.Empty, psi.Verb);
    }

    [Fact]
    public void BuildAdminCommandStartInfo_WhenStandardUser_UsesRunAsShellExecute()
    {
        var psi = UsbipdService.BuildAdminCommandStartInfo("usbipd.exe", "bind --busid=1-1 --force", isAdmin: false);

        Assert.True(psi.UseShellExecute);
        Assert.Equal("runas", psi.Verb);
        Assert.Equal(System.Diagnostics.ProcessWindowStyle.Hidden, psi.WindowStyle);
        Assert.False(psi.RedirectStandardError);
    }

    [Fact]
    public void BuildNetshBatchScript_JoinsCommandsWithNewlines()
    {
        var script = FirewallService.BuildNetshBatchScript(new[]
        {
            "  advfirewall firewall delete rule name=\"Test\"  ",
            "",
            "advfirewall firewall add rule name=\"Test\" dir=in action=allow protocol=tcp localport=3240"
        });

        var expected = "advfirewall firewall delete rule name=\"Test\"" + Environment.NewLine
            + "advfirewall firewall add rule name=\"Test\" dir=in action=allow protocol=tcp localport=3240" + Environment.NewLine;
        Assert.Equal(expected, script);
    }

    [Theory]
    [InlineData("es")]
    [InlineData("en")]
    public void LocalizationService_HasAdminAndUserBadgeTooltips(string language)
    {
        var loc = new LocalizationService();
        var adminTip = loc.GetText("badge_admin_tooltip", language);
        var userTip = loc.GetText("badge_user_tooltip", language);

        Assert.False(string.IsNullOrWhiteSpace(adminTip));
        Assert.False(string.IsNullOrWhiteSpace(userTip));
        Assert.NotEqual("badge_admin_tooltip", adminTip);
        Assert.NotEqual("badge_user_tooltip", userTip);
    }
}
