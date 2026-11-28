// LMU Active Reset Setup - (c) 2026 anonymous developer.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using Microsoft.Win32;

namespace LmuActiveReset.Setup
{
    /// <summary>
    /// Per-user install (no administrator rights): the program goes to %LOCALAPPDATA%\Programs\LMU Active Reset,
    /// with Start menu (and optionally desktop) shortcuts and an entry under Windows Settings → Apps.
    /// Only files the installer itself wrote (listed in install-files.txt) are ever deleted.
    /// </summary>
    internal static class Installer
    {
        public const string AppName = "LMU Active Reset";
        public const string Id = "LmuActiveReset";
        public const string Description = "Active Reset for Le Mans Ultimate: save your car in an offline session and jump back to it.";
        public const string ExeName = AppName + ".exe";
        public const string UninstallerName = "Uninstall " + AppName + ".exe";
        public const string ManifestName = "install-files.txt";
        /// <summary>Folder of the saved checkpoints in %LOCALAPPDATA%\LMU Active Reset: kept on uninstall unless the settings are deleted too.</summary>
        private const string SavedCheckpointsFolder = "saved-checkpoints";
        public const string Publisher = "Anonymous developer";
        private const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\" + Id;
        private const string AppMutex = @"Local\" + Id + ".SingleInstance";

        public static string DefaultFolder =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", AppName);

