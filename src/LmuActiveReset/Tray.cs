// LMU Active Reset - (c) 2026 anonymous developer.
using WinForms = System.Windows.Forms;

namespace LmuActiveReset;

/// <summary>Icon in the Windows notification area. While Active Reset is switched on, minimizing the window hides it to the
/// tray (Active Reset keeps running); double-click or "Open" brings it back, "Exit" closes the app normally.</summary>
public sealed class Tray : IDisposable
{
    private readonly System.Windows.Window _window;
    private readonly Func<string> _status;
    private readonly Action _exit;
    private WinForms.NotifyIcon? _icon;
    private System.Drawing.Icon? _iconImage;
    private bool _tipShown;

    public Tray(System.Windows.Window window, Func<string> status, Action exit)
    {
        _window = window;
        _status = status;
        _exit = exit;
    }

    public bool Hidden => _icon != null && !_window.IsVisible;

    private WinForms.NotifyIcon Icon()
    {
        if (_icon != null) return _icon;
        try
        {
            var res = System.Windows.Application.GetResourceStream(new Uri("pack://application:,,,/Assets/app.ico"));
            if (res != null)
                using (var s = res.Stream)
                    _iconImage = new System.Drawing.Icon(s, WinForms.SystemInformation.SmallIconSize);
        }
        catch (Exception e) { AppInfo.Log("Tray icon: " + e.Message); }
        var menu = new WinForms.ContextMenuStrip();
        menu.Items.Add("Open " + AppInfo.Name, null, (_, _) => Restore());
        menu.Items.Add(new WinForms.ToolStripSeparator());
        menu.Items.Add("Exit", null, (_, _) => { Restore(); _exit(); });
        _icon = new WinForms.NotifyIcon
        {
            Icon = _iconImage ?? System.Drawing.SystemIcons.Application,
            ContextMenuStrip = menu,
            Text = AppInfo.Name,
        };
        _icon.DoubleClick += (_, _) => Restore();
        _icon.BalloonTipClicked += (_, _) => Restore();
        return _icon;
    }

    /// <summary>Hide the window and show the tray icon.</summary>
    public void HideToTray()
    {
        var icon = Icon();
        UpdateText();
        icon.Visible = true;
        _window.Hide();
        if (!_tipShown)
        {
            _tipShown = true;
            icon.ShowBalloonTip(4000, AppInfo.Name, "Active Reset keeps running in the background. Double-click the icon to open the app.",
                WinForms.ToolTipIcon.Info);
        }
    }

    /// <summary>Show the window again and remove the tray icon.</summary>
    public void Restore()
    {
        _window.Show();
        if (_window.WindowState == System.Windows.WindowState.Minimized) _window.WindowState = System.Windows.WindowState.Normal;
        _window.Activate();
        if (_icon != null) _icon.Visible = false;
    }

    /// <summary>Tooltip with the Active Reset status (Windows allows at most 127 characters).</summary>
    public void UpdateText()
    {
        if (_icon == null) return;
        string t = AppInfo.Name + " - Active Reset: " + _status();
        _icon.Text = t.Length > 127 ? t[..124] + "..." : t;
    }

    public void Dispose()
    {
        if (_icon != null)
        {
            _icon.Visible = false;
            _icon.Dispose();
            _icon = null;
        }
        _iconImage?.Dispose();
    }
}
