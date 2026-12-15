// LMU Active Reset - (c) 2026 anonymous developer.
using System.Text.RegularExpressions;

namespace LmuActiveReset.Host;

/// <summary>
/// v0.19.7: where MoTeC logs and LMU recordings are, for the file chooser of the Telemetry page: DAMPlugin's log folder
/// (from its DAMPlugin.ini "Log dir", else its default), and the folder holding the newest file of a kind, so the chooser
/// opens where the log to fix usually is.
/// </summary>
public static class LogFolders
{
    /// <summary>DAMPlugin's log folder for this LMU folder, or null when none exists.</summary>
    public static string? DamPlugin(string? lmuFolder)
    {
        if (string.IsNullOrEmpty(lmuFolder) || !Directory.Exists(lmuFolder)) return null;
        // DAMPlugin's <DATA_PATH> is LMU's own folder or its UserData folder: both are tried, the one that exists wins
        var dataPaths = new[] { Path.Combine(lmuFolder, "UserData"), lmuFolder };
        string? logDir = null;
        foreach (var ini in new[]
                 {
                     Path.Combine(lmuFolder, "UserData", "PluginData", "DAMPlugin", "DAMPlugin.ini"),
                     Path.Combine(lmuFolder, "PluginData", "DAMPlugin", "DAMPlugin.ini"),
                     Path.Combine(lmuFolder, "Bin64", "Plugins", "DAMPlugin.ini"),
                 })
            if (logDir == null && ReadLogDir(ini) is { } d) logDir = d;
        var candidates = new List<string>();
        foreach (var data in dataPaths)
        {
            if (logDir != null) candidates.Add(Resolve(logDir, lmuFolder, data));
            candidates.Add(Path.Combine(data, "Log"));
        }
        var existing = candidates.Distinct(StringComparer.OrdinalIgnoreCase).Where(Directory.Exists).ToList();
        // the folder with logs in it, else the first one that exists
        return existing.FirstOrDefault(HasLogs) ?? existing.FirstOrDefault();
    }

    private static bool HasLogs(string dir)
    {
        try { return Directory.EnumerateFiles(dir, "*.ld", SearchOption.AllDirectories).Any(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { return false; }
    }

    /// <summary>The "Log dir" value of a DAMPlugin.ini, or null.</summary>
    private static string? ReadLogDir(string ini)
    {
        try
        {
            if (!File.Exists(ini)) return null;
            foreach (var line in File.ReadLines(ini))
            {
                var m = Regex.Match(line, @"^\s*Log dir\s*=\s*""([^""]*)""", RegexOptions.IgnoreCase);
                if (m.Success && m.Groups[1].Value.Trim().Length > 0) return m.Groups[1].Value.Trim();
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return null;
    }

    private static string Resolve(string dir, string lmuFolder, string dataPath)
    {
        if (dir.StartsWith("<DATA_PATH>", StringComparison.OrdinalIgnoreCase)) dir = dataPath + dir["<DATA_PATH>".Length..];
        else if (dir.StartsWith("<USER_PATH>", StringComparison.OrdinalIgnoreCase))
            dir = Path.Combine(lmuFolder, "UserData", "player") + dir["<USER_PATH>".Length..];
        try { return Path.GetFullPath(Path.IsPathRooted(dir) ? dir : Path.Combine(lmuFolder, dir)); }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { return lmuFolder; }
    }

    /// <summary>The newest file matching the pattern in a folder and its subfolders (up to <paramref name="depth"/> deep).</summary>
    public static FileInfo? Newest(string? root, string pattern, int depth)
    {
        if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) return null;
        FileInfo? best = null;
        void Walk(DirectoryInfo d, int left)
        {
            try
            {
                foreach (var f in d.EnumerateFiles(pattern))
                    if (best == null || f.LastWriteTimeUtc > best.LastWriteTimeUtc) best = f;
                if (left > 0)
                    foreach (var s in d.EnumerateDirectories())
                        if (!s.Attributes.HasFlag(FileAttributes.Hidden) && !s.Attributes.HasFlag(FileAttributes.ReparsePoint)) Walk(s, left - 1);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
        }
        Walk(new DirectoryInfo(root), depth);
        return best;
    }

    /// <summary>The folder of the newest matching file under any of the folders, or null when none has one.</summary>
    public static string? FolderOfNewest(IEnumerable<string?> roots, string pattern, int depth) =>
        roots.Select(r => Newest(r, pattern, depth)).Where(f => f != null).OrderByDescending(f => f!.LastWriteTimeUtc)
             .FirstOrDefault()?.DirectoryName;
}
