// LMU Active Reset Setup - (c) 2026 anonymous developer.
using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace LmuActiveReset.Setup
{
    /// <summary>One small dark window for installing, updating and removing LMU Active Reset.</summary>
    internal sealed class SetupForm : Form
    {
        private static readonly Color Bg = Color.FromArgb(12, 17, 23);
        private static readonly Color Field = Color.FromArgb(22, 31, 41);
        private static readonly Color Line = Color.FromArgb(45, 59, 75);
        private static readonly Color Text1 = Color.FromArgb(230, 237, 245);
        private static readonly Color Text2 = Color.FromArgb(147, 162, 180);
        private static readonly Color Brand = Color.FromArgb(46, 230, 255);
        private static readonly Color Bad = Color.FromArgb(239, 68, 68);

        private readonly bool _uninstall, _quiet;
        private readonly string _uninstallFolder;
        private readonly Installer.Existing _existing;

        private readonly Label _title, _subtitle, _info, _status;
        private readonly TextBox _folder;
        private readonly FlatButton _browse, _primary, _secondary;
        private readonly CheckBox _desktop, _launch, _removeSettings;
        private readonly ProgressBar _progress;
        private readonly Panel _options;
        private readonly PictureBox _logo;
        private readonly Label _folderLabel, _keep;
        private bool _busy, _done, _noOptions;

        /// <summary>Started by the app's "Install update" button (/update): runs the update by itself.</summary>
        public bool AutoUpdate { get; set; }
        private int _lineY;

        /// <summary>Screen scale (1 = 96 dpi). Measured from the screen itself: on .NET Framework DeviceDpi stays 96
        /// unless per-monitor awareness is on, which made the window and its text disagree on scaled screens.</summary>
        internal static readonly float Scale1 = ScreenScale();

        private static float ScreenScale()
        {
            try { using (var g = Graphics.FromHwnd(IntPtr.Zero)) return Math.Max(1f, g.DpiX / 96f); }
            catch (Exception) { return 1f; }
        }

        private static int S(int v) => (int)Math.Round(v * Scale1);

        public SetupForm(bool uninstall, string uninstallFolder, bool quiet)
        {
            _uninstall = uninstall;
            _uninstallFolder = uninstallFolder;
            _quiet = quiet;
            _existing = uninstall ? null : Installer.FindExisting();

            SuspendLayout();
            // no automatic scaling: Relayout() places everything from the screen scale and the measured text
            AutoScaleMode = AutoScaleMode.None;
            Font = new Font("Segoe UI", 9.75F);
            Text = uninstall ? "Remove " + Installer.AppName : Installer.AppName + " Setup";
            ClientSize = new Size(620, 430);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Bg;
            ForeColor = Text1;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch (Exception) { /* default icon */ }

            // header: logo + title
            var logo = _logo = new PictureBox { SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.Transparent };
            try
            {
                using (var s = Installer.Resource("logo.png"))
                    if (s != null)
                        using (var tmp = Image.FromStream(s)) logo.Image = new Bitmap(tmp);     // independent of the stream
            }
            catch (Exception) { /* no logo */ }
            _title = new Label
            {
                Font = new Font("Segoe UI Semibold", 17F), ForeColor = Text1, AutoEllipsis = true,
                Text = uninstall ? "Remove " + Installer.AppName : Installer.AppName,
            };
            _subtitle = new Label { ForeColor = Text2, AutoEllipsis = true };
            Controls.Add(logo);
            Controls.Add(_title);
            Controls.Add(_subtitle);

            _info = new Label { ForeColor = Text1 };
            Controls.Add(_info);

            // options
            _options = new Panel { BackColor = Bg };
            _folder = new TextBox
            {
                BackColor = Field, ForeColor = Text1, BorderStyle = BorderStyle.FixedSingle,
            };
            var folderLabel = _folderLabel = new Label { ForeColor = Text2, Text = "Install to" };
            _browse = new FlatButton("Browse…", false);
            _browse.Click += (s, e) => Browse();
            _desktop = Check("Create a desktop shortcut", true);
            _launch = Check("Start " + Installer.AppName + " when setup is done", true);
            _removeSettings = Check("Also delete my settings, custom sounds and saved checkpoints", false);
            if (uninstall)
            {
                var keep = _keep = new Label
                {
                    ForeColor = Text2,
                    Text = "Leave this off to keep them for a later install. Your practice logs in Documents are never removed.",
                };
                _options.Controls.Add(_removeSettings);
                _options.Controls.Add(keep);
            }
            else
            {
                _options.Controls.Add(folderLabel);
                _options.Controls.Add(_folder);
                _options.Controls.Add(_browse);
                _options.Controls.Add(_desktop);
                _options.Controls.Add(_launch);
            }
            Controls.Add(_options);

            _progress = new ProgressBar { Visible = false, Style = ProgressBarStyle.Continuous };
            _status = new Label { ForeColor = Text2, AutoEllipsis = true };
            Controls.Add(_progress);
            Controls.Add(_status);

            _secondary = new FlatButton("Cancel", false);
            _primary = new FlatButton("Install", true);
            _secondary.Click += (s, e) => Close();
            _primary.Click += async (s, e) => await PrimaryAsync();
            Controls.Add(_secondary);
            Controls.Add(_primary);
            AcceptButton = _primary;
            Setup();
            Relayout();
            ResumeLayout(false);
            FormClosing += (s, e) => { if (_busy) e.Cancel = true; };
            if (_quiet) Shown += async (s, e) => await PrimaryAsync();
            else Shown += async (s, e) =>
            {
                if (!AutoUpdate || _existing == null || !_primary.Enabled) return;
                // keep the desktop shortcut as it is, wait (max. 60 s) until the app has closed, then update
                _desktop.Checked = File.Exists(Installer.DesktopShortcut);
                _primary.Enabled = _secondary.Enabled = false;
                _status.Text = "Waiting for " + Installer.AppName + " to close…";
                for (int i = 0; i < 240 && Installer.AppRunning(); i++) await Task.Delay(250);
                _status.Text = "";
                _primary.Enabled = _secondary.Enabled = true;
                await PrimaryAsync();
            };
        }

        private CheckBox Check(string text, bool on) => new CheckBox
        {
            Text = text, AutoSize = false, TextAlign = ContentAlignment.MiddleLeft, CheckAlign = ContentAlignment.MiddleLeft, Checked = on, ForeColor = Text1, FlatStyle = FlatStyle.Standard, BackColor = Bg,
        };

        private static int TextHeight(Label l, int width) =>
            TextRenderer.MeasureText(l.Text.Length > 0 ? l.Text : " ", l.Font, new Size(width, int.MaxValue),
                TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl).Height;

        // a check box wraps a long text onto more lines instead of cutting it off
        private static int CheckHeight(CheckBox c, int width) =>
            Math.Max(S(24), TextRenderer.MeasureText(c.Text, c.Font, new Size(width - S(24), int.MaxValue),
                TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl).Height + S(6));

        private static int ButtonWidth(Button b, int min) => Math.Max(min, TextRenderer.MeasureText(b.Text, b.Font).Width + S(36));

        /// <summary>Places every control from top to bottom: sizes come from the screen scale, heights of text from
        /// measuring it, so long texts wrap inside the window and nothing overlaps at any scale or font size.</summary>
        private void Relayout()
        {
            int m = S(28), w = S(620) - 2 * m, gap = S(14);

            _logo.SetBounds(m, S(24), S(64), S(64));
            int tx = _logo.Right + S(16);
            _title.SetBounds(tx, S(22), S(620) - m - tx, _title.Font.Height + S(4));
            _subtitle.SetBounds(tx + S(2), _title.Bottom, S(620) - m - tx - S(2), _subtitle.Font.Height + S(4));
            _lineY = Math.Max(_logo.Bottom, _subtitle.Bottom) + S(12);

            _info.SetBounds(m, _lineY + S(12), w, TextHeight(_info, w) + S(2));

            int bh = Math.Max(S(30), _browse.Font.Height + S(12));
            if (_uninstall)
            {
                _removeSettings.SetBounds(0, 0, w, CheckHeight(_removeSettings, w));
                if (_keep != null) _keep.SetBounds(S(22), _removeSettings.Bottom + S(2), w - S(22), TextHeight(_keep, w - S(22)) + S(2));
                _options.SetBounds(m, _info.Bottom + gap, w, (_keep?.Bottom ?? _removeSettings.Bottom) + S(2));
            }
            else
            {
                _folderLabel.SetBounds(0, 0, w, _folderLabel.Font.Height + S(4));
                int bw = ButtonWidth(_browse, S(104));
                _browse.SetBounds(w - bw, _folderLabel.Bottom + S(2), bw, bh);
                _folder.SetBounds(0, 0, w - bw - S(12), 0, BoundsSpecified.X | BoundsSpecified.Width);
                _folder.Top = _browse.Top + (bh - _folder.Height) / 2;
                _desktop.SetBounds(0, _browse.Bottom + gap, w, CheckHeight(_desktop, w));
                _launch.SetBounds(0, _desktop.Bottom + S(4), w, CheckHeight(_launch, w));
                _options.SetBounds(m, _info.Bottom + gap, w, _launch.Bottom + S(2));
            }

            int below = !_done && !_noOptions ? _options.Bottom : _info.Bottom;
            _progress.SetBounds(m, below + gap, w, S(8));
            _status.SetBounds(m, _progress.Bottom + S(6), w, _status.Font.Height + S(6));

            int pbh = Math.Max(S(36), _primary.Font.Height + S(16));
            int pw = ButtonWidth(_primary, S(106)), sw = ButtonWidth(_secondary, S(104));
            int by = _status.Bottom + gap;
            _primary.SetBounds(S(620) - m - pw, by, pw, pbh);
            _secondary.SetBounds(_primary.Left - S(10) - sw, by, sw, pbh);
            ClientSize = new Size(S(620), _primary.Bottom + S(20));
            Invalidate();
        }

        private void Setup()
        {
            string version = Application.ProductVersion;
            int plus = version.IndexOf('+');
            if (plus > 0) version = version.Substring(0, plus);
            if (_uninstall)
            {
                _subtitle.Text = "Uninstall";
                _info.Text = "This removes the program, its shortcuts and its entry in Windows Settings → Apps.";
                _primary.Text = "Remove";
                return;
            }
            _subtitle.Text = "Version " + version;
            if (!Installer.HasPayload)
            {
                _info.Text = "This setup file contains no program.";
                _info.ForeColor = Bad;
                _primary.Enabled = false;
                _options.Visible = false;
                _noOptions = true;
                return;
            }
            if (_existing != null)
            {
                _folder.Text = _existing.Folder;
                _info.Text = "Version " + (_existing.Version.Length > 0 ? _existing.Version : "?") + " is installed. This updates it to " + version +
                             " - your settings, sounds and saved checkpoints are kept.";
                _primary.Text = "Update";
            }
            else
            {
                _folder.Text = Installer.DefaultFolder;
                _info.Text = Installer.Description + " Installs for your Windows user only - no administrator rights needed.";
            }
        }

        private void Browse()
        {
            using (var d = new FolderBrowserDialog { Description = "Choose where to install " + Installer.AppName + " (a subfolder is created)", ShowNewFolderButton = true })
            {
                try { d.SelectedPath = Directory.Exists(_folder.Text) ? _folder.Text : Path.GetDirectoryName(_folder.Text); } catch (Exception) { /* ignore */ }
                if (d.ShowDialog(this) == DialogResult.OK) _folder.Text = Installer.Normalise(d.SelectedPath);
            }
        }

        private async Task PrimaryAsync()
        {
            if (_busy) return;
            if (_done)
            {
                Close();
                return;
            }
            string folder;
            try { folder = _uninstall ? _uninstallFolder : Installer.Normalise(_folder.Text); }
            catch (Exception) { Fail("That is not a valid folder."); return; }

            _busy = true;
            _primary.Enabled = _secondary.Enabled = _browse.Enabled = false;
            _options.Enabled = false;
            _progress.Visible = true;
            _status.ForeColor = Text2;
            bool desktop = _desktop.Checked, removeSettings = _removeSettings.Checked;
            void Report(int pct, string msg) => BeginInvoke((Action)(() =>
            {
                _progress.Value = Math.Max(0, Math.Min(100, pct));
                _status.Text = msg;
            }));
            try
            {
                if (_uninstall) await Task.Run(() => Installer.Uninstall(folder, removeSettings, Report));
                else await Task.Run(() => Installer.Install(folder, desktop, Report));
            }
            catch (Exception ex)
            {
                _busy = false;
                _primary.Enabled = _secondary.Enabled = _browse.Enabled = true;
                _options.Enabled = true;
                _progress.Visible = false;
                Fail(ex is InstallError ? ex.Message : "Something went wrong: " + ex.Message);
                if (_quiet) Close();
                return;
            }
            _busy = false;
            _done = true;
            _progress.Value = 100;
            _secondary.Visible = false;
            _primary.Enabled = true;
            _primary.Text = "Close";
            _options.Visible = false;
            if (_uninstall)
            {
                _title.Text = Installer.AppName + " was removed";
                _info.Text = removeSettings ? "The program and your settings were removed." : "The program was removed. Your settings were kept for a later install.";
                _status.Text = "";
                Relayout();
            }
            else
            {
                _title.Text = _existing != null ? "Updated" : "Installed";
                _info.Text = Installer.AppName + " is in your Start menu" + (desktop ? " and on your desktop." : ".") +
                             " Remove it any time under Windows Settings → Apps.";
                _status.Text = folder;
                Relayout();
                if (_launch.Checked)
                {
                    try
                    {
                        Process.Start(new ProcessStartInfo(Path.Combine(folder, Installer.ExeName)) { WorkingDirectory = folder, UseShellExecute = true });
                        Close();
                        return;
                    }
                    catch (Exception ex) { _status.Text = "Could not start it: " + ex.Message; }
                }
            }
            if (_quiet) Close();
        }

        private void Fail(string message)
        {
            _status.ForeColor = Bad;
            _status.Text = message.Replace("\n\n", " ").Replace("\n", " ");
            if (!_quiet) MessageBox.Show(this, message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            // thin brand stripe at the top, like the report pages
            using (var b = new SolidBrush(Brand)) e.Graphics.FillRectangle(b, 0, 0, ClientSize.Width, S(4));
            using (var p = new Pen(Line)) e.Graphics.DrawLine(p, 0, _lineY, ClientSize.Width, _lineY);
        }
    }

    /// <summary>Flat rounded button in the app's style.</summary>
    internal sealed class FlatButton : Button
    {
        private readonly bool _primary;
        private bool _hover;

        public FlatButton(string text, bool primary)
        {
            _primary = primary;
            Text = text;
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            Cursor = Cursors.Hand;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            Font = new Font("Segoe UI Semibold", 9.75F);
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }

        protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent?.BackColor ?? Color.Black);
            Color fill = _primary ? Color.FromArgb(46, 230, 255) : Color.FromArgb(29, 40, 52);
            if (!Enabled) fill = _primary ? Color.FromArgb(30, 90, 104) : Color.FromArgb(24, 32, 42);
            else if (_hover) fill = _primary ? Color.FromArgb(0, 200, 245) : Color.FromArgb(38, 52, 67);
            Color text = _primary ? Color.FromArgb(3, 23, 28) : Color.FromArgb(230, 237, 245);
            if (!Enabled) text = Color.FromArgb(130, text);
            float r = 8 * SetupForm.Scale1;
            var rect = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            using (var path = Round(rect, r))
            using (var b = new SolidBrush(fill))
            {
                g.FillPath(b, path);
                if (!_primary)
                    using (var p = new Pen(Color.FromArgb(45, 59, 75))) g.DrawPath(p, path);
            }
            TextRenderer.DrawText(g, Text, Font, ClientRectangle, text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            if (Focused && ShowFocusCues)
                using (var p = new Pen(Color.FromArgb(120, 255, 255, 255)) { DashStyle = DashStyle.Dot })
                    g.DrawRectangle(p, 3, 3, Width - 7, Height - 7);
        }

        private static GraphicsPath Round(RectangleF r, float rad)
        {
            var p = new GraphicsPath();
            float d = rad * 2;
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }
    }
}
