// LMU Active Reset - (c) 2026 anonymous developer.
using System.Text.Json.Nodes;
using LmuActiveReset.Reset;

namespace LmuActiveReset.Host;

/// <summary>
/// The app-wide part of the front end: app name and version, the theme (config.json), the in-app file browser, the error
/// log folder and the licence texts. Everything about resets lives in <see cref="ResetController"/>.
/// </summary>
public sealed class AppState
{
    private readonly object _lock = new();
    private readonly JsonObject _cfg;
    private string _theme;
    private string _accent;
    private bool _updateCheck;
    // v0.20.0: the background behind the pages (Settings -> Appearance)
    private string _background;
    private string _waveColor;
    private string _accentCustom;      // v0.20.1: the colour of the "custom" accent
    private double _bgDim;
    private bool _bgMotionWithLmu;
    private readonly Updater _updates;
    private readonly System.Threading.Timer _updateTimer;

    /// <summary>Accent colours for Settings -> Appearance (the web page has the matching CSS) and the overlay's save colour.</summary>
    public static readonly string[] Accents = ["cyan", "red", "orange", "green", "pink", "custom"];   // custom: accent_custom (v0.20.1)

    private static string Accent(string? s) => Accents.Contains(s) ? s! : "cyan";

    /// <summary>v0.20.0: the backgrounds (the web page draws them); "none" is the plain look.</summary>
    public static readonly string[] Backgrounds = ["none", "carbon", "aluminium", "asphalt", "wood", "space", "waves", "stars", "aurora", "racingline", "rain"];

    private static string Background(string? s) => Backgrounds.Contains(s) ? s! : "none";

    private static string Colour(string? s, string dflt) =>
        s == "rainbow" || (s != null && System.Text.RegularExpressions.Regex.IsMatch(s, "^#[0-9a-fA-F]{6}$")) ? s!.ToLowerInvariant() : dflt;

    private static string ConfigPath => Path.Combine(AppInfo.ConfigDir, "config.json");

    public AppState(Updater updates)
    {
        _updates = updates;
        // keys this app does not know are kept as they are
        _cfg = J.LoadFile(ConfigPath);
        _theme = J.Str(J.Get(_cfg, "theme"), "dark") == "light" ? "light" : "dark";
        _accent = Accent(J.Str(J.Get(_cfg, "accent"), "cyan"));
        _accentCustom = Colour(J.Str(J.Get(_cfg, "accent_custom")), "#8b5cf6");
        if (_accentCustom == "rainbow") _accentCustom = "#8b5cf6";
        StatusOverlay.SetAccent(_accent, _accentCustom);
        TitleBar.SetTheme(_theme);
        _updateCheck = J.Get(_cfg, "update_check") is not { } u || J.Bool(u);
        _background = Background(J.Str(J.Get(_cfg, "background"), "none"));
        _waveColor = Colour(J.Str(J.Get(_cfg, "wave_color")), "rainbow");
        _bgDim = J.Get(_cfg, "bg_dim") is JsonValue d && d.TryGetValue(out double dv) && double.IsFinite(dv) ? Math.Clamp(dv, 0, 0.85) : 0.35;
        _bgMotionWithLmu = J.Get(_cfg, "bg_motion_with_lmu") is { } mw && J.Bool(mw);
        // shortly after the start, then every half hour (the updater itself asks GitHub at most every six hours)
        _updateTimer = new System.Threading.Timer(_ => { if (_updateCheck) _updates.CheckSoon(false); }, null, 4000, 30 * 60 * 1000);
    }

    public Dictionary<string, object?> View()
    {
        lock (_lock)
            return new Dictionary<string, object?>
            {
                ["app"] = AppInfo.Name, ["short_name"] = AppInfo.ShortName, ["version"] = AppInfo.Version, ["author"] = AppInfo.Author,
                ["settings"] = new Dictionary<string, object?>
                {
                    ["theme"] = _theme, ["accent"] = _accent, ["accent_custom"] = _accentCustom, ["update_check"] = _updateCheck,
                    ["background"] = _background, ["wave_color"] = _waveColor, ["bg_dim"] = _bgDim, ["bg_motion_with_lmu"] = _bgMotionWithLmu,
                },
                ["update"] = _updates.View(),
            };
    }

