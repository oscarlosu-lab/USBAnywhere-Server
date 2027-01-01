/*
 * USBAnywhere Server - Application Entry Point
 * Copyright (c) 2025-2026 oscarlosu-lab
 * https://github.com/oscarlosu-lab/USBAnywhere-Server
 */

using System.ComponentModel;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using USBAnywhere.Server.Services;

namespace USBAnywhere.Server;

/// <summary>
/// Main application class with single instance protection and robust exception handling.
/// </summary>
public partial class App : System.Windows.Application
{
    private const string SingleInstanceMutexName = "Global\\USBAnywhere_Server_SingleInstance_Mutex";
    private static Mutex? _singleInstanceMutex;
    private static bool _ownsSingleInstanceMutex;

    protected override void OnStartup(StartupEventArgs e)
    {
        bool installVBox = e.Args.Any(a => a.Equals("--install-vbox-drivers", StringComparison.OrdinalIgnoreCase));
        bool uninstallVBox = e.Args.Any(a => a.Equals("--uninstall-vbox-drivers", StringComparison.OrdinalIgnoreCase));
        bool ensureVBox = e.Args.Any(a => a.Equals("--ensure-vbox-drivers", StringComparison.OrdinalIgnoreCase));
        if (installVBox || uninstallVBox || ensureVBox)
        {
            using var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
            bool isAdmin = new System.Security.Principal.WindowsPrincipal(identity)
                .IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
            if (!isAdmin)
            {
                Environment.Exit(1);
                return;
            }

            string driversDir = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "drivers");
            if (ensureVBox && !NativeVBoxDriverInstaller.NeedsDriverUpdate(driversDir))
            {
                Environment.Exit(0);
                return;
            }

            var res = (installVBox || ensureVBox)
                ? NativeVBoxDriverInstaller.InstallSignedDrivers(driversDir)
                : NativeVBoxDriverInstaller.UninstallVBoxUsbMonService();
            Environment.Exit(res.Success ? 0
                : res.Message == NativeVBoxDriverInstaller.RebootRequiredMessage ? NativeVBoxDriverInstaller.RebootRequiredExitCode
                : 1);
            return;
        }

        // Called by the installer, before it removes SnakeUSBIP Server.
        if (e.Args.Any(a => a.Equals("--adopt-snakeusbip", StringComparison.OrdinalIgnoreCase)))
        {
            LogService.Initialize();
            bool adopted = true;
            if (FirewallService.IsLegacyRuleConfigured())
            {
                adopted = Task.Run(() => FirewallService.CreateRuleAsync()).GetAwaiter().GetResult();
            }
            StartupService.AdoptLegacyRegistration();
            Environment.Exit(adopted ? 0 : 1);
            return;
        }

        _singleInstanceMutex = new Mutex(true, SingleInstanceMutexName, out bool createdNew);
        _ownsSingleInstanceMutex = createdNew;

        if (!createdNew)
        {
            if (!e.Args.Any(a => a.Equals("--minimized", StringComparison.OrdinalIgnoreCase)))
            {
                string sysLang = LocalizationService.DetectSystemLanguage();
                string singleInstanceMsg = new LocalizationService().GetText("app_already_running", sysLang);
                System.Windows.MessageBox.Show(
                    singleInstanceMsg,
                    "USBAnywhere Server",
                    System.Windows.MessageBoxButton.OK,
                    System.Windows.MessageBoxImage.Information);
            }
            Shutdown();
            return;
        }

        base.OnStartup(e);

        // Initialize logging first (before anything can fail)
        LogService.Initialize();
        LogService.Info("Application starting...");
        LogService.Info(PathService.GetDiagnosticReport());

        // Clean old logs (keep 7 days)
        LogService.CleanupOldLogs(7);

        // Hook global exception handlers
        SetupExceptionHandlers();

        LogService.Info("Startup complete");
    }

    private void SetupExceptionHandlers()
    {
        // UI thread exceptions
        DispatcherUnhandledException += OnDispatcherUnhandledException;

        // Non-UI thread exceptions
        AppDomain.CurrentDomain.UnhandledException += OnUnhandledException;

        // Task exceptions (async/await)
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;

        LogService.Info("Exception handlers configured");
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        LogService.Exception(e.Exception, "UI Thread");

        var root = LogService.UnwrapException(e.Exception);
        string detail = $"{root.GetType().Name}: {root.Message}";
        if (!string.IsNullOrEmpty(LogService.CurrentLogFile))
        {
            detail += $"\n\nLog: {LogService.CurrentLogFile}";
        }

        string sysLang = LocalizationService.DetectSystemLanguage();
        var loc = new LocalizationService();
        string title = loc.GetText("ui_error_title", sysLang);
        string msg = loc.GetText("app_unexpected_error", sysLang, detail);

        System.Windows.MessageBox.Show(
            msg,
            title,
            System.Windows.MessageBoxButton.OK,
            System.Windows.MessageBoxImage.Error);

        // Mark as handled to prevent crash (unless critical)
        e.Handled = true;
    }

    private void OnUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        if (e.ExceptionObject is Exception ex)
        {
            LogService.Exception(ex, "AppDomain");
        }
        else
        {
            LogService.Error($"Unknown fatal error: {e.ExceptionObject}");
        }
    }

    private void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        LogService.Exception(e.Exception, "TaskScheduler");

        // Mark as observed to prevent process termination
        e.SetObserved();
    }

    public static bool TryRestartAsAdmin(string? extraArgs = null)
    {
        var exePath = Environment.ProcessPath ?? Process.GetCurrentProcess().MainModule?.FileName;
        if (string.IsNullOrEmpty(exePath))
        {
            LogService.Error("Cannot determine executable path for elevation restart.");
            return false;
        }

        if (_ownsSingleInstanceMutex)
        {
            try { _singleInstanceMutex?.ReleaseMutex(); } catch { }
            _ownsSingleInstanceMutex = false;
        }
        _singleInstanceMutex?.Dispose();
        _singleInstanceMutex = null;

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = exePath,
                Arguments = extraArgs ?? string.Empty,
                UseShellExecute = true,
                Verb = "runas"
            };
            Process.Start(psi);
            Current?.Shutdown();
            return true;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            LogService.Info("Administrator elevation cancelled by user.");
        }
        catch (Exception ex)
        {
            LogService.Error($"Failed to restart as administrator: {ex.Message}");
        }

        _singleInstanceMutex = new Mutex(true, SingleInstanceMutexName, out bool reacquired);
        _ownsSingleInstanceMutex = reacquired;
        return false;
    }

    protected override void OnExit(ExitEventArgs e)
    {
        LogService.Info("Application exiting...");
        if (_ownsSingleInstanceMutex)
        {
            try { _singleInstanceMutex?.ReleaseMutex(); } catch { }
            _ownsSingleInstanceMutex = false;
        }
        _singleInstanceMutex?.Dispose();
        _singleInstanceMutex = null;
        base.OnExit(e);
    }
}
