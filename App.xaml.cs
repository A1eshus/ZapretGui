using System;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Threading;

namespace ZapretGui;

public partial class App : Application
{
    private Mutex? _mutex;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _mutex = new Mutex(true, @"Local\ZapretGui.SingleInstance", out bool created);
        if (!created)
        {
            MessageBox.Show("Zapret GUI уже запущен. Ищите значок в системном трее.",
                "Zapret GUI", MessageBoxButton.OK, MessageBoxImage.Information);
            _mutex.Dispose();
            _mutex = null;
            Shutdown();
            return;
        }

        DispatcherUnhandledException += OnUnhandledException;

        var window = new MainWindow();
        MainWindow = window;
        if (!window.StartHidden)
            window.Show();
    }

    private void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        try
        {
            File.AppendAllText(Path.Combine(AppPaths.AppDir, "crash.log"),
                $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {e.Exception}{Environment.NewLine}{Environment.NewLine}");
        }
        catch { /* ignore */ }

        MessageBox.Show("Непредвиденная ошибка:\n" + e.Exception.Message + "\n\nПодробности записаны в crash.log",
            "Zapret GUI", MessageBoxButton.OK, MessageBoxImage.Error);
        e.Handled = true;
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try { _mutex?.ReleaseMutex(); } catch { /* not owned */ }
        _mutex?.Dispose();
        base.OnExit(e);
    }
}