    public void UpdateSettings(JsonObject data)
    {
        lock (_lock)
        {
            foreach (var (k, node) in data)
            {
                if (k == "theme") _theme = J.Str(node) == "light" ? "light" : "dark";
                if (k == "accent") _accent = Accent(J.Str(node));
                if (k == "accent_custom" && Colour(J.Str(node), "") is { Length: 7 } ac && ac[0] == '#') _accentCustom = ac;
                if (k == "background") _background = Background(J.Str(node));
                if (k == "wave_color") _waveColor = Colour(J.Str(node), _waveColor);
                if (k == "bg_dim") _bgDim = Math.Clamp(J.Num(node), 0, 0.85);
                if (k == "bg_motion_with_lmu") _bgMotionWithLmu = J.Bool(node);
                if (k == "update_check")
                {
                    _updateCheck = J.Bool(node);
                    if (_updateCheck) _updates.CheckSoon(false);
                }
            }
            _cfg["update_check"] = _updateCheck;
            _cfg["theme"] = _theme;
            _cfg["accent"] = _accent;
            _cfg["accent_custom"] = _accentCustom;
            _cfg["background"] = _background;
            _cfg["wave_color"] = _waveColor;
            _cfg["bg_dim"] = _bgDim;
            _cfg["bg_motion_with_lmu"] = _bgMotionWithLmu;
            StatusOverlay.SetAccent(_accent, _accentCustom);
            TitleBar.SetTheme(_theme);
            J.SaveFile(ConfigPath, _cfg);
        }
    }

