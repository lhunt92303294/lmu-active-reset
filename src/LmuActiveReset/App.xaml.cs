// LMU Active Reset - (c) 2026 anonymous developer.
using System.Globalization;
using System.Windows;
using System.Windows.Threading;

namespace LmuActiveReset;

public partial class App : Application
{
    private static Mutex? _single;

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hwnd);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hwnd, int cmd);

    private void OnStartup(object sender, StartupEventArgs e)
    {
        // v0.24.0: the windowless watcher for the pause after a restore (PauseGuard)
        if (Reset.PauseGuard.RunIfAsked(e.Args)) { Shutdown(); return; }
        // Only one copy: two copies would each start a reset listener on the same LMU process and break each other.
        _single = new Mutex(true, AppInfo.MutexName, out bool first);
        if (!first)
        {
            try
            {
                using var me = System.Diagnostics.Process.GetCurrentProcess();
                foreach (var p in System.Diagnostics.Process.GetProcessesByName(me.ProcessName))
                    using (p)
                        if (p.Id != me.Id && p.MainWindowHandle != IntPtr.Zero)
                        {
                            ShowWindow(p.MainWindowHandle, 9);      // SW_RESTORE
                            SetForegroundWindow(p.MainWindowHandle);
                        }
            }
            catch { /* best effort */ }
            Shutdown();
            return;
        }

        // Every number in the API uses a dot as decimal separator, whatever the Windows language is.
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
        CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.InvariantCulture;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        CultureInfo.CurrentUICulture = CultureInfo.InvariantCulture;

        DispatcherUnhandledException += OnDispatcherException;
        AppDomain.CurrentDomain.UnhandledException += (_, a) => AppInfo.Log("Unhandled: " + a.ExceptionObject);
        TaskScheduler.UnobservedTaskException += (_, a) => { AppInfo.Log("Task: " + a.Exception); a.SetObserved(); };

        var w = new MainWindow();
        MainWindow = w;
        w.Show();
    }

    private void OnDispatcherException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        AppInfo.Log("UI: " + e.Exception);
        MessageBox.Show("Something went wrong:\n\n" + e.Exception.Message + "\n\nDetails were written to error.log.",
            AppInfo.Name, MessageBoxButton.OK, MessageBoxImage.Error);
        e.Handled = true;
    }

    private void OnExit(object sender, ExitEventArgs e) { }
}
