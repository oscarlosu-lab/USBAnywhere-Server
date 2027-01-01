// ═══════════════════════════════════════════════════════════════════════════════
// USBAnywhere Server - USB/IP Server GUI for Windows
// Copyright (c) 2025-2026 oscarlosu-lab - https://github.com/oscarlosu-lab/USBAnywhere-Server
// Linked with USBAnywhere Client - https://github.com/oscarlosu-lab/USBAnywhere
// Licensed under GPL v3 - See LICENSE file
// ═══════════════════════════════════════════════════════════════════════════════

using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Principal;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using USBAnywhere.Server.Models;
using USBAnywhere.Server.Services;
using Color = System.Windows.Media.Color;
using WinForms = System.Windows.Forms;

namespace USBAnywhere.Server;

/// <summary>
/// Main window of the built-in USB/IP server — Part of the USBAnywhere ecosystem
/// </summary>
public partial class MainWindow : Window
{
    private readonly record struct ServerLogEntry(DateTime Timestamp, string? Key, object[] Args, string? RawMessage);

    private readonly UsbipdService _usbipdService;
    private readonly DriverInstaller _driverInstaller;
    private readonly UpdateService _updateService;
    private readonly DiscoveryResponderService _discoveryService;
    private TlsTunnelService? _tlsTunnelService;
    private TcpPortForwarderService? _portForwarderService;
    private readonly LocalizationService _localization;
    private readonly DispatcherTimer _refreshTimer;
    private readonly ObservableCollection<LocalUsbDevice> _deviceCollection = new();
    private readonly HashSet<string> _autoBindingBusIds = new();
    private readonly HashSet<string> _autoUnbindingBusIds = new();
    private readonly HashSet<string> _releasedByAutoUnbindBusIds = new();
    private readonly Dictionary<string, string> _previousDeviceStatuses = new();
    private readonly List<ServerLogEntry> _logHistory = new();
    private WinForms.NotifyIcon? _notifyIcon;
    private WinForms.ToolStripMenuItem? _trayOpenItem;
    private WinForms.ToolStripMenuItem? _trayAutoCheckUpdatesItem;
    private WinForms.ToolStripMenuItem? _trayExitItem;
    private UpdateInfo? _pendingUpdate;
    private DispatcherTimer? _updateCheckTimer;
    private string _currentLanguage = "en";
    private string _currentTheme = "dark";
    private string _primaryIp = "127.0.0.1";
    private bool _isRefreshing;

    public MainWindow()
    {
        InitializeComponent();

        dgDevices.ItemsSource = _deviceCollection;

        _usbipdService = new UsbipdService();
        _driverInstaller = new DriverInstaller();
        _updateService = new UpdateService();
        if (SettingsService.Current.TlsTunnelEnabled)
        {
            EnsureTlsTunnelRunning();
        }
        SyncPortForwarderWithSettings();
        _discoveryService = new DiscoveryResponderService(
            _usbipdService,
            () => Dispatcher.InvokeAsync(RefreshDeviceListAsync),
            tlsFingerprintProvider: () => _tlsTunnelService?.IsRunning == true ? _tlsTunnelService.CertificateFingerprintSha256 : null);
        _discoveryService.Start();
        _localization = new LocalizationService();

        _currentLanguage = LocalizationService.DetectSystemLanguage();
        _currentTheme = SettingsService.Current.Theme ?? "dark";

        try
        {
            InitializeNotifyIcon();
        }
        catch (Exception ex)
        {
            LogService.Error($"NotifyIcon initialization failed: {ex.Message}");
        }

        _usbipdService.LogMessage += OnLogMessage;
        _driverInstaller.LogMessage += OnLogMessage;
        _usbipdService.CaptureFailed += OnCaptureFailed;

        var interval = Math.Clamp(SettingsService.Current.RefreshIntervalSeconds, 1, 60);
        _refreshTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(interval) };
        _refreshTimer.Tick += (s, e) => RefreshDeviceList();
        _refreshTimer.Start();

        AddLocalizedLog("log_server_started", UpdateService.CurrentVersion);
        LogService.Info("MainWindow initialized");
        UpdateBadges();
        UpdateUITexts();
        ThemeService.ApplyTheme(_currentTheme);

