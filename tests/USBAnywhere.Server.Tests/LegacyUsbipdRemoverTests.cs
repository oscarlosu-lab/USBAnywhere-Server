using System.Collections.Generic;
using System.Linq;
using USBAnywhere.Server.Services;
using Xunit;

namespace USBAnywhere.Server.Tests;

public class LegacyUsbipdRemoverTests
{
    private const string Code = "{EA1D5623-E6A7-4E4A-9259-E39722050300}";

    [Fact]
    public void MatchProductCode_OnlyAcceptsTheExactMsiProduct()
    {
        Assert.Equal(Code, LegacyUsbipdRemover.MatchProductCode(new[]
        {
            ("Other", (string?)"Something", true), (Code, "usbipd-win", true)
        }));
        Assert.Null(LegacyUsbipdRemover.MatchProductCode(new[] { (Code, (string?)"My usbipd-win GUI", true) }));
        Assert.Null(LegacyUsbipdRemover.MatchProductCode(new[] { (Code, (string?)"usbipd-win", false) }));
        Assert.Null(LegacyUsbipdRemover.MatchProductCode(new[] { ("{x} /qn & calc", (string?)"usbipd-win", true) }));
    }

    [Theory]
    [InlineData(0, true, true, false)]
    [InlineData(1605, true, true, false)] // already gone
    [InlineData(3010, true, true, true)]
    [InlineData(0, false, true, true)]    // monitor driver still loaded
    [InlineData(1603, true, false, false)]
    [InlineData(-1, true, false, false)]
    public void Remove_MapsTheOutcome(int exit, bool monitorGone, bool success, bool reboot)
    {
        var calls = new List<string>();
        var result = LegacyUsbipdRemover.Remove(new LegacyUsbipdRemover.Steps(
            () => Code,
            () => { calls.Add("release"); return false; },
            code => { calls.Add(code); return exit; },
            () => { calls.Add("monitor"); return monitorGone; }));

        Assert.Equal((success, reboot), (result.Success, result.RebootRequired));
        Assert.Equal(success ? new[] { "release", Code, "monitor" } : new[] { "release", Code }, calls);
    }

    [Fact]
    public void Remove_TouchesNothingWhenNotInstalled()
    {
        var result = LegacyUsbipdRemover.Remove(new LegacyUsbipdRemover.Steps(
            () => null,
            () => throw new Xunit.Sdk.XunitException("release"),
            _ => throw new Xunit.Sdk.XunitException("uninstall"),
            () => throw new Xunit.Sdk.XunitException("monitor")));
        Assert.True(result.Success);
        Assert.False(result.RebootRequired);
    }

    [Fact]
    public void Remove_RequestsRebootAndSkipsMsiexec_WhenLegacyMonitorWillNotStop()
    {
        var calls = new List<string>();
        var result = LegacyUsbipdRemover.Remove(new LegacyUsbipdRemover.Steps(
            () => Code,
            () => { calls.Add("release"); return true; },
            _ => { calls.Add("uninstall"); return 0; },
            () => { calls.Add("monitor"); return true; },
            () => { calls.Add("prepare"); return false; }));

        Assert.True(result.Success);
        Assert.True(result.RebootRequired);
        Assert.Equal(new[] { "release", "prepare" }, calls);
    }

    [Fact]
    public void Remove_RunsMsiexec_WhenLegacyMonitorStopsCleanly()
    {
        var calls = new List<string>();
        var result = LegacyUsbipdRemover.Remove(new LegacyUsbipdRemover.Steps(
            () => Code,
            () => { calls.Add("release"); return true; },
            code => { calls.Add(code); return 0; },
            () => { calls.Add("monitor"); return true; },
            () => { calls.Add("prepare"); return true; }));

        Assert.True(result.Success);
        Assert.False(result.RebootRequired);
        Assert.Equal(new[] { "release", "prepare", Code, "monitor" }, calls);
    }

    [Theory]
    [InlineData(@"\??\C:\Program Files\usbipd-win\Drivers\VBoxUSBMon.sys", true)]
    [InlineData(@"\??\C:\Program Files\Oracle\VirtualBox\drivers\USB\filter\VBoxUSBMon.sys", false)]
    [InlineData(null, false)]
    public void IsUsbipdWinPath_NeverMatchesVirtualBox(string? path, bool expected) =>
        Assert.Equal(expected, NativeVBoxDriverInstaller.IsUsbipdWinPath(path));

    [Fact]
    public void UiTexts_MentionUsbipdWinOnlyWhenReplacingIt()
    {
        var loc = new LocalizationService();
        foreach (var lang in LocalizationService.SupportedLanguages)
        {
            var keys = loc.GetLanguageTable(lang)!.Where(e => e.Value.Contains("usbipd")).Select(e => e.Key).OrderBy(k => k);
            Assert.Equal(new[] { "legacy_replace_prompt", "legacy_replace_title", "log_legacy_found" }, keys);
        }
    }
}
