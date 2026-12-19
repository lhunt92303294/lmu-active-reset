// LMU Active Reset - (c) 2026 anonymous developer.
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace LmuActiveReset.Reset;

/// <summary>Finds running copies of Le Mans Ultimate and Easy Anti-Cheat (read-only; nothing is opened for writing).</summary>
public static class GameProcesses
{
    public const string ExeName = "Le Mans Ultimate.exe";

    public sealed record Game(int Pid, string? Executable, string? Identity, bool Eac);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint access, bool inherit, int pid);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "QueryFullProcessImageNameW")]
    private static extern bool QueryFullProcessImageName(IntPtr process, int flags, StringBuilder name, ref int size);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr handle);

    private const uint ProcessQueryLimitedInformation = 0x1000;

    private static string? ImagePath(int pid)
    {
        IntPtr h = OpenProcess(ProcessQueryLimitedInformation, false, pid);
        if (h == IntPtr.Zero) return null;
        try
        {
            var sb = new StringBuilder(1024);
            int size = sb.Capacity;
            return QueryFullProcessImageName(h, 0, sb, ref size) ? sb.ToString(0, size) : null;
        }
        finally { CloseHandle(h); }
    }

    public static bool EacRunning()
    {
        bool found = false;
        foreach (var p in Process.GetProcesses())
        {
            try { if (p.ProcessName.StartsWith("EasyAntiCheat", StringComparison.OrdinalIgnoreCase)) found = true; }
            catch { /* process ended */ }
            finally { p.Dispose(); }
        }
        return found;
    }

    /// <summary>All LMU processes. With EAC active every copy is returned (so EAC can be reported); otherwise only copies
    /// started from the chosen installation folder, unless `all` is set.</summary>
    public static List<Game> Discover(string? installation, bool all = false)
    {
        bool eac = EacRunning();
        var games = new List<Game>();
        foreach (var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(ExeName)))
        {
            try
            {
                string? exe = ImagePath(p.Id);
                string? identity = null;
                try { identity = p.Id + ":" + p.StartTime.ToUniversalTime().Ticks; } catch { /* protected */ }
                games.Add(new Game(p.Id, exe, identity, eac));
            }
            catch { /* process ended */ }
            finally { p.Dispose(); }
        }
        return eac || all ? games : InFolder(games, installation);
    }

    /// <summary>v0.19.15: the copies of <see cref="Discover"/>(all: true) started from the chosen installation folder - the
    /// same list a second Discover(installation) gave, without listing every process again.</summary>
    public static List<Game> InFolder(List<Game> games, string? installation)
    {
        if (string.IsNullOrEmpty(installation) || games.Any(g => g.Eac)) return games;
        string wanted = Path.GetFullPath(Path.Combine(installation, ExeName));
        return games.Where(g => g.Executable != null && g.Identity != null &&
                                string.Equals(Path.GetFullPath(g.Executable), wanted, StringComparison.OrdinalIgnoreCase)).ToList();
    }

    private const string SteamAppId = "2399420";      // Le Mans Ultimate on Steam

    private static (string? Folder, DateTime At, string? Build) _steamBuild;
    private static readonly object SteamBuildLock = new();

    /// <summary>v0.20.0: Steam's build number of the installed LMU (from its appmanifest next to the steamapps\common
    /// folder), read again at most every 30 seconds; null when it can't be found.</summary>
    public static string? SteamBuild(string? folder)
    {
        lock (SteamBuildLock)
            if (_steamBuild.Folder == folder && DateTime.UtcNow - _steamBuild.At < TimeSpan.FromSeconds(30)) return _steamBuild.Build;
        string? build = null;
        try
        {
            if (!string.IsNullOrEmpty(folder))
            {
                string manifest = Path.GetFullPath(Path.Combine(folder, "..", "..", $"appmanifest_{SteamAppId}.acf"));
                if (File.Exists(manifest))
                {
                    var m = System.Text.RegularExpressions.Regex.Match(File.ReadAllText(manifest), "\"buildid\"\\s+\"(\\d+)\"");
                    if (m.Success) build = m.Groups[1].Value;
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { }
        lock (SteamBuildLock) _steamBuild = (folder, DateTime.UtcNow, build);
        return build;
    }

    /// <summary>Steam runs and has a user logged in (Steam's own registry values). A game started before that is
    /// restarted by Steam the normal way - with Easy Anti-Cheat.</summary>
    public static bool SteamReady()
    {
        bool running;
        var procs = Process.GetProcessesByName("steam");
        running = procs.Length > 0;
        foreach (var p in procs) p.Dispose();
        if (!running) return false;
        try
        {
            using var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam\ActiveProcess");
            if (k?.GetValue("ActiveUser") is int user) return user != 0;
        }
        catch { /* no registry value: going by the process */ }
        return true;
    }

    public static bool SteamRunning()
    {
        var procs = Process.GetProcessesByName("steam");
        foreach (var p in procs) p.Dispose();
        return procs.Length > 0;
    }

    /// <summary>Starts the Steam client (it logs in by itself). False if it could not be started.</summary>
    public static bool StartSteam()
    {
        try
        {
            string? exe = null;
            using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam"))
                exe = k?.GetValue("SteamExe") as string;
            if (!string.IsNullOrEmpty(exe) && File.Exists(exe))
                Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true })?.Dispose();
            else Process.Start(new ProcessStartInfo("steam://open/main") { UseShellExecute = true })?.Dispose();
            return true;
        }
        catch { return false; }
    }

    /// <summary>LMU folder: from a running LMU, Steam's uninstall entry for the game or the Steam libraries; null if not found.</summary>
    public static string? FindInstallation()
    {
        // 1. a running copy of the game knows exactly where it is
        foreach (var g in Discover(null, all: true))
            if (g.Executable != null && File.Exists(g.Executable)) return Path.GetDirectoryName(g.Executable);
        // 2. Steam writes the install folder of every game into the uninstall list
        foreach (var view in new[] { Microsoft.Win32.RegistryView.Registry64, Microsoft.Win32.RegistryView.Registry32 })
        {
            try
            {
                using var hklm = Microsoft.Win32.RegistryKey.OpenBaseKey(Microsoft.Win32.RegistryHive.LocalMachine, view);
                using var k = hklm.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Steam App " + SteamAppId);
                if (k?.GetValue("InstallLocation") is string dir && ValidFolder(dir)) return dir;
            }
            catch { /* ignore */ }
        }
        // 3. every Steam library folder (libraryfolders.vdf), with the folder name Steam uses for LMU
        foreach (string root in SteamLibraries.Roots())
        {
            string dir = Path.Combine(root, "steamapps", "common", "Le Mans Ultimate");
            if (ValidFolder(dir)) return dir;
            string manifest = Path.Combine(root, "steamapps", $"appmanifest_{SteamAppId}.acf");
            if (File.Exists(manifest))
                try
                {
                    var m = System.Text.RegularExpressions.Regex.Match(File.ReadAllText(manifest), "\"installdir\"\\s+\"([^\"]+)\"");
                    if (m.Success && ValidFolder(Path.Combine(root, "steamapps", "common", m.Groups[1].Value)))
                        return Path.Combine(root, "steamapps", "common", m.Groups[1].Value);
                }
                catch { /* ignore */ }
        }
        return null;
    }

    /// <summary>Another tool that may hold a reset connection to LMU: the Sector app, or a reset listener that is not ours
    /// (Sector's runtime or a leftover listener of this app). Two listeners on one LMU process break each other, so the app
    /// never connects while one of these runs. Returns a message for the user, or null.</summary>
    public static string? OtherResetTool(int? ownListenerPid)
    {
        string? found = null;
        foreach (var p in Process.GetProcesses())
        {
            try
            {
                if (found != null || p.Id == Environment.ProcessId || p.Id == ownListenerPid || p.Id == PitProbe.CurrentPid) continue;
                string name = p.ProcessName;
                if (string.Equals(name, "Sector", StringComparison.OrdinalIgnoreCase))
                    found = "The Sector app is running. Close Sector completely (also from the system tray) - two reset tools on one LMU break each other.";
                else if (string.Equals(name, "python", StringComparison.OrdinalIgnoreCase) && ImagePath(p.Id) is string exe)
                {
                    string e = exe.Replace('/', '\\');
                    if (e.Contains("\\Sector\\runtime\\", StringComparison.OrdinalIgnoreCase))
                        found = "A Sector reset listener is still running. Close the Sector app completely, then try again.";
                    else if (e.Contains("\\reset-runtime\\", StringComparison.OrdinalIgnoreCase)
                             && AppNames.Any(a => e.Contains("\\" + a + "\\", StringComparison.OrdinalIgnoreCase)))
                        found = "Another Active Reset listener is running (a second copy of the app, or a leftover after a crash). Close the other app or restart LMU, then try again.";
                }
                else if (ResetApps.Any(a => string.Equals(name, a, StringComparison.OrdinalIgnoreCase)))
                    found = "Another app with Active Reset is open (" + name + "). Close it - only one app can use Active Reset.";
                else if (InactiveResetApps.Any(a => string.Equals(name, a, StringComparison.OrdinalIgnoreCase)))
                    found = "Inactive Reset is running. Close it completely - two reset tools on one LMU break each other.";
            }
            catch { /* process ended or protected */ }
            finally { p.Dispose(); }
        }
        return found;
    }

    /// <summary>Process names of this app (another copy must not run a second listener).</summary>
    private static readonly string[] ResetApps = { AppInfo.Name, AppInfo.Id };

    /// <summary>Folder name of this app (its listener runs from %LOCALAPPDATA%\&lt;name&gt;\reset-runtime).</summary>
    private static readonly string[] AppNames = { AppInfo.Name };

    /// <summary>Inactive Reset (Kyraws) also writes into LMU: never run it next to Active Reset.</summary>
    private static readonly string[] InactiveResetApps = { "inactive-reset-ui", "inactive-reset", "inactive-reset-lab" };

    public static bool ValidFolder(string? dir) => !string.IsNullOrWhiteSpace(dir) && File.Exists(Path.Combine(dir, ExeName));
}