        try
        {
            Microsoft.Win32.SystemEvents.PowerModeChanged += OnPowerModeChanged;
        }
        catch (Exception ex)
        {
            LogService.Warn($"PowerModeChanged registration skipped: {ex.Message}");
        }
        Loaded += MainWindow_Loaded;
    }

    private async void OnPowerModeChanged(object sender, Microsoft.Win32.PowerModeChangedEventArgs e)
    {
        if (e.Mode != Microsoft.Win32.PowerModes.Resume) return;
        try
        {
            _usbipdService.InvalidateWmiCache();
            AddLocalizedLog("log_system_resumed");
            await Task.Delay(1200);
            await Dispatcher.InvokeAsync(RefreshDeviceListAsync);
        }
        catch (Exception ex)
        {
            LogService.Debug($"PowerMode resume refresh failed: {ex.Message}");
        }
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        var cmdArgs = Environment.GetCommandLineArgs();
        bool forceMinimized = cmdArgs.Any(a => a.Equals("--minimized", StringComparison.OrdinalIgnoreCase))
                              || SettingsService.Current.StartMinimized;
        bool autoInstallDriver = cmdArgs.Any(a => a.Equals("--install-driver", StringComparison.OrdinalIgnoreCase));

        if (forceMinimized)
        {
            WindowState = WindowState.Minimized;
            if (_notifyIcon != null)
            {
                Hide();
            }
        }

        await CheckDriverAndRefreshAsync(autoInstallDriver);

        await WarnAboutUsbConflictsAsync();

        StartAutoUpdateMonitor();
    }

    private async Task WarnAboutUsbConflictsAsync()
    {
        foreach (string program in await Task.Run(UsbConflictDetector.Detect))
            AddLocalizedLog("log_usb_conflict", program);
    }

    private void StartAutoUpdateMonitor()
    {
        if (_updateCheckTimer != null) return;

        _updateCheckTimer = new DispatcherTimer { Interval = TimeSpan.FromHours(1) };
        _updateCheckTimer.Tick += (_, _) => _ = CheckUpdatesAutomaticallyAsync();
        _updateCheckTimer.Start();

        _ = StartDelayedAutoUpdateCheckAsync();
    }

    private async Task StartDelayedAutoUpdateCheckAsync()
    {
        await Task.Delay(2500);
        await CheckUpdatesAutomaticallyAsync();
    }

    private async Task CheckUpdatesAutomaticallyAsync()
    {
        try
        {
            var settings = SettingsService.Current;
            var now = DateTime.UtcNow;
            if (!UpdatePromptPolicy.ShouldRunAutomaticCheck(settings.CheckForUpdates, settings.LastUpdateCheckUtc, now))
                return;

            var info = await _updateService.CheckForUpdatesAsync();
            if (!string.IsNullOrEmpty(info.Error))
                return;

            settings.LastUpdateCheckUtc = now;
            SettingsService.Save();

            if (!UpdatePromptPolicy.ShouldPromptForUpdate(
                    info.CurrentVersion,
                    info.LatestVersion,
                    settings.CheckForUpdates,
                    settings.SkippedUpdateVersion,
                    settings.UpdateSnoozeUntilUtc,
                    now,
                    isManualCheck: false))
                return;

            AddLocalizedLog("log_update_available", info.LatestVersion);
            ShowUpdateBanner(info);
            if (!IsVisible || WindowState == WindowState.Minimized)
            {
                NotificationService.ShowToast(
                    "USBAnywhere Server",
                    _localization.GetFormattedText("update_banner_title", _currentLanguage, info.LatestVersion),
                    NotificationType.Info,
                    _notifyIcon);
            }
        }
        catch (Exception ex)
        {
            LogService.Debug($"Silent update check skipped: {ex.Message}");
        }
    }

    private void RefreshUpdateBannerTexts()
    {
        if (_pendingUpdate == null || txtUpdateBanner == null) return;
        txtUpdateBanner.Text = _localization.GetFormattedText("update_banner_title", _currentLanguage, _pendingUpdate.LatestVersion);
        btnUpdateNow.Content = _localization.GetText("update_btn_now", _currentLanguage);
        btnUpdatePostpone.Content = _localization.GetText("update_btn_postpone", _currentLanguage);
        btnUpdateSkip.Content = _localization.GetText("update_btn_skip", _currentLanguage);
    }

    private void ShowUpdateBanner(UpdateInfo info)
    {
        _pendingUpdate = info;
        RefreshUpdateBannerTexts();
        updateBanner.Visibility = Visibility.Visible;
        UpdateStatusBar(_localization.GetFormattedText("log_update_available", _currentLanguage, info.LatestVersion), Color.FromRgb(241, 196, 15));
    }

    private void HideUpdateBanner()
    {
        _pendingUpdate = null;
        if (updateBanner != null)
            updateBanner.Visibility = Visibility.Collapsed;
    }

    private async void BtnUpdateNow_Click(object sender, RoutedEventArgs e)
    {
        var info = _pendingUpdate;
        if (info == null || string.IsNullOrWhiteSpace(info.DownloadUrl) || string.IsNullOrWhiteSpace(info.InstallerName))
        {
            AddLocalizedLog("log_update_failed", "No installer asset available.");
            UpdateStatusBar(_localization.GetFormattedText("update_error_status", _currentLanguage, "No installer asset available."), Color.FromRgb(231, 76, 60));
            return;
        }

        SettingsService.Current.UpdateSnoozeUntilUtc = null;
        SettingsService.Current.SkippedUpdateVersion = "";
        SettingsService.Save();
        btnUpdateNow.IsEnabled = false;

        try
        {
            AddLocalizedLog("log_update_downloading");
            UpdateStatusBar(_localization.GetText("update_downloading_status", _currentLanguage), Color.FromRgb(52, 152, 219));

            var installResult = await _updateService.StartUpdateAsync(
                info.DownloadUrl,
                info.InstallerName,
                info.Sha256SumsUrl);

            if (!installResult.Success)
            {
                AddLocalizedLog("log_update_failed", installResult.Error ?? "");
                UpdateStatusBar(_localization.GetFormattedText("update_error_status", _currentLanguage, installResult.Error ?? ""), Color.FromRgb(231, 76, 60));
            }
            else
            {
                HideUpdateBanner();
            }
        }
        catch (Exception ex)
        {
            AddLocalizedLog("log_update_failed", ex.Message);
            UpdateStatusBar(_localization.GetFormattedText("update_error_status", _currentLanguage, ex.Message), Color.FromRgb(231, 76, 60));
        }
        finally
        {
            btnUpdateNow.IsEnabled = true;
        }
    }

    private void BtnUpdatePostpone_Click(object sender, RoutedEventArgs e)
    {
        SettingsService.Current.UpdateSnoozeUntilUtc = UpdatePromptPolicy.CreateSnoozeUntil(DateTime.UtcNow);
        SettingsService.Save();
        HideUpdateBanner();
    }

    private void BtnUpdateSkip_Click(object sender, RoutedEventArgs e)
    {
        if (_pendingUpdate != null)
        {
            SettingsService.Current.SkippedUpdateVersion = UpdatePromptPolicy.NormalizeVersion(_pendingUpdate.LatestVersion);
            SettingsService.Current.UpdateSnoozeUntilUtc = null;
            SettingsService.Save();
        }
        HideUpdateBanner();
    }

    private void InitializeNotifyIcon()
    {
        _notifyIcon = new WinForms.NotifyIcon
        {
            Text = "USBAnywhere Server",
            Visible = false
        };

        System.Drawing.Icon? loadedIcon = null;

        // 1. Try embedded WPF pack resource first (works in single-file publish & installer)
        try
        {
            var resInfo = System.Windows.Application.GetResourceStream(new Uri("pack://application:,,,/icon.ico"));
            if (resInfo?.Stream != null)
            {
                using var s = resInfo.Stream;
                loadedIcon = new System.Drawing.Icon(s, WinForms.SystemInformation.SmallIconSize);
            }
        }
        catch (Exception ex)
        {
            LogService.Debug($"NotifyIcon pack resource load skipped: {ex.Message}");
        }

        // 2. Fallback to icon.ico on disk
        if (loadedIcon == null)
        {
            try
            {
                var iconPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "icon.ico");
                if (File.Exists(iconPath))
                {
                    using var iconStream = new FileStream(iconPath, FileMode.Open, FileAccess.Read);
                    loadedIcon = new System.Drawing.Icon(iconStream, WinForms.SystemInformation.SmallIconSize);
                }
            }
            catch (Exception ex)
            {
                LogService.Debug($"NotifyIcon disk icon load skipped: {ex.Message}");
            }
        }

        // 3. Fallback to executable's associated Win32 icon
        if (loadedIcon == null && !string.IsNullOrEmpty(Environment.ProcessPath) && File.Exists(Environment.ProcessPath))
        {
            try
            {
                loadedIcon = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath);
            }
            catch (Exception ex)
            {
                LogService.Debug($"NotifyIcon icon extraction skipped: {ex.Message}");
            }
        }

        _notifyIcon.Icon = loadedIcon ?? System.Drawing.SystemIcons.Application;

        _notifyIcon.DoubleClick += (s, e) => RestoreWindow();

        var contextMenu = new WinForms.ContextMenuStrip();
        _trayOpenItem = new WinForms.ToolStripMenuItem(_localization.GetText("tray_open", _currentLanguage), null, (s, e) => RestoreWindow());
        _trayExitItem = new WinForms.ToolStripMenuItem(_localization.GetText("tray_exit", _currentLanguage), null, (s, e) =>
        {
            if (_notifyIcon != null)
            {
                _notifyIcon.Visible = false;
            }
            Close();
        });

        contextMenu.Items.Add(_trayOpenItem);
        _trayAutoCheckUpdatesItem = new WinForms.ToolStripMenuItem(_localization.GetText("chk_auto_check_updates", _currentLanguage))
        {
            CheckOnClick = true,
            Checked = SettingsService.Current.CheckForUpdates
        };
        _trayAutoCheckUpdatesItem.Click += (_, _) =>
        {
            SettingsService.Current.CheckForUpdates = _trayAutoCheckUpdatesItem.Checked;
            SettingsService.Save();
        };
        contextMenu.Items.Add(_trayAutoCheckUpdatesItem);
        contextMenu.Items.Add(new WinForms.ToolStripSeparator());
        contextMenu.Items.Add(_trayExitItem);

        _notifyIcon.ContextMenuStrip = contextMenu;
        _notifyIcon.Visible = true;
    }

    private void RestoreWindow()
    {
        Show();
        WindowState = WindowState.Normal;
        Activate();
    }

    protected override void OnStateChanged(EventArgs e)
    {
        if (WindowState == WindowState.Minimized)
        {
            Hide();
            NotificationService.ShowToast(
                "USBAnywhere Server",
                _localization.GetText("tray_minimized", _currentLanguage),
                NotificationType.Info,
                _notifyIcon);
        }
        base.OnStateChanged(e);
    }

    private void UpdateBadges()
    {
        bool isAdmin = IsRunningAsAdmin();
        adminBadge.Background = new SolidColorBrush(isAdmin ? Color.FromRgb(39, 174, 96) : Color.FromRgb(230, 126, 34));
        adminBadge.Cursor = isAdmin ? System.Windows.Input.Cursors.Arrow : System.Windows.Input.Cursors.Hand;
        adminBadge.ToolTip = _localization.GetText(isAdmin ? "badge_admin_tooltip" : "badge_user_tooltip", _currentLanguage);
        txtAdminStatus.Text = isAdmin
            ? _localization.GetText("badge_admin", _currentLanguage)
            : _localization.GetText("badge_user", _currentLanguage);

        modeBadge.Background = new SolidColorBrush(PathService.IsPortable ? Color.FromRgb(52, 152, 219) : Color.FromRgb(155, 89, 182));
        txtModeStatus.Text = PathService.IsPortable
            ? _localization.GetText("badge_portable", _currentLanguage)
            : _localization.GetText("badge_installed", _currentLanguage);

        _primaryIp = GetLocalIPv4Address();
        int effectivePort = SettingsService.Current.UsbipPort is >= 1024 and <= 65535 ? SettingsService.Current.UsbipPort : 3240;
        txtServerIp.Text = $"IP: {_primaryIp}:{effectivePort}";
    }

    private static string GetLocalIPv4Address()
    {
        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up ||
                    ni.NetworkInterfaceType == NetworkInterfaceType.Loopback)
                {
                    continue;
                }

                var props = ni.GetIPProperties();
                if (props.GatewayAddresses.Count == 0)
                {
                    continue;
                }

                foreach (var ua in props.UnicastAddresses)
                {
                    if (ua.Address.AddressFamily == AddressFamily.InterNetwork)
                    {
                        return ua.Address.ToString();
                    }
                }
            }
        }
        catch (Exception ex)
        {
            LogService.Debug($"Failed to enumerate network interfaces: {ex.Message}");
        }
        return "127.0.0.1";
    }

    private void AdminBadge_Click(object sender, MouseButtonEventArgs e)
    {
        if (IsRunningAsAdmin()) return;
        App.TryRestartAsAdmin();
    }

    private string GetServerConnectEndpoint()
    {
        int p = SettingsService.Current.UsbipPort is >= 1024 and <= 65535 ? SettingsService.Current.UsbipPort : 3240;
        return p == 3240 ? _primaryIp : $"{_primaryIp}:{p}";
    }

    private void IpBadge_Click(object sender, MouseButtonEventArgs e)
    {
        try
        {
            var endpoint = GetServerConnectEndpoint();
            System.Windows.Clipboard.SetText(endpoint);
            AddLocalizedLog("log_ip_copied", endpoint);
        }
        catch (Exception ex)
        {
            Log($"⚠️ {ex.Message}");
        }
    }

    private static bool IsRunningAsAdmin()
    {
        using var identity = WindowsIdentity.GetCurrent();
        var principal = new WindowsPrincipal(identity);
        return principal.IsInRole(WindowsBuiltInRole.Administrator);
    }

    private async Task CheckDriverAndRefreshAsync(bool forceInstall = false)
    {
        if (!_driverInstaller.IsReady())
        {
            bool replacing = LegacyUsbipdRemover.IsInstalled();
            AddLocalizedLog(replacing ? "log_legacy_found" : "log_driver_not_installed");

            bool shouldInstall = forceInstall;
            if (!shouldInstall)
            {
                var promptMsg = _localization.GetText(replacing ? "legacy_replace_prompt" : "driver_missing_prompt", _currentLanguage);
                var promptTitle = _localization.GetText(replacing ? "legacy_replace_title" : "driver_missing_title", _currentLanguage);

                var result = System.Windows.MessageBox.Show(
                    promptMsg,
                    promptTitle,
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Question);

                shouldInstall = result == MessageBoxResult.Yes;
            }

            if (shouldInstall)
            {
                AddLocalizedLog("log_driver_installing");
                var success = await _driverInstaller.InstallUsbipdAsync();
                if (success)
                {
                    AddLocalizedLog("log_driver_installed_ok");
                    _usbipdService.Reinitialize();
                    AddLocalizedLog("log_service_reinitialized");
                }
                else
                {
                    AddLocalizedLog(_driverInstaller.RebootRequired ? "log_driver_reboot" : "log_driver_install_fail");
                    UpdateStatus();
                    return;
                }
            }
            else
            {
                AddLocalizedLog("log_driver_skipped");
                UpdateStatus();
                return;
            }
        }
        else
        {
            AddLocalizedLog("log_driver_detected");
        }

        await RefreshDeviceListAsync();
        UpdateStatus();
    }

    private void RefreshDeviceList()
    {
        _ = RefreshDeviceListAsync();
    }

    private async Task RefreshDeviceListAsync()
    {
        if (_isRefreshing) return;
        _isRefreshing = true;
        try
        {
            var devices = await _usbipdService.GetDevicesAsync();
            _discoveryService.Occupancy.SyncFromLiveDevices(
                devices.Select(d => (d.BusId, d.Status.StartsWith("Attached", StringComparison.OrdinalIgnoreCase), (string?)d.ClientIp)));
            var incomingBusIds = new HashSet<string>(devices.Select(d => d.BusId));

            for (int i = _deviceCollection.Count - 1; i >= 0; i--)
            {
                if (!incomingBusIds.Contains(_deviceCollection[i].BusId))
                {
                    _releasedByAutoUnbindBusIds.Remove(_deviceCollection[i].BusId);
                    _deviceCollection.RemoveAt(i);
                }
            }

            foreach (var dev in devices)
            {
                dev.SetLanguage(_currentLanguage);
                dev.Nickname = DeviceOccupancyService.ResolveNickname(
                    SettingsService.Current.DeviceNicknames, dev.VidPid, dev.Serial, dev.BusId);
                dev.HolderDisplay = _discoveryService.Occupancy.TryGetOccupant(dev.BusId, out var occ)
                    ? occ.HolderName
                    : "";
                var existing = _deviceCollection.FirstOrDefault(d => d.BusId == dev.BusId);
                if (existing != null)
                {
                    existing.VendorId = dev.VendorId;
                    existing.ProductId = dev.ProductId;
                    existing.Revision = dev.Revision;
                    existing.UsbClassCategory = dev.UsbClassCategory;
                    existing.Serial = dev.Serial;
                    existing.ClientIp = dev.ClientIp;
                    existing.Nickname = dev.Nickname;
                    existing.HolderDisplay = dev.HolderDisplay;
                    existing.Name = dev.Name;
                    existing.Description = dev.Description;
                    existing.Status = dev.Status;
                    existing.IsExported = dev.IsExported;
                    existing.IsNotShared = dev.IsNotShared;
                    existing.SetLanguage(_currentLanguage);
                }
                else
                {
                    _deviceCollection.Add(dev);
                }

                // Auto-Unbind on client disconnect (not when the owner freed the device for somebody else,
                // nor when the next client took it after this list was read)
                if (SettingsService.Current.AutoUnbindOnDisconnect &&
                    !_usbipdService.WasHandedOver(dev.BusId) &&
                    _usbipdService.GetAttachedClientIp(dev.BusId) == null &&
                    _previousDeviceStatuses.TryGetValue(dev.BusId, out var prevStatus) &&
                    !_autoUnbindingBusIds.Contains(dev.BusId))
                {
                    bool wasAttached = prevStatus.StartsWith("Attached", StringComparison.OrdinalIgnoreCase);
                    bool isNowSharedIdle = dev.IsExported && (dev.Status.Equals("Shared", StringComparison.OrdinalIgnoreCase) || dev.Status.Contains("forced", StringComparison.OrdinalIgnoreCase));

                    if (wasAttached && isNowSharedIdle)
                    {
                        _autoUnbindingBusIds.Add(dev.BusId);
                        _releasedByAutoUnbindBusIds.Add(dev.BusId);
                        AddLocalizedLog("log_autounbind_trigger", dev.DisplayName, dev.BusId);
                        NotificationService.ShowToast(
                            _localization.GetText("title", _currentLanguage),
                            _localization.GetFormattedText("log_autounbind_trigger", _currentLanguage, dev.DisplayName, dev.BusId),
                            NotificationType.Info,
                            _notifyIcon);

                        var busIdToUnbind = dev.BusId;
                        _ = Task.Run(async () =>
                        {
                            try
                            {
                                await _usbipdService.UnbindDeviceAsync(busIdToUnbind);
                            }
                            finally
                            {
                                Dispatcher.Invoke(() => _autoUnbindingBusIds.Remove(busIdToUnbind));
                            }
                        });
                    }
                }

                _previousDeviceStatuses[dev.BusId] = dev.Status;

                if (SettingsService.Current.AutoBindEnabled &&
                    dev.IsNotShared &&
                    !_releasedByAutoUnbindBusIds.Contains(dev.BusId) &&
                    !string.IsNullOrWhiteSpace(dev.VidPid) &&
                    SettingsService.Current.AutoBindDevices.Contains(dev.VidPid) &&
                    !_autoBindingBusIds.Contains(dev.BusId))
                {
                    _autoBindingBusIds.Add(dev.BusId);
                    AddLocalizedLog("log_autobind_trigger", dev.DisplayName, dev.BusId);
                    NotificationService.ShowToast(
                        _localization.GetText("title", _currentLanguage),
                        _localization.GetFormattedText("log_autobind_trigger", _currentLanguage, dev.DisplayName, dev.BusId),
                        NotificationType.Success,
                        _notifyIcon);
                    _ = Task.Run(async () =>
                    {
                        try
                        {
                            await _usbipdService.BindDeviceAsync(dev.BusId);
                        }
                        finally
                        {
                            Dispatcher.Invoke(() => _autoBindingBusIds.Remove(dev.BusId));
                        }
                    });
                }
            }

            txtDeviceCount.Text = _localization.GetFormattedText("device_count", _currentLanguage, _deviceCollection.Count);
            if (emptyHintBanner != null)
                emptyHintBanner.Visibility = _deviceCollection.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        catch (Exception ex)
        {
            AddLocalizedLog("log_refresh_error", ex.Message);
        }
        finally
        {
            _isRefreshing = false;
        }
    }

    private void UpdateStatus()
    {
        if (_usbipdService.IsServerRunning)
        {
            int activePort = SettingsService.Current.UsbipPort > 0 ? SettingsService.Current.UsbipPort : 3240;
            statusIndicator.Fill = new SolidColorBrush(Color.FromRgb(0, 210, 106));
            txtStatus.Text = _localization.GetFormattedText("status_ready_friendly", _currentLanguage, activePort);
            txtStatus.Foreground = new SolidColorBrush(Color.FromRgb(0, 210, 106));
        }
        else
        {
            statusIndicator.Fill = new SolidColorBrush(Color.FromRgb(231, 76, 60));
            txtStatus.Text = _localization.GetText("status_not_available", _currentLanguage);
            txtStatus.Foreground = new SolidColorBrush(Color.FromRgb(231, 76, 60));
        }
    }

    private void BtnRefresh_Click(object sender, RoutedEventArgs e)
    {
        UpdateBadges();
        RefreshDeviceList();
        AddLocalizedLog("log_list_refreshed");
    }

    private bool EnsureAdminForCapture()
    {
        if (IsRunningAsAdmin()) return true;
        bool es = string.Equals(_currentLanguage, "es", StringComparison.OrdinalIgnoreCase);
        string msg = es
            ? "Compartir o capturar dispositivos USB requiere privilegios de Administrador en Windows.\n\n¿Quieres reiniciar el servidor como Administrador ahora?"
            : "Sharing or capturing USB devices requires Administrator privileges on Windows.\n\nWould you like to restart the server as Administrator now?";
        string title = es ? "Permisos de Administrador requeridos" : "Administrator privileges required";
        if (System.Windows.MessageBox.Show(msg, title, MessageBoxButton.YesNo, MessageBoxImage.Information) == MessageBoxResult.Yes)
        {
            App.TryRestartAsAdmin();
        }
        return false;
    }

    private async void BtnShareAll_Click(object sender, RoutedEventArgs e)
    {
        if (!EnsureAdminForCapture()) return;
        var unshared = _deviceCollection.Where(d => d.IsNotShared).ToList();
        if (unshared.Count == 0)
        {
            AddLocalizedLog("log_share_all_all_done");
            return;
        }

        btnShareAll.IsEnabled = false;
        try
        {
            int sharedCount = 0;
            foreach (var dev in unshared)
            {
                if (await _usbipdService.BindDeviceAsync(dev.BusId))
                {
                    sharedCount++;
                    RememberAutoBindDevice(dev.VidPid, add: true);
                }
            }
            AddLocalizedLog("log_share_all_result", sharedCount, unshared.Count);
            await RefreshDeviceListAsync();
        }
        finally
        {
            btnShareAll.IsEnabled = true;
        }
    }

    private void BtnClient_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var endpoint = GetServerConnectEndpoint();
            System.Windows.Clipboard.SetText(endpoint);
        }
        catch (Exception ex)
        {
            LogService.Debug($"Clipboard copy skipped: {ex.Message}");
        }

        string[] candidatePaths =
        [
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "USBAnywhere", "USBAnywhere.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "USBAnywhere", "USBAnywhere.exe"),
            Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "USBAnywhere", "USBAnywhere.exe")
        ];

        var clientExe = candidatePaths.FirstOrDefault(File.Exists);
        if (!string.IsNullOrEmpty(clientExe))
        {
            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = clientExe,
                    UseShellExecute = true
                });
                AddLocalizedLog("log_client_launched", clientExe, _primaryIp);
                return;
            }
            catch (Exception ex)
            {
                Log($"⚠️ Could not launch client directly: {ex.Message}");
            }
        }

        var msg = _localization.GetFormattedText("client_prompt_msg", _currentLanguage, _primaryIp);
        var title = _localization.GetText("client_prompt_title", _currentLanguage);

        if (System.Windows.MessageBox.Show(msg, title, MessageBoxButton.YesNo, MessageBoxImage.Information) == MessageBoxResult.Yes)
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "https://github.com/oscarlosu-lab/USBAnywhere/releases/latest",
                UseShellExecute = true
            });
        }
    }

    private void BtnClearLog_Click(object sender, RoutedEventArgs e)
    {
        lock (_logHistory)
        {
            _logHistory.Clear();
        }
        txtLog.Clear();
    }

    private void BtnMinimizeToTray_Click(object sender, RoutedEventArgs e)
    {
        WindowState = WindowState.Minimized;
    }

    private void BtnSettings_Click(object sender, RoutedEventArgs e)
    {
        var previousBind = SettingsService.Current.BindAddress;
        var settingsWindow = new Views.SettingsWindow
        {
            Owner = this
        };
        if (settingsWindow.ShowDialog() == true)
        {
            AddLocalizedLog("log_settings_saved");
            ApplySettings();
            if (!string.Equals(previousBind, SettingsService.Current.BindAddress, StringComparison.OrdinalIgnoreCase))
            {
                _discoveryService.Restart();
                _usbipdService.RestartNativeServer();
                _portForwarderService?.Dispose();
                _portForwarderService = null;
            }
            else
            {
                _usbipdService.RestartNativeServer();
            }
            SyncPortForwarderWithSettings();
            int effectivePort = SettingsService.Current.UsbipPort is >= 1024 and <= 65535 ? SettingsService.Current.UsbipPort : 3240;
            txtServerIp.Text = $"IP: {_primaryIp}:{effectivePort}";
            if (SettingsService.Current.TlsTunnelEnabled)
            {
                EnsureTlsTunnelRunning();
            }
            else if (_tlsTunnelService?.IsRunning == true)
            {
                _tlsTunnelService.Stop();
            }
        }
    }

    private void EnsureTlsTunnelRunning()
    {
        try
        {
            int effectiveUsbipPort = SettingsService.Current.UsbipPort is >= 1024 and <= 65535 ? SettingsService.Current.UsbipPort : 3240;
            int tlsPort = SettingsService.Current.TlsPort is >= 1024 and <= 65535 ? SettingsService.Current.TlsPort : TlsTunnelService.DefaultTlsPort;
            string? bindAddr = SettingsService.Current.BindAddress;

            if (_tlsTunnelService != null && !_tlsTunnelService.MatchesConfig(tlsPort, effectiveUsbipPort, bindAddr))
            {
                _tlsTunnelService.Dispose();
                _tlsTunnelService = null;
            }

            _tlsTunnelService ??= new TlsTunnelService(tlsPort, effectiveUsbipPort, bindAddr);
            if (!_tlsTunnelService.IsRunning)
            {
                _tlsTunnelService.Start();
            }
        }
        catch (Exception ex)
        {
            LogService.Error($"TLS tunnel initialization failed: {ex.Message}");
        }
    }

    private void ApplySettings()
    {
        var interval = Math.Clamp(SettingsService.Current.RefreshIntervalSeconds, 1, 60);
        _refreshTimer.Interval = TimeSpan.FromSeconds(interval);
    }

    private void SyncPortForwarderWithSettings()
    {
        // Native USB/IP server binds directly to SettingsService.Current.UsbipPort; no forwarder needed.
        if (_portForwarderService != null)
        {
            _portForwarderService.Dispose();
            _portForwarderService = null;
        }
    }

    private async void BtnExportLog_Click(object sender, RoutedEventArgs e)
    {
        await ExportDiagnosticsAsync();
    }

    private async void BtnDiagnostics_Click(object sender, RoutedEventArgs e)
    {
        if (btnDiagnostics != null) btnDiagnostics.IsEnabled = false;
        try
        {
            string appVersion = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "4.0.0";
            var devicesSnapshot = _deviceCollection.ToList();
            string[] recentLogs = txtLog.Text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            string driverStatus = _driverInstaller.IsReady()
                ? "Installed"
                : (LegacyUsbipdRemover.IsInstalled() ? "Legacy usbipd-win (needs replace)" : "Missing");

            string markdown = ServerDiagnosticsService.BuildRedactedMarkdownReport(
                appName: "USBAnywhere Server",
                appVersion: appVersion,
                isPortableMode: PathService.IsPortable,
                driverStatusText: driverStatus,
                devices: devicesSnapshot,
                settings: SettingsService.Current,
                recentUiLogs: recentLogs);

            string diagDir = Path.Combine(PathService.DataPath, "diagnostics");
            string savedPath = ServerDiagnosticsService.SaveRedactedMarkdownReport(markdown, "USBAnywhere_Server", diagDir);
            try { System.Windows.Clipboard.SetText(markdown); } catch { }

            string issueUrl = ServerDiagnosticsService.BuildGitHubIssueUrl(
                "oscarlosu-lab/USBAnywhere-Server", "USBAnywhere Server", appVersion, markdown);
            AddLocalizedLog("log_diagnostics_shown");
            ShowOneClickDiagnosticsDialog(markdown, savedPath, issueUrl);
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show(this, ex.Message, "USBAnywhere Server", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            if (btnDiagnostics != null) btnDiagnostics.IsEnabled = true;
        }
    }

    private void ShowOneClickDiagnosticsDialog(string markdown, string savedPath, string issueUrl)
    {
        var win = new Window
        {
            Title = _localization.GetText("diag_ready_title", _currentLanguage),
            Width = 620,
            Height = 460,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Owner = this,
            FlowDirection = LocalizationService.GetFlowDirection(_currentLanguage),
            Background = TryFindResource("BgPrimary") as System.Windows.Media.Brush ?? System.Windows.Media.Brushes.Black
        };

        var root = new System.Windows.Controls.Grid { Margin = new Thickness(16) };
        root.RowDefinitions.Add(new System.Windows.Controls.RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new System.Windows.Controls.RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new System.Windows.Controls.RowDefinition { Height = GridLength.Auto });

        var header = new System.Windows.Controls.TextBlock
        {
            Text = _localization.GetFormattedText("diag_ready_summary", _currentLanguage, savedPath),
            TextWrapping = TextWrapping.Wrap,
            Foreground = TryFindResource("TextPrimary") as System.Windows.Media.Brush ?? System.Windows.Media.Brushes.White,
            Margin = new Thickness(0, 0, 0, 10)
        };
        System.Windows.Controls.Grid.SetRow(header, 0);
        root.Children.Add(header);

        var preview = new System.Windows.Controls.TextBox
        {
            Text = markdown,
            IsReadOnly = true,
            TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = System.Windows.Controls.ScrollBarVisibility.Auto,
            FontFamily = new System.Windows.Media.FontFamily("Cascadia Mono, Consolas"),
            FontSize = 11.5,
            Padding = new Thickness(10),
            Background = TryFindResource("BgSecondary") as System.Windows.Media.Brush ?? System.Windows.Media.Brushes.DimGray,
            Foreground = TryFindResource("TextPrimary") as System.Windows.Media.Brush ?? System.Windows.Media.Brushes.White,
            FlowDirection = System.Windows.FlowDirection.LeftToRight
        };
        System.Windows.Controls.Grid.SetRow(preview, 1);
        root.Children.Add(preview);

        var actions = new System.Windows.Controls.StackPanel
        {
            Orientation = System.Windows.Controls.Orientation.Horizontal,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Right,
            Margin = new Thickness(0, 12, 0, 0)
        };
        var btnZip = new System.Windows.Controls.Button
        {
            Content = _localization.GetText("diag_export_zip", _currentLanguage),
            Height = 32,
            Padding = new Thickness(12, 0, 12, 0),
            Margin = new Thickness(0, 0, 8, 0)
        };
        btnZip.Click += async (_, _) => await ExportDiagnosticsAsync();
        var btnIssue = new System.Windows.Controls.Button
        {
            Content = _localization.GetText("diag_open_issue", _currentLanguage),
            Height = 32,
            Padding = new Thickness(12, 0, 12, 0),
            Margin = new Thickness(0, 0, 8, 0)
        };
        btnIssue.Click += (_, _) =>
        {
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = issueUrl,
                    UseShellExecute = true
                });
            }
            catch { }
        };
        var btnCloseDlg = new System.Windows.Controls.Button
        {
            Content = _localization.GetText("diag_close", _currentLanguage),
            Height = 32,
            Padding = new Thickness(12, 0, 12, 0),
            IsCancel = true
        };
        btnCloseDlg.Click += (_, _) => win.Close();

        actions.Children.Add(btnZip);
        actions.Children.Add(btnIssue);
        actions.Children.Add(btnCloseDlg);
        System.Windows.Controls.Grid.SetRow(actions, 2);
        root.Children.Add(actions);

        win.Content = root;
        win.ShowDialog();
    }

    private async Task ExportDiagnosticsAsync()
    {
        btnExportLog.IsEnabled = false;
        try
        {
            string defaultPath = ServerDiagnosticsService.GetDefaultDiagnosticZipPath();
            var dialog = new Microsoft.Win32.SaveFileDialog
            {
                Title = _localization.GetText("btn_export_log", _currentLanguage),
                InitialDirectory = Path.GetDirectoryName(defaultPath),
                FileName = Path.GetFileName(defaultPath),
                DefaultExt = ".zip",
                Filter = "ZIP Diagnostics (*.zip)|*.zip"
            };

            if (dialog.ShowDialog(this) != true || string.IsNullOrWhiteSpace(dialog.FileName))
                return;

            string[] recentLogs = txtLog.Text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            var devicesSnapshot = _deviceCollection.ToList();
            string appVersion = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "3.5.8";
            string? usbipdList = await ServerDiagnosticsService.TryCaptureUsbipdListAsync();

            string zipPath = await Task.Run(() => ServerDiagnosticsService.ExportDiagnosticBundle(
                outputZipPath: dialog.FileName,
                recentUiLogs: recentLogs,
                primaryIp: _primaryIp,
                devices: devicesSnapshot,
                settings: SettingsService.Current,
                logsDirectory: PathService.LogPath,
                appVersion: appVersion,
                pathDiagnosticsText: PathService.GetDiagnosticReport(),
                usbipdRawList: usbipdList));

            AddLocalizedLog("log_diagnostics_exported", zipPath);

            try
            {
                Process.Start("explorer.exe", $"/select,\"{zipPath}\"");
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[ExportDiagnostics] {ex.Message}");
            }

            var openIssues = System.Windows.MessageBox.Show(
                this,
                _localization.GetFormattedText("diag_export_prompt", _currentLanguage, zipPath),
                _localization.GetText("diag_export_title", _currentLanguage),
                MessageBoxButton.YesNo,
                MessageBoxImage.Information);

            if (openIssues == MessageBoxResult.Yes)
            {
                try
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = "https://github.com/oscarlosu-lab/USBAnywhere-Server/issues/new",
                        UseShellExecute = true
                    });
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"[ExportDiagnostics] {ex.Message}");
                }
            }
        }
        catch (Exception ex)
        {
            AddLocalizedLog("diag_export_failed", ex.Message);
        }
        finally
        {
            btnExportLog.IsEnabled = true;
        }
    }

    private async void BtnBind_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button btn && btn.Tag is string busId)
        {
            if (!EnsureAdminForCapture()) return;
            btn.IsEnabled = false;
            try
            {
                _releasedByAutoUnbindBusIds.Remove(busId);
                var dev = _deviceCollection.FirstOrDefault(d => d.BusId == busId);
                var success = await _usbipdService.ShareByOwnerAsync(busId);
                if (success && dev != null)
                {
                    RememberAutoBindDevice(dev.VidPid, add: true);
                    NotificationService.ShowToast(
                        _localization.GetText("title", _currentLanguage),
                        _localization.GetFormattedText("log_device_shared", _currentLanguage, dev.DisplayName),
                        NotificationType.Success,
                        _notifyIcon);
                }
                await RefreshDeviceListAsync();
            }
            finally
            {
                btn.IsEnabled = true;
            }
        }
    }

    private async void BtnUnbind_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button btn && btn.Tag is string busId)
        {
            btn.IsEnabled = false;
            try
            {
                var dev = _deviceCollection.FirstOrDefault(d => d.BusId == busId);
                var success = await _usbipdService.StopSharingByOwnerAsync(busId);
                if (success && dev != null)
                {
                    RememberAutoBindDevice(dev.VidPid, add: false);
                    NotificationService.ShowToast(
                        _localization.GetText("title", _currentLanguage),
                        _localization.GetFormattedText("log_device_stopped", _currentLanguage, dev.DisplayName),
                        NotificationType.Info,
                        _notifyIcon);
                }
                await RefreshDeviceListAsync();
            }
            finally
            {
                btn.IsEnabled = true;
            }
        }
    }

    private async void BtnDisconnectClient_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button btn && btn.Tag is string busId)
        {
            btn.IsEnabled = false;
            try
            {
                var dev = _deviceCollection.FirstOrDefault(d => d.BusId == busId);
                if (_usbipdService.HandOverDevice(busId))
                    AddLocalizedLog("log_client_disconnected", dev?.DisplayName ?? busId);
                await RefreshDeviceListAsync();
            }
            finally
            {
                btn.IsEnabled = true;
            }
        }
    }

    private static void RememberAutoBindDevice(string? vidPid, bool add)
    {
        if (string.IsNullOrWhiteSpace(vidPid))
            return;

        var list = SettingsService.Current.AutoBindDevices;
        if (add)
        {
            if (!list.Contains(vidPid))
            {
                list.Add(vidPid);
                SettingsService.Save();
            }
        }
        else
        {
            if (list.Remove(vidPid))
            {
                SettingsService.Save();
            }
        }
    }

    private async void BtnUninstall_Click(object sender, RoutedEventArgs e)
    {
        var msg = _localization.GetText("driver_uninstall_prompt", _currentLanguage);
        var title = _localization.GetText("driver_uninstall_title", _currentLanguage);

        var result = System.Windows.MessageBox.Show(
            msg,
            title,
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);

        if (result == MessageBoxResult.Yes)
        {
            AddLocalizedLog("log_uninstalling_driver");
            var success = await _driverInstaller.UninstallUsbipdAsync();
            if (success)
            {
                AddLocalizedLog("log_driver_uninstalled");
                _usbipdService.Reinitialize();
                UpdateStatus();
            }
        }
    }

    private async void BtnUpdate_Click(object sender, RoutedEventArgs e)
    {
        UpdateStatusBar(_localization.GetText("update_checking_status", _currentLanguage), Color.FromRgb(52, 152, 219));
        AddLocalizedLog("log_checking_updates");

        try
        {
            var updateInfo = await _updateService.CheckForUpdatesAsync();

            AddLocalizedLog("log_update_status", updateInfo.CurrentVersion, updateInfo.LatestVersion);

            if (updateInfo.UpdateAvailable)
            {
                AddLocalizedLog("log_update_available", updateInfo.LatestVersion);
                ShowUpdateBanner(updateInfo);
            }
            else
            {
                AddLocalizedLog("log_update_latest", updateInfo.CurrentVersion);
                UpdateStatusBar(_localization.GetFormattedText("log_update_latest", _currentLanguage, updateInfo.CurrentVersion), Color.FromRgb(46, 204, 113));
            }
        }
        catch (Exception ex)
        {
            AddLocalizedLog("log_update_failed", ex.Message);
            UpdateStatusBar(_localization.GetFormattedText("update_error_status", _currentLanguage, ex.Message), Color.FromRgb(231, 76, 60));
        }
    }

    private void BtnLanguage_Click(object sender, RoutedEventArgs e)
    {
        if (LocalizationService.IsSystemEnglish() &&
            string.Equals(_currentLanguage, "en", StringComparison.OrdinalIgnoreCase))
        {
            ShowLanguageMenu();
            return;
        }

        ApplySelectedLanguage(LocalizationService.ToggleLanguage(_currentLanguage));
    }

    private void BtnLanguageMenu_Click(object sender, RoutedEventArgs e) => ShowLanguageMenu();

    private void BtnLanguage_MouseRightButtonUp(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        e.Handled = true;
        ShowLanguageMenu();
    }

    private void ShowLanguageMenu()
    {
        var menu = new System.Windows.Controls.ContextMenu();
        foreach (var (code, nativeName) in LocalizationService.LanguageMenuItems)
        {
            var item = new System.Windows.Controls.MenuItem
            {
                Header = $"{nativeName} ({code})",
                IsChecked = string.Equals(_currentLanguage, code, StringComparison.OrdinalIgnoreCase)
            };
            item.Click += (_, _) => ApplySelectedLanguage(code);
            menu.Items.Add(item);
        }
        menu.PlacementTarget = btnLanguageMenu ?? btnLanguage;
        menu.IsOpen = true;
    }

    private void ApplySelectedLanguage(string langCode)
    {
        _currentLanguage = langCode;
        SettingsService.Current.Language = _currentLanguage;
        SettingsService.Save();

        foreach (var dev in _deviceCollection)
        {
            dev.SetLanguage(_currentLanguage);
        }
        dgDevices.Items.Refresh();

        UpdateBadges();
        UpdateUITexts();
        UpdateStatus();
        AddLocalizedLog("log_lang_changed");
    }

    private async void MenuSetNickname_Click(object sender, RoutedEventArgs e)
    {
        if (dgDevices.SelectedItem is not LocalUsbDevice dev)
            return;

        var dialogTitle = _localization.GetText("nickname_prompt_title", _currentLanguage);
        var promptText = _localization.GetFormattedText("nickname_prompt_msg", _currentLanguage, dev.BusId, dev.VidPid);
        var input = PromptForNickname(dialogTitle, promptText, dev.Nickname);
        if (input == null)
            return;

        var cleanNick = DeviceOccupancyService.SanitizeLabel(input);
        var key = DeviceOccupancyService.BuildNicknameKey(dev.VidPid, dev.Serial, dev.BusId);
        SettingsService.Current.DeviceNicknames ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        var busKey = $"bus:{dev.BusId.Trim().ToLowerInvariant()}";
        if (string.IsNullOrEmpty(cleanNick))
        {
            SettingsService.Current.DeviceNicknames.Remove(key);
            SettingsService.Current.DeviceNicknames.Remove(busKey);
            AddLocalizedLog("log_nickname_cleared", dev.BusId);
        }
        else
        {
            SettingsService.Current.DeviceNicknames[key] = cleanNick;
            if (!string.Equals(key, busKey, StringComparison.OrdinalIgnoreCase))
                SettingsService.Current.DeviceNicknames.Remove(busKey);
            AddLocalizedLog("log_nickname_saved", dev.BusId, cleanNick);
        }

        SettingsService.Save();
        await RefreshDeviceListAsync();
    }

    private string? PromptForNickname(string title, string prompt, string initialValue)
    {
        var win = new Window
        {
            Title = title,
            Width = 420,
            Height = 190,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Owner = this,
            ResizeMode = ResizeMode.NoResize,
            FlowDirection = LocalizationService.GetFlowDirection(_currentLanguage),
            Background = TryFindResource("BgPrimary") as System.Windows.Media.Brush ?? System.Windows.Media.Brushes.DimGray
        };

        var panel = new System.Windows.Controls.StackPanel { Margin = new Thickness(16) };
        panel.Children.Add(new System.Windows.Controls.TextBlock
        {
            Text = prompt,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 10),
            Foreground = TryFindResource("TextPrimary") as System.Windows.Media.Brush ?? System.Windows.Media.Brushes.White
        });

        var box = new System.Windows.Controls.TextBox
        {
            Text = initialValue ?? "",
            MaxLength = 64,
            Padding = new Thickness(6, 4, 6, 4),
            Background = TryFindResource("BgSecondary") as System.Windows.Media.Brush ?? System.Windows.Media.Brushes.Black,
            Foreground = TryFindResource("TextPrimary") as System.Windows.Media.Brush ?? System.Windows.Media.Brushes.White
        };
        panel.Children.Add(box);

        var buttons = new System.Windows.Controls.StackPanel
        {
            Orientation = System.Windows.Controls.Orientation.Horizontal,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Right,
            Margin = new Thickness(0, 14, 0, 0)
        };
        var btnCancel = new System.Windows.Controls.Button
        {
            Content = _localization.GetText("btn_cancel", _currentLanguage),
            Width = 85,
            Margin = new Thickness(0, 0, 8, 0),
            IsCancel = true
        };
        var btnOk = new System.Windows.Controls.Button
        {
            Content = _localization.GetText("btn_save", _currentLanguage),
            Width = 85,
            IsDefault = true
        };
        btnOk.Click += (_, _) => { win.DialogResult = true; win.Close(); };
        buttons.Children.Add(btnCancel);
        buttons.Children.Add(btnOk);
        panel.Children.Add(buttons);
        win.Content = panel;
        box.Focus();
        box.SelectAll();

        return win.ShowDialog() == true ? box.Text : null;
    }

    private void BtnTheme_Click(object sender, RoutedEventArgs e)
    {
        _currentTheme = _currentTheme == "dark" ? "light" : "dark";
        ThemeService.ApplyTheme(_currentTheme);
        btnTheme.Content = ThemeService.GetThemeIcon(_currentTheme);
        AddLocalizedLog("log_theme_changed", _currentTheme == "dark" ? "Dark" : "Light");

        SettingsService.Current.Theme = _currentTheme;
        SettingsService.Save();
    }

    private void UpdateUITexts()
    {
        var title = $"{_localization.GetText("title", _currentLanguage)} v{UpdateService.CurrentVersion}";
        Title = $"🌐 {title}";
        txtHeaderTitle.Text = title;
        txtSubtitle.Text = _localization.GetText("subtitle", _currentLanguage);

        ipBadge.ToolTip = _localization.GetText("tip_ip_badge", _currentLanguage);
        btnClient.ToolTip = _localization.GetText("tip_client_btn", _currentLanguage);
        btnLanguage.ToolTip = _localization.GetText("tip_lang_btn", _currentLanguage);
        if (btnLanguageMenu != null) btnLanguageMenu.ToolTip = _localization.GetText("tooltip_lang_menu", _currentLanguage);
        if (txtEmptyHint != null) txtEmptyHint.Text = _localization.GetText("empty_devices_hint", _currentLanguage);
        if (emptyHintBanner != null) emptyHintBanner.Visibility = _deviceCollection.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        btnTheme.ToolTip = _localization.GetText("tip_theme_btn", _currentLanguage);
        btnUpdate.ToolTip = _localization.GetText("tip_update_btn", _currentLanguage);
        btnSettings.ToolTip = _localization.GetText("tip_settings_btn", _currentLanguage);
        btnTray.ToolTip = _localization.GetText("tip_tray_btn", _currentLanguage);

        btnClient.Content = _localization.GetText("btn_client", _currentLanguage);
        FlowDirection = LocalizationService.GetFlowDirection(_currentLanguage);
        btnLanguage.Content = LocalizationService.GetLanguageBadge(_currentLanguage);
        btnTheme.Content = ThemeService.GetThemeIcon(_currentTheme);
        btnUpdate.Content = "⬆️";
        btnSettings.Content = "⚙️";
        btnTray.Content = "🔽";

        btnShareAll.Content = _localization.GetText("btn_share_all", _currentLanguage);
        btnDiagnostics.Content = _localization.GetText("btn_diagnostics", _currentLanguage);
        btnRefresh.Content = _localization.GetText("btn_refresh", _currentLanguage);
        btnUninstall.Content = _localization.GetText("btn_uninstall", _currentLanguage);

        txtDevicesHeader.Text = _localization.GetText("header_devices", _currentLanguage);
        txtLogHeader.Text = _localization.GetText("header_log", _currentLanguage);
        btnExportLog.Content = _localization.GetText("btn_export_log", _currentLanguage);
        btnExportLog.ToolTip = _localization.GetText("tooltip_export_log", _currentLanguage);
        btnClearLog.Content = _localization.GetText("btn_clear", _currentLanguage);

        colBusId.Header = _localization.GetText("col_busid", _currentLanguage);
        colVidPid.Header = _localization.GetText("col_vid_pid", _currentLanguage);
        colDeviceName.Header = _localization.GetText("col_device", _currentLanguage);
        colType.Header = _localization.GetText("col_type", _currentLanguage);
        colStatus.Header = _localization.GetText("col_status", _currentLanguage);
        colAction.Header = _localization.GetText("col_action", _currentLanguage);
        if (menuSetNickname != null)
            menuSetNickname.Header = _localization.GetText("menu_set_nickname", _currentLanguage);

        txtDeviceCount.Text = _localization.GetFormattedText("device_count", _currentLanguage, _deviceCollection.Count);

        if (_trayOpenItem != null)
            _trayOpenItem.Text = _localization.GetText("tray_open", _currentLanguage);
        if (_trayAutoCheckUpdatesItem != null)
            _trayAutoCheckUpdatesItem.Text = _localization.GetText("chk_auto_check_updates", _currentLanguage);
        if (_trayExitItem != null)
            _trayExitItem.Text = _localization.GetText("tray_exit", _currentLanguage);

        RefreshUpdateBannerTexts();
        RenderLogs();
    }

    private static readonly TimeSpan CaptureFailedToastInterval = TimeSpan.FromMinutes(1);
    private readonly Dictionary<string, DateTime> _captureFailedToasts = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Tells the owner why a client cannot get a device. Clients retry, so the toast is not repeated each time.</summary>
    private void OnCaptureFailed(string busId, string deviceName, UsbCaptureFailure failure)
    {
        Dispatcher.BeginInvoke(() =>
        {
            string name = _deviceCollection.FirstOrDefault(d => d.BusId == busId)?.DisplayName ?? deviceName;
            string key = failure == UsbCaptureFailure.InUseOnHost ? "log_capture_in_use" : "log_capture_needs_admin";

            string toastKey = $"{busId}|{failure}";
            if (_captureFailedToasts.TryGetValue(toastKey, out var last) && DateTime.UtcNow - last < CaptureFailedToastInterval)
                return;
            _captureFailedToasts[toastKey] = DateTime.UtcNow;

            AddLocalizedLog(key, name, busId);
            NotificationService.ShowToast(
                _localization.GetText("title", _currentLanguage),
                _localization.GetFormattedText(key, _currentLanguage, name, busId),
                NotificationType.Warning,
                _notifyIcon);
        });
    }

    private void OnLogMessage(object? sender, string message)
    {
        if (message.Contains("sharing device", StringComparison.OrdinalIgnoreCase))
        {
            var busId = message.Split(' ').LastOrDefault()?.TrimEnd('.');
            AddLocalizedLog("log_sharing_device", busId ?? "");
        }
        else if (message.Contains("is now shared", StringComparison.OrdinalIgnoreCase))
        {
            var parts = message.Split(' ');
            var busId = parts.Length > 2 ? parts[2] : "";
            AddLocalizedLog("log_device_shared", busId);
        }
        else if (message.Contains("stopping share", StringComparison.OrdinalIgnoreCase))
        {
            var busId = message.Split(' ').LastOrDefault()?.TrimEnd('.');
            AddLocalizedLog("log_stopping_device", busId ?? "");
        }
        else if (message.Contains("is no longer shared", StringComparison.OrdinalIgnoreCase))
        {
            var parts = message.Split(' ');
            var busId = parts.Length > 2 ? parts[2] : "";
            AddLocalizedLog("log_device_stopped", busId);
        }
        else
        {
            Log(message);
        }
    }

    private void AddLocalizedLog(string key, params object[] args)
    {
        var entry = new ServerLogEntry(DateTime.Now, key, args, null);
        lock (_logHistory)
        {
            _logHistory.Add(entry);
            if (_logHistory.Count > 500) _logHistory.RemoveAt(0);
        }
        Dispatcher.Invoke(() =>
        {
            txtLog.AppendText($"[{entry.Timestamp:HH:mm:ss}] {_localization.GetFormattedText(key, _currentLanguage, args)}\n");
            txtLog.ScrollToEnd();
        });
    }

    private void Log(string message)
    {
        var entry = new ServerLogEntry(DateTime.Now, null, Array.Empty<object>(), message);
        lock (_logHistory)
        {
            _logHistory.Add(entry);
            if (_logHistory.Count > 500) _logHistory.RemoveAt(0);
        }
        Dispatcher.Invoke(() =>
        {
            txtLog.AppendText($"[{entry.Timestamp:HH:mm:ss}] {message}\n");
            txtLog.ScrollToEnd();
        });
    }

    private void RenderLogs()
    {
        Dispatcher.Invoke(() =>
        {
            txtLog.Clear();
            lock (_logHistory)
            {
                foreach (var entry in _logHistory)
                {
                    string text = entry.Key != null
                        ? _localization.GetFormattedText(entry.Key, _currentLanguage, entry.Args)
                        : (entry.RawMessage ?? string.Empty);
                    txtLog.AppendText($"[{entry.Timestamp:HH:mm:ss}] {text}\n");
                }
            }
            txtLog.ScrollToEnd();
        });
    }

    private void UpdateStatusBar(string message, Color color)
    {
        Dispatcher.Invoke(() =>
        {
            txtStatus.Text = message;
            txtStatus.Foreground = new SolidColorBrush(color);
        });
    }

    protected override void OnClosed(EventArgs e)
    {
        Microsoft.Win32.SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        _refreshTimer.Stop();
        _usbipdService.Dispose();
        _discoveryService.Dispose();
        _tlsTunnelService?.Dispose();
        _portForwarderService?.Dispose();
        _portForwarderService = null;

        if (_notifyIcon != null)
        {
            try
            {
                _notifyIcon.Visible = false;
                _notifyIcon.Dispose();
            }
            catch { }
            _notifyIcon = null;
        }

        base.OnClosed(e);
    }
}
