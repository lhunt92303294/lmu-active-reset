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
        private bool _busy, _done;

        public SetupForm(bool uninstall, string uninstallFolder, bool quiet)
        {
            _uninstall = uninstall;
            _uninstallFolder = uninstallFolder;
            _quiet = quiet;
            _existing = uninstall ? null : Installer.FindExisting();

            SuspendLayout();
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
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
            var logo = new PictureBox { Location = new Point(28, 26), Size = new Size(64, 64), SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.Transparent };
            try
            {
                using (var s = Installer.Resource("logo.png"))
                    if (s != null)
                        using (var tmp = Image.FromStream(s)) logo.Image = new Bitmap(tmp);     // independent of the stream
            }
            catch (Exception) { /* no logo */ }
            _title = new Label
            {
                Location = new Point(108, 28), Size = new Size(484, 34), Font = new Font("Segoe UI Semibold", 17F), ForeColor = Text1, AutoEllipsis = true,
                Text = uninstall ? "Remove " + Installer.AppName : Installer.AppName,
            };
            _subtitle = new Label { Location = new Point(110, 64), Size = new Size(482, 22), ForeColor = Text2, AutoEllipsis = true };
            Controls.Add(logo);
            Controls.Add(_title);
            Controls.Add(_subtitle);

            _info = new Label { Location = new Point(28, 114), Size = new Size(564, 62), ForeColor = Text1 };
            Controls.Add(_info);

            // options
            _options = new Panel { Location = new Point(28, 182), Size = new Size(564, 132), BackColor = Bg };
            _folder = new TextBox
            {
                Location = new Point(0, 24), Size = new Size(450, 26), BackColor = Field, ForeColor = Text1, BorderStyle = BorderStyle.FixedSingle,
            };
            var folderLabel = new Label { Location = new Point(0, 0), Size = new Size(400, 20), ForeColor = Text2, Text = "Install to" };
            _browse = new FlatButton("Browse…", false) { Location = new Point(462, 22), Size = new Size(102, 30) };
            _browse.Click += (s, e) => Browse();
            _desktop = Check("Create a desktop shortcut", new Point(0, 64), true);
            _launch = Check("Start " + Installer.AppName + " when setup is done", new Point(0, 92), true);
            _removeSettings = Check("Also delete my settings, custom sounds and saved checkpoints", new Point(0, 8), false);
            if (uninstall)
            {
                var keep = new Label
                {
                    Location = new Point(22, 36), Size = new Size(540, 60), ForeColor = Text2,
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

            _progress = new ProgressBar { Location = new Point(28, 324), Size = new Size(564, 8), Visible = false, Style = ProgressBarStyle.Continuous };
            _status = new Label { Location = new Point(28, 338), Size = new Size(564, 22), ForeColor = Text2, AutoEllipsis = true };
            Controls.Add(_progress);
            Controls.Add(_status);

            _secondary = new FlatButton("Cancel", false) { Location = new Point(372, 376), Size = new Size(104, 36) };
            _primary = new FlatButton("Install", true) { Location = new Point(486, 376), Size = new Size(106, 36) };
            _secondary.Click += (s, e) => Close();
            _primary.Click += async (s, e) => await PrimaryAsync();
            Controls.Add(_secondary);
            Controls.Add(_primary);
            AcceptButton = _primary;
            ResumeLayout(false);

            Setup();
            FormClosing += (s, e) => { if (_busy) e.Cancel = true; };
            if (_quiet) Shown += async (s, e) => await PrimaryAsync();
        }

        private CheckBox Check(string text, Point at, bool on) => new CheckBox
        {
            Text = text, Location = at, AutoSize = false, Size = new Size(564, 26), AutoEllipsis = true, Checked = on, ForeColor = Text1, FlatStyle = FlatStyle.Standard, BackColor = Bg,
        };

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
                _info.Text = "This setup file contains no program. Build it again with build.bat.";
                _info.ForeColor = Bad;
                _primary.Enabled = false;
                _options.Visible = false;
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
            }
            else
            {
                _title.Text = _existing != null ? "Updated" : "Installed";
                _info.Text = Installer.AppName + " is in your Start menu" + (desktop ? " and on your desktop." : ".") +
                             " Remove it any time under Windows Settings → Apps.";
                _status.Text = folder;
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
            float k = DeviceDpi / 96f;
            using (var b = new SolidBrush(Brand)) e.Graphics.FillRectangle(b, 0, 0, ClientSize.Width, 4 * k);
            using (var p = new Pen(Line)) e.Graphics.DrawLine(p, 0, 102 * k, ClientSize.Width, 102 * k);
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
            float r = 8 * DeviceDpi / 96f;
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
