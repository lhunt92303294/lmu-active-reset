// LMU Active Reset - (c) 2026 anonymous developer.
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace LmuActiveReset.Reset;

/// <summary>
/// The identity values Sector's runtime checks for an LMU build (file hashes, the UI bundle member and the appBuild
/// number), so a new build can be supported from one "Copy log". Read-only: files are hashed, LMU's local web
/// interface is asked for /navigation/state.
/// </summary>
public static class BuildIdentity
{
    private static readonly string[] Files =
    {
        "Le Mans Ultimate.exe", "PluginsAdapter.exe",
        @"Support\SharedMemoryInterface\SharedMemoryInterface.hpp",
        @"Support\SharedMemoryInterface\InternalsPlugin.hpp",
        @"Support\SharedMemoryInterface\PluginObjects.hpp",
    };
    private static readonly HttpClient Http = new(new HttpClientHandler { UseProxy = false }) { Timeout = TimeSpan.FromMilliseconds(800) };

    public static string Describe(string? folder)
    {
        var sb = new StringBuilder();
        if (!GameProcesses.ValidFolder(folder)) return "LMU folder not set or not valid.\n";
        foreach (var rel in Files)
        {
            string path = Path.Combine(folder!, rel);
            try
            {
                using var f = File.OpenRead(path);
                long size = f.Length;
                sb.AppendLine($"file {rel} size {size} sha256 {Convert.ToHexString(SHA256.HashData(f))}");
            }
            catch (Exception e) { sb.AppendLine($"file {rel}: {e.Message}"); }
        }
        try
        {
            using var zip = ZipFile.OpenRead(Path.Combine(folder!, "Bin", "UI.zip"));
            int shown = 0;
            var scripts = zip.Entries.Where(e => e.FullName.EndsWith(".js", StringComparison.OrdinalIgnoreCase) && e.Length is > 0 and <= 64L * 1024 * 1024)
                .OrderByDescending(e => e.Length).ToList();
            foreach (var entry in scripts)
            {
                string name = entry.FullName.Replace('\\', '/');
                bool main = name.StartsWith("start/assets/app-");
                if (!main && entry.Length < 512 * 1024) continue;         // the menu logic lives in one of the big bundles
                using var s = entry.Open();
                var bytes = new MemoryStream(); s.CopyTo(bytes);
                string text = Encoding.UTF8.GetString(bytes.ToArray());
                bool single = text.Contains("getIsSingleplayer"), grandPrix = text.Contains("SETTING_GRANDPRIX");
                if (!main && !single && !grandPrix && shown >= 8) continue;
                shown++;
                sb.AppendLine($"ui {name} size {entry.Length} sha256 {Convert.ToHexString(SHA256.HashData(bytes.ToArray())).ToLowerInvariant()}"
                              + $" getIsSingleplayer {single} SETTING_GRANDPRIX {grandPrix}");
            }
            if (shown == 0) sb.AppendLine($"ui: no large .js files in UI.zip ({zip.Entries.Count} entries)");
        }
        catch (Exception e) { sb.AppendLine("ui: " + e.Message); }
        try
        {
            using var cts = new CancellationTokenSource(800);
            string body = Http.GetStringAsync("http://127.0.0.1:6397/navigation/state", cts.Token).GetAwaiter().GetResult();
            var st = (JsonNode.Parse(body) as JsonObject)?["state"] as JsonObject;
            sb.AppendLine($"appBuild {st?["appBuild"]?.ToJsonString() ?? "?"} settingMode {st?["settingMode"]?.ToJsonString() ?? "?"}"
                          + $" gameSession {st?["gameSession"]?.ToJsonString() ?? "?"}");
        }
        catch (Exception) { sb.AppendLine("appBuild: LMU not running (start LMU and press Copy log again to include it)"); }
        return sb.ToString();
    }
}
