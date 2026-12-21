// LMU Active Reset - (c) 2026 anonymous developer.
using System.Runtime.InteropServices;
using System.Text;
using LmuActiveReset.Reset;

namespace LmuActiveReset;

/// <summary>
/// "Copy log": one text with everything needed to help someone (app and Windows version, Active Reset state, the end of
/// error.log and of the newest reset listener logs). The Windows user name is replaced by &lt;user&gt;, so it can be
/// pasted where the user asks for help. A copy is also saved as support-log.txt.
/// </summary>
public static class SupportLog
{
    private const int ErrorLines = 150, ListenerLines = 120, ListenerFiles = 3;

    public static string Build(ResetController reset)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"=== {AppInfo.Name} {AppInfo.Version} - support log ===");
        sb.AppendLine($"Created: {DateTime.Now:yyyy-MM-dd HH:mm:ss} (UTC {DateTime.UtcNow:HH:mm})");
        sb.AppendLine($"Windows: {RuntimeInformation.OSDescription} {RuntimeInformation.OSArchitecture}   .NET: {RuntimeInformation.FrameworkDescription}");
        sb.AppendLine($"Program folder: {AppInfo.AppDir}");
        sb.AppendLine($"Installed with setup: {File.Exists(Path.Combine(AppInfo.AppDir, "Uninstall " + AppInfo.Name + ".exe"))}");
        {
            sb.AppendLine();
            sb.AppendLine("=== Active Reset ===");
            try { sb.Append(reset.SupportSummary()); }
            catch (Exception e) { sb.AppendLine("(not available: " + e.Message + ")"); }
        }
        if (reset.BasicBuildScan is { } scan)
        {
            sb.AppendLine();
            sb.AppendLine("=== Basic reset build scan (code fingerprints of this LMU build, for a resolver update) ===");
            sb.AppendLine(scan.TrimEnd());
        }
        {
            sb.AppendLine();
            sb.AppendLine("=== LMU build identity (for adding Sector support to a new LMU build) ===");
            try { sb.Append(BuildIdentity.Describe(reset.LmuFolder)); }
            catch (Exception e) { sb.AppendLine("(not available: " + e.Message + ")"); }
        }
        sb.AppendLine();
        sb.AppendLine($"=== error.log (last {ErrorLines} lines) ===");
        sb.AppendLine(Tail(Path.Combine(AppInfo.ConfigDir, "error.log"), ErrorLines) ?? "(empty - no errors logged)");
        sb.AppendLine();
        if (BasicReset.ProbeFile is { Length: > 0 } probe && File.Exists(probe))
        {
            sb.AppendLine("=== battery-probe.log (last 120 lines: the battery after the garage) ===");
            sb.AppendLine(Tail(probe, 120) ?? "(empty)");
            sb.AppendLine();
        }
        if (File.Exists(BasicReset.CarLogFile))
        {
            sb.AppendLine("=== car-state.log (last 60 lines: car values that did not match at a save) ===");
            sb.AppendLine(Tail(BasicReset.CarLogFile, 60) ?? "(empty)");
            sb.AppendLine();
        }
        if (File.Exists(PitProbe.LogFile))
        {
            sb.AppendLine("=== pit-test.log (last 300 lines: the car's full state at saves, after the pits and after restores) ===");
            sb.AppendLine(Tail(PitProbe.LogFile, 300) ?? "(empty)");
            sb.AppendLine();
        }
        if (File.Exists(SetupCheck.LogFile))
        {
            sb.AppendLine("=== setup-check.log (last 200 lines: setup values after the exact restore after the pits - kept or set back) ===");
            sb.AppendLine(Tail(SetupCheck.LogFile, 200) ?? "(empty)");
            sb.AppendLine();
        }
        if (File.Exists(LaunchProbe.LogFile))
        {
            sb.AppendLine("=== launcher-probe.log (what LMU's menu offers: cars, liveries, settings, weather) ===");
            sb.AppendLine(Tail(LaunchProbe.LogFile, 1500) ?? "(empty)");
            sb.AppendLine();
        }
        if (File.Exists(LayoutProbe.LogFile))
        {
            sb.AppendLine("=== layout-probe.log (last 300 lines: track layouts, shared paths and the car at each save) ===");
            sb.AppendLine(Tail(LayoutProbe.LogFile, 300) ?? "(empty)");
            sb.AppendLine();
        }
        if (File.Exists(BasicReset.LapProbeFile))
        {
            sb.AppendLine("=== lap-probe.log (last 400 lines: LMU's lap bookkeeping around saves, restores and laps) ===");
            sb.AppendLine(Tail(BasicReset.LapProbeFile, 400) ?? "(empty)");
            sb.AppendLine();
        }
        if (File.Exists(PackImport.LastLogPath))
        {
            sb.AppendLine("=== build log of the last imported build pack file (last 120 lines) ===");
            sb.AppendLine(Tail(PackImport.LastLogPath, 120) ?? "(empty)");
            sb.AppendLine();
        }
        if (File.Exists(BasicReset.LapLogFile))
        {
            sb.AppendLine("=== lap-count.log (last 40 lines: LMU's lap count put back after restores) ===");
            sb.AppendLine(Tail(BasicReset.LapLogFile, 40) ?? "(empty)");
            sb.AppendLine();
        }
        try
        {
            string dir = Path.Combine(ResetRuntime.Workspace(), "logs");
            var files = Directory.Exists(dir)
                ? new DirectoryInfo(dir).GetFiles("*.log").OrderByDescending(f => f.LastWriteTimeUtc).Take(ListenerFiles).ToList()
                : new List<FileInfo>();
            if (files.Count == 0) sb.AppendLine("=== Reset listener logs: none yet ===");
            foreach (var f in files)
            {
                sb.AppendLine($"=== {f.Name} ({f.LastWriteTime:yyyy-MM-dd HH:mm}, last {ListenerLines} lines) ===");
                sb.AppendLine(Tail(f.FullName, ListenerLines) ?? "(empty)");
                sb.AppendLine();
            }
        }
        catch (Exception e) { sb.AppendLine("=== Reset listener logs: not available (" + e.Message + ") ==="); }
        return Anonymise(sb.ToString());
    }

    /// <summary>Builds the log, saves support-log.txt and puts the text on the clipboard.</summary>
    public static Dictionary<string, object?> Copy(ResetController reset)
    {
        string text = Build(reset);
        string path = Path.Combine(AppInfo.ConfigDir, "support-log.txt");
        try { File.WriteAllText(path, text, new UTF8Encoding(false)); }
        catch (Exception e) { AppInfo.Log("support-log.txt: " + e.Message); path = ""; }
        bool copied = false;
        var th = new Thread(() =>
        {
            for (int i = 0; i < 5 && !copied; i++)
            {
                try
                {
                    System.Windows.Clipboard.SetText(text);
                    copied = true;
                }
                catch (COMException) { Thread.Sleep(60); }      // clipboard briefly held by another program
                catch (Exception e) { AppInfo.Log("Clipboard: " + e.Message); break; }
            }
        });
        th.SetApartmentState(ApartmentState.STA);
        th.Start();
        th.Join(TimeSpan.FromSeconds(3));
        return new Dictionary<string, object?> { ["copied"] = copied, ["path"] = path, ["chars"] = text.Length };
    }

    public static void Reveal()
    {
        string path = Path.Combine(AppInfo.ConfigDir, "support-log.txt");
        if (File.Exists(path)) AppInfo.OpenPath(path, reveal: true);
        else AppInfo.OpenPath(AppInfo.ConfigDir);
    }

    /// <summary>Last lines of a text file that may still be open for writing.</summary>
    private static string? Tail(string path, int lines)
    {
        try
        {
            if (!File.Exists(path)) return null;
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            long start = Math.Max(0, fs.Length - 256 * 1024);
            fs.Seek(start, SeekOrigin.Begin);
            using var rd = new StreamReader(fs, Encoding.UTF8);
            var all = rd.ReadToEnd().Replace("\r\n", "\n").Split('\n');
            int skip = start > 0 ? 1 : 0;                       // first line may be cut off
            var keep = all.Skip(skip).Where(l => l.Length > 0).ToList();
            var tail = keep.Skip(Math.Max(0, keep.Count - lines));
            string text = string.Join("\n", tail.Select(l => l.Length > 600 ? l[..600] + " …" : l));
            return text.Length == 0 ? null : text;
        }
        catch (Exception e) { return "(could not be read: " + e.Message + ")"; }
    }

    private static string Anonymise(string text)
    {
        string user = Environment.UserName;
        if (user.Length < 2) return text;
        return text.Replace("\\" + user + "\\", "\\<user>\\", StringComparison.OrdinalIgnoreCase)
                   .Replace("\\" + user + "\n", "\\<user>\n", StringComparison.OrdinalIgnoreCase)
                   .Replace("/" + user + "/", "/<user>/", StringComparison.OrdinalIgnoreCase);
    }
}
