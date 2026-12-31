// ─────────────────────────────────────────────────────────────────────────────
// USBAnywhere Server - Application Settings Model
// Copyright (c) 2025-2026 oscarlosu-lab - https://github.com/oscarlosu-lab/USBAnywhere-Server
// Licensed under GPL v3
// ─────────────────────────────────────────────────────────────────────────────

namespace USBAnywhere.Server.Models;

/// <summary>
/// Application settings model - persisted as JSON
/// </summary>
public class AppSettings
{
    public bool StartWithWindows { get; set; } = false;
    public bool StartMinimized { get; set; } = false;
    public bool ShowNotifications { get; set; } = true;
    public bool CheckForUpdates { get; set; } = true;
    public string SkippedUpdateVersion { get; set; } = "";
    public DateTime? UpdateSnoozeUntilUtc { get; set; }
    public DateTime? LastUpdateCheckUtc { get; set; }
    public string Theme { get; set; } = "dark";
    public string Language { get; set; } = "";

    // AUTO-BIND & DYNAMIC UNBIND
    public bool AutoBindEnabled { get; set; } = false;
    public List<string> AutoBindDevices { get; set; } = new();
    public bool AutoUnbindOnDisconnect { get; set; } = true;

    // SHARED DEVICES (Windows device instance IDs)
    public List<string> SharedDeviceInstanceIds { get; set; } = new();
    public bool UsbipdWinSharesImported { get; set; } = false;

    // SECURITY
    public bool WhitelistEnabled { get; set; } = false;
    public List<string> WhitelistedIPs { get; set; } = new();
    public bool RequirePIN { get; set; } = false;
    public string PIN { get; set; } = "";
    public string ControlToken { get; set; } = "";
    public bool OnlyExposeSharedDevices { get; set; } = false;
    public Dictionary<string, string> DeviceNicknames { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    // NETWORK
    public bool FirewallConfigured { get; set; } = false;
    public string BindAddress { get; set; } = "";
    public int UsbipPort { get; set; } = 3240;
    public bool TlsTunnelEnabled { get; set; } = false;
    public int TlsPort { get; set; } = 3243;

    // ADVANCED
    public int RefreshIntervalSeconds { get; set; } = 3;
    public int WmiCacheDurationSeconds { get; set; } = 30;
    public string WebhookUrl { get; set; } = "";
    public bool EnforceSessionIsolation { get; set; } = true;
}
