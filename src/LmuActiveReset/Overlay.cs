// LMU Active Reset - (c) 2026 anonymous developer.
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;
using LmuActiveReset.Reset;

namespace LmuActiveReset;

/// <summary>
/// Small always-on-top status pill for Active Reset. It never takes the keyboard focus away from LMU, can be dragged
/// anywhere (the position is remembered) and, when locked, lets every click through to the game.
/// LMU must run in borderless or windowed mode: Windows draws nothing over a game in exclusive fullscreen.
/// </summary>
public sealed class StatusOverlay : Window
{
    private readonly ResetController _reset;
    private readonly Action _openApp;
    private readonly DispatcherTimer _timer;
    private readonly Border _card;
    private readonly Ellipse _dot;
    private readonly DropShadowEffect _glow;
    private readonly TextBlock _title, _text;
    private readonly Border _countChip;
    private readonly TextBlock _count;
    private readonly ScaleTransform _scale = new(1, 1);
    private readonly ScaleTransform _pulse = new(1, 1);
    private IntPtr _hwnd;
    private bool _locked, _placed, _fromSaved, _closing, _movable;
    private string? _lastFlash;
    private double _lastFlashAge = double.MaxValue;
    private int _topmostTick;
    private bool _counting;

    private static readonly Color Green = Color.FromRgb(0x22, 0xc5, 0x5e);
    private static readonly Color Teal = Color.FromRgb(0x2d, 0xd4, 0xbf);
    private static readonly Color Amber = Color.FromRgb(0xf5, 0x9e, 0x0b);
    private static readonly Color Red = Color.FromRgb(0xef, 0x44, 0x44);
    private static readonly Color Grey = Color.FromRgb(0x8b, 0x93, 0xa1);
    private static Color Brand = Color.FromRgb(0x2e, 0xe6, 0xff);            // save: the app's accent colour (cyan by default)