        public static string StartMenuShortcut =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), AppName + ".lnk");

        public static string DesktopShortcut =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), AppName + ".lnk");

        public static bool HasPayload => Assembly.GetExecutingAssembly().GetManifestResourceNames().Contains("payload.zip");

        public static Stream Resource(string name) => Assembly.GetExecutingAssembly().GetManifestResourceStream(name);

        // ------------------------------------------------------------------ existing install
        public sealed class Existing
        {
            public string Folder;
            public string Version;
        }

        public static Existing FindExisting()
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(UninstallKey))
                {
                    if (k == null) return null;
                    string dir = k.GetValue("InstallLocation") as string;
                    if (string.IsNullOrEmpty(dir) || !File.Exists(Path.Combine(dir, ExeName))) return null;
                    return new Existing { Folder = dir, Version = k.GetValue("DisplayVersion") as string ?? "" };
                }
            }
            catch (Exception) { return null; }
        }

        /// <summary>The app is open (it holds this named mutex while it runs).</summary>
        public static bool AppRunning()
        {
            try
            {
                if (Mutex.TryOpenExisting(AppMutex, out Mutex m))
                {
                    m.Dispose();
                    return true;
                }
            }
            catch (Exception) { /* fall back to the process list */ }
            var p = Process.GetProcessesByName(AppName);
            bool any = p.Length > 0;
            foreach (var x in p) x.Dispose();
            return any;
        }

        /// <summary>The folder to install into: a chosen folder gets its own "LMU Active Reset" subfolder.</summary>
        public static string Normalise(string chosen)
        {
            string full = Path.GetFullPath(chosen.Trim().Trim('"'));
            if (string.Equals(Path.GetFileName(full.TrimEnd('\\')), AppName, StringComparison.OrdinalIgnoreCase)) return full.TrimEnd('\\');
            if (File.Exists(Path.Combine(full, ExeName))) return full.TrimEnd('\\');       // an existing (older) install
            return Path.Combine(full, AppName);
        }

        // ------------------------------------------------------------------ install
        public static void Install(string folder, bool desktop, Action<int, string> progress)
        {
            if (AppRunning()) throw new InstallError(AppName + " is still open. Close it first (also from the system tray), then try again.");
            Directory.CreateDirectory(folder);
            var old = ReadManifest(folder);
            var written = new List<string>();

            using (var zipStream = Resource("payload.zip"))
            using (var zip = new ZipArchive(zipStream, ZipArchiveMode.Read))
            {
                var files = zip.Entries.Where(e => e.Name.Length > 0).ToList();
                var fresh = new HashSet<string>(files.Select(e => Rel(e.FullName)), StringComparer.OrdinalIgnoreCase);

                // files of the previous version that the new one no longer has
                progress(2, "Removing files of the previous version…");
                foreach (string rel in old)
                    if (!fresh.Contains(rel)) TryDelete(Path.Combine(folder, rel));

                string root = Path.GetFullPath(folder).TrimEnd('\\') + "\\";
                for (int i = 0; i < files.Count; i++)
                {
                    var e = files[i];
                    string rel = Rel(e.FullName);
                    string dest = Path.GetFullPath(Path.Combine(folder, rel));
                    if (!dest.StartsWith(root, StringComparison.OrdinalIgnoreCase)) continue;      // never outside the folder
                    Directory.CreateDirectory(Path.GetDirectoryName(dest));
                    try { e.ExtractToFile(dest, true); }
                    catch (IOException ex) { throw new InstallError("Could not write " + rel + ": " + ex.Message + "\n\nIs " + AppName + " or LMU's reset listener still running?"); }
                    catch (UnauthorizedAccessException) { throw new InstallError("No permission to write to\n" + folder + "\n\nChoose a folder in your own user folder (the default is fine)."); }
                    written.Add(rel);
                    if (i % 25 == 0 || i == files.Count - 1)
                        progress(5 + (int)(85.0 * (i + 1) / files.Count), "Copying files… " + (i + 1) + " / " + files.Count);
                }
            }
            RemoveEmptyFolders(folder);
            WriteManifest(folder, written);

            progress(92, "Creating shortcuts…");
            string exe = Path.Combine(folder, ExeName);
            Shortcuts.Create(StartMenuShortcut, exe, folder, Description);
            if (desktop) Shortcuts.Create(DesktopShortcut, exe, folder, AppName);
            else TryDelete(DesktopShortcut);

            progress(96, "Registering with Windows…");
            Register(folder, exe, written);
            progress(100, "Done");
        }

        private static string Rel(string zipName) => zipName.Replace('/', '\\').TrimStart('\\');

        public static string AppVersion(string exe)
        {
            try
            {
                string v = FileVersionInfo.GetVersionInfo(exe).ProductVersion ?? "";
                int plus = v.IndexOf('+');
                return plus > 0 ? v.Substring(0, plus) : v;
            }
            catch (Exception) { return ""; }
        }

        private static void Register(string folder, string exe, List<string> files)
        {
            long bytes = 0;
            foreach (string rel in files)
                try { bytes += new FileInfo(Path.Combine(folder, rel)).Length; } catch (Exception) { /* ignore */ }
            using (var k = Registry.CurrentUser.CreateSubKey(UninstallKey))
            {
                string un = Path.Combine(folder, UninstallerName);
                k.SetValue("DisplayName", AppName);
                k.SetValue("DisplayVersion", AppVersion(exe));
                k.SetValue("Publisher", Publisher);
                k.SetValue("DisplayIcon", exe + ",0");
                k.SetValue("InstallLocation", folder);
                k.SetValue("UninstallString", "\"" + un + "\"");
                k.SetValue("QuietUninstallString", "\"" + un + "\" /quiet");
                k.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd"));
                k.SetValue("EstimatedSize", (int)Math.Min(int.MaxValue, bytes / 1024), RegistryValueKind.DWord);
                k.SetValue("NoModify", 1, RegistryValueKind.DWord);
                k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
            }
        }

        // ------------------------------------------------------------------ uninstall
        /// <summary>Removes the program, its shortcuts and its Windows entry. Settings (%APPDATA%) only when asked;
        /// practice logs in Documents are never touched.</summary>
        public static void Uninstall(string folder, bool removeSettings, Action<int, string> progress)
        {
            if (AppRunning()) throw new InstallError(AppName + " is still open. Close it first (also from the system tray), then try again.");
            // only a folder the setup installed (it has the file list); a copied / built program folder is left alone
            if (!File.Exists(Path.Combine(folder, ManifestName)))
                throw new InstallError("No " + AppName + " installation made by the setup was found in\n" + folder +
                                       "\n\nA program folder you copied yourself can simply be deleted.");
            var files = ReadManifest(folder);
            progress(5, "Removing files…");
            for (int i = 0; i < files.Count; i++)
            {
                TryDelete(Path.Combine(folder, files[i]));
                if (i % 25 == 0) progress(5 + (int)(70.0 * (i + 1) / Math.Max(1, files.Count)), "Removing files… " + (i + 1) + " / " + files.Count);
            }
            TryDelete(Path.Combine(folder, ManifestName));
            TryDelete(Path.Combine(folder, UninstallerName));
            RemoveEmptyFolders(folder);
            try { if (Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any()) Directory.Delete(folder); }
            catch (Exception) { /* not empty or in use */ }

            progress(80, "Removing shortcuts…");
            TryDelete(StartMenuShortcut);
            TryDelete(DesktopShortcut);
            try { Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, false); } catch (Exception) { /* ignore */ }

            progress(88, "Removing temporary data…");
            // the reset-runtime copies and the WebView2 cache are rebuilt by the app; the saved checkpoints in the same folder
            // are the user's own and are only deleted together with the settings
            string local = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppName);
            if (removeSettings) TryDeleteFolder(local);
            else
                try
                {
                    if (Directory.Exists(local))
                    {
                        foreach (string d in Directory.GetDirectories(local))
                            if (!string.Equals(Path.GetFileName(d), SavedCheckpointsFolder, StringComparison.OrdinalIgnoreCase)) TryDeleteFolder(d);
                        foreach (string f in Directory.GetFiles(local)) TryDelete(f);
                    }
                }
                catch (Exception) { /* best effort */ }
            if (removeSettings)
                TryDeleteFolder(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), AppName));
            progress(100, "Done");
        }

        /// <summary>The uninstaller cannot delete itself while it runs: it starts a copy from the temp folder.</summary>
        public static bool RelaunchFromTemp(string[] args)
        {
            string me = Assembly.GetExecutingAssembly().Location;
            string dir = Path.GetDirectoryName(me);
            string temp = Path.GetTempPath();
            if (me.StartsWith(temp, StringComparison.OrdinalIgnoreCase)) return false;
            string copy = Path.Combine(temp, "ar-uninstall-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".exe");
            File.Copy(me, copy, true);
            var a = new StringBuilder("/uninstall \"" + dir.TrimEnd('\\') + "\"");
            if (args.Any(x => x.Equals("/quiet", StringComparison.OrdinalIgnoreCase))) a.Append(" /quiet");
            Process.Start(new ProcessStartInfo(copy, a.ToString()) { UseShellExecute = false, WorkingDirectory = temp });
            return true;
        }

        /// <summary>Delete the temporary uninstaller copy a moment after it has closed.</summary>
        public static void CleanUpTempCopy()
        {
            string me = Assembly.GetExecutingAssembly().Location;
            if (!me.StartsWith(Path.GetTempPath(), StringComparison.OrdinalIgnoreCase)) return;
            try
            {
                Process.Start(new ProcessStartInfo("cmd.exe", "/c ping -n 3 127.0.0.1 >nul & del /f /q \"" + me + "\"")
                {
                    CreateNoWindow = true, UseShellExecute = false, WindowStyle = ProcessWindowStyle.Hidden,
                });
            }
            catch (Exception) { /* a file in %TEMP% is harmless */ }
        }

        // ------------------------------------------------------------------ helpers
        private static List<string> ReadManifest(string folder)
        {
            string path = Path.Combine(folder, ManifestName);
            if (!File.Exists(path)) return new List<string>();
            return File.ReadAllLines(path, Encoding.UTF8)
                .Select(l => l.Trim())
                .Where(l => l.Length > 0 && !l.StartsWith("#") && !l.Contains("..") && !Path.IsPathRooted(l))
                .ToList();
        }

        private static void WriteManifest(string folder, List<string> files)
        {
            var lines = new List<string> { "# Files installed by the " + AppName + " setup (removed by the uninstaller)." };
            lines.AddRange(files);
            File.WriteAllLines(Path.Combine(folder, ManifestName), lines, new UTF8Encoding(false));
        }

        private static void TryDelete(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); }
            catch (Exception) { /* in use: left behind */ }
        }

        private static void TryDeleteFolder(string path)
        {
            try { if (Directory.Exists(path)) Directory.Delete(path, true); }
            catch (Exception) { /* in use: left behind */ }
        }

        private static void RemoveEmptyFolders(string folder)
        {
            if (!Directory.Exists(folder)) return;
            foreach (string d in Directory.GetDirectories(folder, "*", SearchOption.AllDirectories).OrderByDescending(x => x.Length))
                try { if (!Directory.EnumerateFileSystemEntries(d).Any()) Directory.Delete(d); }
                catch (Exception) { /* ignore */ }
        }
    }

    internal sealed class InstallError : Exception
    {
        public InstallError(string message) : base(message) { }
    }

    /// <summary>.lnk files through the Windows Script Host (present on every Windows).</summary>
    internal static class Shortcuts
    {
        public static void Create(string lnk, string target, string workDir, string description)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(lnk));
                Type t = Type.GetTypeFromProgID("WScript.Shell");
                object shell = Activator.CreateInstance(t);
                object sc = t.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { lnk });
                Type st = sc.GetType();
                st.InvokeMember("TargetPath", BindingFlags.SetProperty, null, sc, new object[] { target });
                st.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, sc, new object[] { workDir });
                st.InvokeMember("Description", BindingFlags.SetProperty, null, sc, new object[] { description });
                st.InvokeMember("IconLocation", BindingFlags.SetProperty, null, sc, new object[] { target + ",0" });
                st.InvokeMember("Save", BindingFlags.InvokeMethod, null, sc, null);
                System.Runtime.InteropServices.Marshal.FinalReleaseComObject(sc);
                System.Runtime.InteropServices.Marshal.FinalReleaseComObject(shell);
            }
            catch (Exception e) { throw new InstallError("The shortcut could not be created: " + e.Message); }
        }
    }
}