    /// <summary>Directory listing for the in-app file browser. kind = "sound" lists audio files (custom sounds); other
    /// kinds list only folders (choosing the Le Mans Ultimate folder).</summary>
    public Dictionary<string, object?> ListDir(string path, bool showAll, string kind = "", string? lmuFolder = null, string? appLogFolder = null)
    {
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        bool sound = kind == "sound";
        bool pack = kind == "pack";   // v0.15.0: a build pack file to import (.bin, or the downloaded .zip)
        bool motec = kind == "motec";  // v0.16.4: a MoTeC log (.ld) to fix
        bool duck = kind == "duckdb";  // v0.17.0: an LMU telemetry recording (.duckdb) to convert
        string motecDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "MoTeC");
        // v0.19.7: where the logs and recordings are (DAMPlugin's log folder, the app's logger, the folder used last)
        string? damDir = motec || duck ? LogFolders.DamPlugin(lmuFolder) : null;
        string? lastDir = motec || duck ? LastFolder(kind) : null;
        var recordings = duck ? MotecConvert.RecordingFolders(lmuFolder).Where(Directory.Exists).ToList() : new List<string>();
        if (path.Length == 0)
        {
            string music = Environment.GetFolderPath(Environment.SpecialFolder.MyMusic);
            string downloads = Path.Combine(home, "Downloads");
            // the folder of the newest log (or recording) - usually the one to fix - else the folder used last
            string? newest = motec ? LogFolders.FolderOfNewest([damDir, appLogFolder, lastDir], "*.ld", 3)
                           : duck ? LogFolders.FolderOfNewest([.. recordings, lastDir], "*.duckdb", 1) : null;
            path = sound && Directory.Exists(music) ? music : pack && Directory.Exists(downloads) ? downloads
                 : newest != null ? newest
                 : (motec || duck) && lastDir != null ? lastDir
                 : motec && damDir != null ? damDir
                 : motec && Directory.Exists(motecDir) ? motecDir
                 : duck ? recordings.FirstOrDefault() ?? home : home;
        }
        try { path = Path.GetFullPath(path); } catch { throw new UserError("That folder does not exist."); }
        if (!Directory.Exists(path)) throw new UserError("That folder does not exist.");
        var dirs = new List<Dictionary<string, object?>>();
        var files = new List<(double M, Dictionary<string, object?> E)>();
        IEnumerable<FileSystemInfo> items;
        try { items = new DirectoryInfo(path).EnumerateFileSystemInfos().ToList(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new UserError("Cannot open this folder: " + e.Message); }
        foreach (var it in items)
        {
            bool isDir = it is DirectoryInfo;
            string n = it.Name;
            if ((n.StartsWith('.') || it.Attributes.HasFlag(FileAttributes.Hidden)) && !showAll) continue;
            if (!isDir && !showAll && !(sound && Sounds.Extensions.Contains(Path.GetExtension(n).ToLowerInvariant()))
                && !(pack && Path.GetExtension(n).ToLowerInvariant() is ".bin" or ".zip")
                && !(motec && Path.GetExtension(n).ToLowerInvariant() == ".ld")
                && !(duck && Path.GetExtension(n).ToLowerInvariant() == ".duckdb")) continue;
            double mtime;
            long size = 0;
            try
            {
                mtime = (it.LastWriteTimeUtc - DateTime.UnixEpoch).TotalSeconds;
                if (it is FileInfo fi) size = fi.Length;
            }
            catch { continue; }
            var e = new Dictionary<string, object?> { ["name"] = n, ["path"] = it.FullName, ["dir"] = isDir, ["size"] = size, ["mtime"] = mtime };
            if (isDir) dirs.Add(e); else files.Add((mtime, e));
        }
        var entries = dirs.OrderBy(e => ((string)e["name"]!).ToLowerInvariant(), StringComparer.Ordinal).ToList();
        entries.AddRange(files.OrderByDescending(f => f.M).Select(f => f.E));
        string? parent = Path.GetDirectoryName(path);
        var shortcuts = new List<Dictionary<string, object?>>();
        // v0.19.7: for logs and recordings, their own folders first
        if (motec || duck)
        {
            var own = new List<(string, string?)> { ("Last used", lastDir) };
            if (motec) own.AddRange([("DAMPlugin logs", damDir), ("App logger", appLogFolder)]);
            else own.AddRange(recordings.Select(r => ("LMU recordings", (string?)r)));
            own.Add(("LMU folder", lmuFolder));
            foreach (var (label, dir) in own)
                if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir)
                    && !shortcuts.Any(x => string.Equals((string?)x["path"], dir, StringComparison.OrdinalIgnoreCase)))
                    shortcuts.Add(new() { ["name"] = label, ["path"] = dir });
        }
        foreach (var (label, dir) in new[]
                 {
                     ("Home", home), ("Documents", Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)),
                     ("Desktop", Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)), ("Downloads", Path.Combine(home, "Downloads")),
                     ("Music", Environment.GetFolderPath(Environment.SpecialFolder.MyMusic)),
                 })
            if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir)) shortcuts.Add(new() { ["name"] = label, ["path"] = dir });
        var drives = DriveInfo.GetDrives().Where(d => { try { return d.IsReady; } catch { return false; } }).Select(d => d.Name).ToList();
        return new Dictionary<string, object?>
        {
            ["path"] = path, ["parent"] = parent != null && parent != path ? parent : "", ["entries"] = entries,
            ["shortcuts"] = shortcuts, ["drives"] = drives,
        };
    }

    /// <summary>v0.19.7: the folder a file of this kind ("motec", "duckdb") was last fixed or converted from, if it still exists.</summary>
    private string? LastFolder(string kind)
    {
        lock (_lock)
            return J.Get(_cfg, "last_folders") is JsonObject o && J.Str(J.Get(o, kind)) is { Length: > 0 } d && Directory.Exists(d) ? d : null;
    }

    /// <summary>v0.19.7: remembers the folder of a file that was fixed or converted, for the next time.</summary>
    public void RememberFolder(string kind, string file)
    {
        string? dir;
        try { dir = Path.GetDirectoryName(Path.GetFullPath(file)); }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { return; }
        if (string.IsNullOrEmpty(dir)) return;
        lock (_lock)
        {
            if (J.Get(_cfg, "last_folders") is not JsonObject o) { o = new JsonObject(); _cfg["last_folders"] = o; }
            o[kind] = dir;
            try { J.SaveFile(ConfigPath, _cfg); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { AppInfo.Log("Last folder not saved: " + e.Message); }
        }
    }

    public static Dictionary<string, object?> OpenLogFolder()
    {
        string d = AppInfo.ConfigDir;
        string log = Path.Combine(d, "error.log");
        bool has = File.Exists(log);
        AppInfo.OpenPath(has ? log : d, reveal: has);
        return new Dictionary<string, object?> { ["folder"] = d, ["log"] = has };
    }

    public static Dictionary<string, object?> LicenceText()
    {
        var outp = new List<string>();
        foreach (string name in new[] { "LICENSE", "THIRD_PARTY_LICENSES.txt" })
        {
            string p = Path.Combine(AppInfo.AppDir, name);
            if (File.Exists(p)) outp.Add(File.ReadAllText(p));
        }
        return new Dictionary<string, object?>
        {
            ["text"] = outp.Count > 0 ? string.Join("\n\n" + new string('=', 80) + "\n\n", outp) : "Licence files not found.",
        };
    }
}