    /// <summary>The save colour follows the accent chosen under Settings -> Appearance (same values as style.css, dark).</summary>
    public static void SetAccent(string accent, string? custom = null) => Brand = accent switch
    {
        "custom" when custom is { Length: 7 } && custom[0] == '#' && int.TryParse(custom.AsSpan(1), System.Globalization.NumberStyles.HexNumber, null, out int rgb)
            => Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb),
        "red" => Color.FromRgb(0xff, 0x3b, 0x4a),
        "orange" => Color.FromRgb(0xff, 0x9a, 0x1f),
        "green" => Color.FromRgb(0x2e, 0xf0, 0x8a),
        "pink" => Color.FromRgb(0xff, 0x4f, 0xb8),
        _ => Color.FromRgb(0x2e, 0xe6, 0xff),
    };
    private static readonly Color Blue = Color.FromRgb(0xa7, 0x8b, 0xfa);    // restore: violet

    public StatusOverlay(ResetController reset, Action openApp)
    {
        _reset = reset;
        _openApp = openApp;
        Title = "Active Reset overlay";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        Focusable = false;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = -10000;
        Top = -10000;

        var font = new FontFamily("Segoe UI Variable Text, Segoe UI");
        _glow = new DropShadowEffect { BlurRadius = 10, ShadowDepth = 0, Opacity = 0.9, Color = Grey };
        _dot = new Ellipse { Width = 10, Height = 10, Fill = new SolidColorBrush(Grey), Effect = _glow, VerticalAlignment = VerticalAlignment.Center };
        _title = new TextBlock
        {
            Text = "ACTIVE RESET", FontFamily = font, FontSize = 9.5, FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(Color.FromArgb(0xb0, 0xff, 0xff, 0xff)),
        };
        _text = new TextBlock
        {
            Text = "Waiting for LMU", FontFamily = font, FontSize = 14, FontWeight = FontWeights.SemiBold,
            Foreground = Brushes.White, Margin = new Thickness(0, -1, 0, 0),
        };
        _count = new TextBlock { FontFamily = font, FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White };
        _countChip = new Border
        {
            CornerRadius = new CornerRadius(8), Padding = new Thickness(8, 3, 8, 3), Margin = new Thickness(14, 0, 0, 0),
            Background = new SolidColorBrush(Color.FromArgb(0x22, 0xff, 0xff, 0xff)), VerticalAlignment = VerticalAlignment.Center,
            Child = _count, ToolTip = "Restores of this checkpoint",
        };
        var texts = new StackPanel { Margin = new Thickness(11, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        texts.Children.Add(_title);
        texts.Children.Add(_text);
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(_dot);
        row.Children.Add(texts);
        row.Children.Add(_countChip);
        _card = new Border
        {
            CornerRadius = new CornerRadius(14), Padding = new Thickness(14, 9, 14, 10), Margin = new Thickness(12),
            BorderThickness = new Thickness(1), BorderBrush = new SolidColorBrush(Color.FromArgb(0x30, 0xff, 0xff, 0xff)),
            Background = new SolidColorBrush(Color.FromArgb(0xb8, 0x10, 0x12, 0x16)), Child = row,
            Effect = new DropShadowEffect { BlurRadius = 16, ShadowDepth = 2, Opacity = 0.35, Color = Colors.Black },
            RenderTransformOrigin = new Point(0.5, 0.5),
            RenderTransform = _pulse,
            Cursor = Cursors.SizeAll,
        };
        Content = new Grid { LayoutTransform = _scale, Children = { _card } };

        var menu = new ContextMenu();
        var lockItem = new MenuItem { Header = "Lock position (clicks go through)" };
        lockItem.Click += (_, _) => Try(() => _reset.SetOverlay(new System.Text.Json.Nodes.JsonObject { ["lock"] = true, ["preview"] = false }));
        var hideItem = new MenuItem { Header = "Hide overlay" };
        hideItem.Click += (_, _) => Try(() => _reset.SetOverlay(new System.Text.Json.Nodes.JsonObject { ["show"] = false, ["preview"] = false }));
        var openItem = new MenuItem { Header = "Open " + AppInfo.Name };
        openItem.Click += (_, _) => _openApp();
        var doneItem = new MenuItem { Header = "Done moving" };
        doneItem.Click += (_, _) => Try(() => _reset.SetOverlay(new System.Text.Json.Nodes.JsonObject { ["preview"] = false }));
        menu.Opened += (_, _) => doneItem.Visibility = _movable ? Visibility.Visible : Visibility.Collapsed;
        menu.Items.Add(doneItem);
        menu.Items.Add(lockItem);
        menu.Items.Add(hideItem);
        menu.Items.Add(new Separator());
        menu.Items.Add(openItem);
        _card.ContextMenu = menu;

        _card.MouseLeftButtonDown += OnDrag;
        SourceInitialized += (_, _) =>
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            ApplyStyles(false);
        };
        Closing += (_, e) => { if (!_closing) e.Cancel = true; };

        _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(120) };
        _timer.Tick += (_, _) => Refresh();
        _timer.Start();
    }

    /// <summary>Close for real (when the app exits).</summary>
    public void Shutdown()
    {
        _closing = true;
        _timer.Stop();
        Close();
    }

    private static void Try(Action a)
    {
        try { a(); }
        catch (Exception e) { AppInfo.Log("Overlay: " + e.Message); }
    }

    private void OnDrag(object sender, MouseButtonEventArgs e)
    {
        if (_locked || e.ButtonState != MouseButtonState.Pressed) return;
        try { DragMove(); }
        catch (InvalidOperationException) { return; }
        Try(() => _reset.SetOverlayPosition(Left, Top));
        _fromSaved = true;
    }

    // ---------------------------------------------------------------- window styles (no focus, no taskbar, click-through)
    private const int GWL_EXSTYLE = -20;
    private const long WS_EX_TRANSPARENT = 0x20, WS_EX_TOOLWINDOW = 0x80, WS_EX_LAYERED = 0x80000, WS_EX_NOACTIVATE = 0x08000000;
    private static readonly IntPtr HWND_TOPMOST = new(-1);
    private const uint SWP_NOSIZE = 0x1, SWP_NOMOVE = 0x2, SWP_NOACTIVATE = 0x10, SWP_NOOWNERZORDER = 0x200;

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern IntPtr SetWindowLongPtr(IntPtr hwnd, int index, IntPtr value);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);

    private void ApplyStyles(bool locked)
    {
        _locked = locked;
        if (_hwnd == IntPtr.Zero) return;
        long ex = GetWindowLongPtr(_hwnd, GWL_EXSTYLE).ToInt64() | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_LAYERED;
        ex = locked ? ex | WS_EX_TRANSPARENT : ex & ~WS_EX_TRANSPARENT;
        SetWindowLongPtr(_hwnd, GWL_EXSTYLE, new IntPtr(ex));
        _card.Cursor = locked ? Cursors.Arrow : Cursors.SizeAll;
    }

    /// <summary>Games in borderless mode sometimes push themselves above other topmost windows: put the overlay back on top.</summary>
    private void KeepOnTop()
    {
        if (_hwnd != IntPtr.Zero)
            SetWindowPos(_hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_NOOWNERZORDER);
    }

    // ---------------------------------------------------------------- content
    private void Refresh()
    {
        ResetController.OverlaySnapshot o;
        try { o = _reset.Overlay(); }
        catch (Exception e) { AppInfo.Log("Overlay: " + e.Message); return; }

        bool counting = o.Countdown != null || o.JustResumed;
        if (counting != _counting) Counting(counting);
        if (!o.Visible)
        {
            if (IsVisible) Hide();
            return;
        }
        if (o.Locked != _locked) ApplyStyles(o.Locked);
        if (Math.Abs(_scale.ScaleX - o.Scale) > 0.001) { _scale.ScaleX = o.Scale; _scale.ScaleY = o.Scale; }
        ((SolidColorBrush)_card.Background).Color = Color.FromArgb((byte)Math.Round(255 * o.Opacity), 0x10, 0x12, 0x16);

        var (text, color) = Describe(o);
        bool flashing = o.Flash != null && o.FlashAgeMs < 1600;
        if (flashing)
        {
            (text, color) = o.Flash switch
            {
                "save" => (o.SavedKmh is double k ? $"Checkpoint saved · {Math.Round(k)} km/h" : "Checkpoint saved", Brand),
                "restore" => ("Restored", Blue),
                _ => ("Rejected", Red),
            };
            // a new event: short pulse (the snapshot age falls back to ~0 for every new event)
            if (o.Flash != _lastFlash || o.FlashAgeMs < _lastFlashAge) Pulse();
        }
        _lastFlash = o.Flash;
        _lastFlashAge = o.FlashAgeMs;

        if (counting)                                     // v0.24.0: the pause after a restore
        {
            flashing = true;
            (text, color) = o.JustResumed ? ("GO", Green) : o.MenuOpen ? ("Close LMU's menu", Amber)
                : (Math.Max(1, (int)Math.Ceiling(o.Countdown ?? 1)).ToString(System.Globalization.CultureInfo.InvariantCulture), Blue);
            double size = o.MenuOpen ? 14 : 40;
            if (_text.FontSize != size) _text.FontSize = size;
            if (_text.Text != text) Pulse();
        }
        if (_text.Text != text) _text.Text = text;
        SetDot(color, o.Phase is "starting" || flashing);
        ((SolidColorBrush)_card.BorderBrush).Color = flashing ? Color.FromArgb(0xc0, color.R, color.G, color.B) : Color.FromArgb(0x30, 0xff, 0xff, 0xff);
        _movable = o.Preview;
        _title.Text = counting ? (o.JustResumed ? "DRIVE" : "DRIVING GOES ON IN") : o.Preview ? "ACTIVE RESET · DRAG TO MOVE" : o.Basic ? "ACTIVE RESET · POSITION" : "ACTIVE RESET";
        bool showCount = !counting && (o.Checkpoint && o.Phase is "active" or "paused");
        _countChip.Visibility = showCount ? Visibility.Visible : Visibility.Collapsed;
        if (showCount) _count.Text = "↺ " + o.Restores;

        if (_placed && _fromSaved && o.X == null) _placed = false;      // "Reset position" in the app
        if (!IsVisible) Show();
        if (!_placed) Place(o);
        if (++_topmostTick % 8 == 0) KeepOnTop();
    }

    /// <summary>The countdown: large numbers in a card that keeps its width, read more often than the status.</summary>
    private void Counting(bool on)
    {
        _counting = on;
        _card.MinWidth = on ? Math.Max(190, _card.ActualWidth) : 0;
        if (!on) _text.FontSize = 14;
        _timer.Interval = TimeSpan.FromMilliseconds(on ? 40 : 120);
    }

    private static (string, Color) Describe(ResetController.OverlaySnapshot o) => o.Phase switch
    {
        "active" => o.Checkpoint ? ("Checkpoint ready", Green) : ("Ready · save a checkpoint", Teal),
        "paused" => ("Paused", Amber),
        "starting" => ("Connecting…", Amber),
        "blocked" => ("Blocked · Easy Anti-Cheat", Red),
        "error" => ("Error · open the app", Red),
        "stopped" => ("Disconnected", Grey),
        "off" => ("Off", Grey),
        _ => (o.GameRunning ? "Waiting · drive in an offline session" : "Waiting for LMU", Grey),
    };

    private void SetDot(Color c, bool strong)
    {
        var fill = (SolidColorBrush)_dot.Fill;
        if (fill.Color != c) fill.Color = c;
        if (_glow.Color != c) _glow.Color = c;
        _glow.BlurRadius = strong ? 16 : 9;
    }

    private void Pulse()
    {
        var a = new DoubleAnimation(1.07, 1.0, TimeSpan.FromMilliseconds(360)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
        _pulse.BeginAnimation(ScaleTransform.ScaleXProperty, a);
        _pulse.BeginAnimation(ScaleTransform.ScaleYProperty, a);
    }

    /// <summary>Saved position (kept on screen), or the top centre of the main screen.</summary>
    private void Place(ResetController.OverlaySnapshot o)
    {
        UpdateLayout();
        double w = ActualWidth > 0 ? ActualWidth : 260, h = ActualHeight > 0 ? ActualHeight : 70;
        double vl = SystemParameters.VirtualScreenLeft, vt = SystemParameters.VirtualScreenTop;
        double vr = vl + SystemParameters.VirtualScreenWidth, vb = vt + SystemParameters.VirtualScreenHeight;
        double x, y;
        if (o.X is double sx && o.Y is double sy && sx > vl - w + 40 && sx < vr - 40 && sy > vt - 10 && sy < vb - 30)
        {
            x = sx;
            y = sy;
            _fromSaved = true;
        }
        else
        {
            var wa = SystemParameters.WorkArea;
            x = wa.Left + (wa.Width - w) / 2;
            y = wa.Top + 16;
            _fromSaved = false;
        }
        Left = x;
        Top = y;
        _placed = true;
    }
}
