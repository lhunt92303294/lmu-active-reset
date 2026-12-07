// LMU Active Reset - (c) 2026 anonymous developer.
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace LmuActiveReset.Reset;

/// <summary>The Steam folder and every Steam library folder on this PC (to find Le Mans Ultimate).</summary>
internal static class SteamLibraries
{
    public static List<string> Roots()
    {
        var roots = new List<string>();
        foreach (var (hive, key, val) in new[]
                 {
                     (Registry.CurrentUser, @"Software\Valve\Steam", "SteamPath"),
                     (Registry.LocalMachine, @"SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath"),
                     (Registry.LocalMachine, @"SOFTWARE\Valve\Steam", "InstallPath"),
                 })
        {
            try
            {
                using var k = hive.OpenSubKey(key);
                if (k?.GetValue(val) is string s && s.Length > 0) roots.Add(s.Replace('/', '\\'));
            }
            catch { /* ignore */ }
        }
        foreach (string env in new[] { "ProgramFiles(x86)", "ProgramFiles" })
        {
            string? v = Environment.GetEnvironmentVariable(env);
            if (!string.IsNullOrEmpty(v)) roots.Add(Path.Combine(v, "Steam"));
        }
        foreach (char d in "CDEFGH")
            roots.AddRange(new[] { $"{d}:\\Steam", $"{d}:\\SteamLibrary", $"{d}:\\Games\\Steam", $"{d}:\\Games\\SteamLibrary" });
        var extra = new List<string>();
        foreach (string r in roots.ToList())
        {
            string vdf = Path.Combine(r, "steamapps", "libraryfolders.vdf");
            if (!File.Exists(vdf)) continue;
            try
            {
                foreach (Match m in Regex.Matches(File.ReadAllText(vdf), "\"path\"\\s+\"([^\"]+)\""))
                    extra.Add(m.Groups[1].Value.Replace("\\\\", "\\"));
            }
            catch { /* ignore */ }
        }
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var outp = new List<string>();
        foreach (string r in roots.Concat(extra))
        {
            string key;
            try { key = Path.GetFullPath(r).TrimEnd('\\'); } catch { continue; }
            if (seen.Add(key)) outp.Add(r);
        }
        return outp;
    }
}
