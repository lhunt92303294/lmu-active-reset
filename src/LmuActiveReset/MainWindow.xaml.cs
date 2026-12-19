// LMU Active Reset - (c) 2026 anonymous developer.
using System.Diagnostics;
using System.Windows;
using System.Windows.Interop;
using Microsoft.Web.WebView2.Core;
using LmuActiveReset.Host;

namespace LmuActiveReset;

public partial class MainWindow : Window
{
    private WebHost? _host;
    private bool _closingDone;
    private Tray? _tray;
    private System.Windows.Threading.DispatcherTimer? _trayTimer;
    private StatusOverlay? _overlay;

    public MainWindow()
    {
        InitializeComponent();
        Title = AppInfo.Name;
        // never start bigger than the screen (laptops); the page scales itself to the window
        var work = SystemParameters.WorkArea;
        if (Width > work.Width) Width = Math.Max(MinWidth, work.Width);
        if (Height > work.Height) Height = Math.Max(MinHeight, work.Height);
        if (MinHeight > work.Height) MinHeight = Math.Max(600, work.Height);
        if (MinWidth > work.Width) MinWidth = Math.Max(900, work.Width);
        SourceInitialized += (_, _) => TitleBar.Attach(this);     // v0.20.1: a title bar in the app's theme
        Loaded += async (_, _) => await StartAsync();
        Closing += OnClosing;
        StateChanged += OnStateChanged;
    }

    /// <summary>Minimize to the notification area while Active Reset is switched on (setting): the reset keeps running.</summary>
    private void OnStateChanged(object? sender, EventArgs e)
    {
        if (WindowState != WindowState.Minimized || _host == null || !_host.Reset.TrayWanted) return;
        _tray ??= new Tray(this, () => _host.Reset.ShortStatus(), () => Close());
        _tray.HideToTray();
        if (_trayTimer == null)
        {
            _trayTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            _trayTimer.Tick += (_, _) => { if (_tray?.Hidden == true) _tray.UpdateText(); };
            _trayTimer.Start();
        }
    }

    /// <summary>Active Reset must detach from LMU before the app ends (never in the middle of a restore).</summary>
    private async void OnClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (_tray?.Hidden == true) _tray.Restore();          // show the "Disconnecting…" text while Active Reset detaches
        if (!e.Cancel) { _overlay?.Shutdown(); _overlay = null; }
        if (_closingDone || _host == null || !_host.Reset.HasListener)
        {
            _trayTimer?.Stop();
            _tray?.Dispose();
        }
        if (_closingDone || _host == null) { _host?.Reset.Dispose(); _host?.Logger.Dispose(); return; }
        if (!_host.Reset.HasListener) { _host.Reset.Dispose(); _host.Logger.Dispose(); return; }
        e.Cancel = true;
        StartupText.Text = "Disconnecting Active Reset from LMU…";
        StartupText.Visibility = Visibility.Visible;
        Web.Visibility = Visibility.Hidden;
        try { await _host.Reset.StopAsync(TimeSpan.FromSeconds(20)); }
        catch (Exception ex) { AppInfo.Log("Closing: " + ex); }
        _host.Reset.Dispose();
        _host.Logger.Dispose();
        _closingDone = true;
        _trayTimer?.Stop();
        _tray?.Dispose();
        Close();
    }

    /// <summary>"Open Active Reset" from the overlay menu.</summary>
    private void BringToFront()
    {
        if (_tray?.Hidden == true) { _tray.Restore(); return; }
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Show();
        Activate();
    }

    private async Task StartAsync()
    {
        Web.DefaultBackgroundColor = System.Drawing.Color.FromArgb(255, 10, 14, 19);
        try
        {
            string dataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                AppInfo.Name, "WebView2");
            var env = await CoreWebView2Environment.CreateAsync(null, dataDir);
            await Web.EnsureCoreWebView2Async(env);
        }
        catch (Exception e)
        {
            AppInfo.Log("WebView2: " + e);
            var r = MessageBox.Show(
                "The Microsoft Edge WebView2 Runtime is needed to show the app window, but it could not be started.\n\n" +
                e.Message + "\n\nOpen the download page now?", AppInfo.Name, MessageBoxButton.YesNo, MessageBoxImage.Error);
            if (r == MessageBoxResult.Yes)
                Process.Start(new ProcessStartInfo("https://developer.microsoft.com/microsoft-edge/webview2/") { UseShellExecute = true });
            Close();
            return;
        }

        var core = Web.CoreWebView2;
        core.Settings.AreDevToolsEnabled = Environment.GetEnvironmentVariable("LMU_ACTIVE_RESET_DEVTOOLS") == "1";
        core.Settings.IsStatusBarEnabled = false;
        core.Settings.AreDefaultContextMenusEnabled = true;
        core.Settings.IsZoomControlEnabled = true;
        // links that would open a new window are never opened inside the app
        core.NewWindowRequested += (_, a) => a.Handled = true;

        _host = new WebHost(core, Dispatcher);
        // v0.17.3: files dropped on the Telemetry page. The page only sees a dropped file's name; it posts the files here and
        // gets their paths back (only from the app's own page, only MoTeC logs and LMU recordings).
        core.WebMessageReceived += (_, a) =>
        {
            try
            {
                if (!a.Source.StartsWith(WebHost.Origin, StringComparison.OrdinalIgnoreCase)) return;
                string? msg = null;
                try { msg = a.TryGetWebMessageAsString(); } catch (ArgumentException) { }
                if (msg != "telemetry-files" || a.AdditionalObjects == null) return;
                var paths = new List<string>();
                foreach (var o in a.AdditionalObjects)
                    if (o is CoreWebView2File f && !string.IsNullOrEmpty(f.Path)
                        && (f.Path.EndsWith(".ld", StringComparison.OrdinalIgnoreCase) || f.Path.EndsWith(".duckdb", StringComparison.OrdinalIgnoreCase)))
                        paths.Add(f.Path);
                core.PostWebMessageAsJson(System.Text.Json.JsonSerializer.Serialize(new { type = "telemetry-files", paths }));
            }
            catch (Exception e) { AppInfo.Log("Dropped files: " + e.Message); }
        };
        // the new setup is running: close (Active Reset detaches from LMU first), the setup waits for that
        _host.Updates.CloseApp = () => Dispatcher.BeginInvoke(() => Close());
        // wheel and button-box buttons for Active Reset (Raw Input, also while LMU is the active window)
        try
        {
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            var reset = _host.Reset;
            HwndSource.FromHwnd(hwnd)?.AddHook((IntPtr h, int msg, IntPtr wParam, IntPtr lParam, ref bool handled) =>
            {
                if (msg is 0x00FF or 0x00FE) reset.Wheel.OnMessage(msg, wParam, lParam);
                return IntPtr.Zero;
            });
            reset.Wheel.Attach(hwnd);
        }
        catch (Exception e) { AppInfo.Log("Controller input: " + e); }
        try { _overlay = new StatusOverlay(_host.Reset, BringToFront); }
        catch (Exception e) { AppInfo.Log("Overlay: " + e); }
        StartupText.Visibility = Visibility.Collapsed;
        core.Navigate(WebHost.Origin + "/");
    }
}
