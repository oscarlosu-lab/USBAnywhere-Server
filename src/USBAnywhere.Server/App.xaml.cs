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
        _singleInstanceMutex = new Mutex(true, SingleInstanceMutexName, out bool createdNew);
        _ownsSingleInstanceMutex = createdNew;

        if (!createdNew)
        {
            if (!e.Args.Any(a => a.Equals("--minimized", StringComparison.OrdinalIgnoreCase)))
            {
                string sysLang = LocalizationService.DetectSystemLanguage();
                string singleInstanceMsg = sysLang == "es"
                    ? "USBAnywhere Server ya se encuentra en ejecución."
                    : "USBAnywhere Server is already running.";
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

        string sysLang = LocalizationService.DetectSystemLanguage();
        string title = sysLang == "es" ? "Error en USBAnywhere Server" : "USBAnywhere Server Error";
        string msg = sysLang == "es"
            ? $"Ocurrió un error inesperado:\n\n{e.Exception.Message}\n\nEl error ha sido registrado en el log."
            : $"An unexpected error occurred:\n\n{e.Exception.Message}\n\nThe error has been logged.";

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
