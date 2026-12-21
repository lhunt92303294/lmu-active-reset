using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace LmuActiveReset.Reset;

/// <summary>v0.20.5 (test, read-only): what LMU's menu offers for a launcher - cars and liveries, tracks, session,
/// difficulty, advanced and assist settings with their values, weather. Taken once per LMU run while LMU is in its
/// main menu. Only reads (GET, plus LMU's "request preset", which returns the current session preset). The raw
/// answers go to car-state/launcher-probe/*.json; a summary to launcher-probe.log (in the Copy log).</summary>
internal sealed class LaunchProbe
{
    private static readonly HttpClient Http = new() { BaseAddress = new Uri("http://127.0.0.1:6397/"), Timeout = TimeSpan.FromSeconds(8) };
    private static readonly string Dir = Path.Combine(BasicReset.Root, "car-state", "launcher-probe");
    public static string LogFile => Path.Combine(Dir, "launcher-probe.log");
    private static readonly JsonSerializerOptions Pretty = new() { WriteIndented = true };
    private DateTime _next = DateTime.MinValue;
    private bool _done;
    private int _busy;

    public void Tick(bool lmuRunning)
    {
        if (!lmuRunning) { _done = false; return; }
        if (_done || DateTime.UtcNow < _next || Interlocked.Exchange(ref _busy, 1) != 0) return;
        _next = DateTime.UtcNow.AddSeconds(30);
        _ = Task.Run(async () =>
        {
            try { if (await Run()) _done = true; }
            // LMU still starting (its web interface not up yet) or busy: try again in 30 s
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { }
            catch (Exception e) when (e is not OutOfMemoryException) { Log(["not taken: " + e.Message]); _done = true; }
            finally { Interlocked.Exchange(ref _busy, 0); }
        });
    }

    private static async Task<bool> Run()
    {
        // only in the main menu (and not loading): the menu routes describe the menu's selection
        var nav = await Get("navigation/state") as JsonObject;
        if (nav == null) return false;
        string state = nav["state"]?["navigationState"] is JsonValue sv && sv.TryGetValue(out string? st) ? st ?? "" : "";
        bool loading = nav["loadingStatus"]?["loading"] is JsonValue lv && lv.TryGetValue(out bool l) && l;
        if (state != "NAV_MAIN_MENU" || loading) return false;

        Directory.CreateDirectory(Dir);
        var lines = new List<string> { $"LMU menu: {state}" };
        var routes = new (string Name, string Path, bool Post)[]
        {
            ("navigation-state", "navigation/state", false),
            ("all-vehicles", "rest/sessions/getAllVehicles", false),
            ("race-car", "rest/race/car", false),
            ("race-track", "rest/race/track", false),
            ("session-setup", "rest/garage/UIScreen/SessionSetup", false),
            ("sessions", "rest/sessions", false),
            ("session-amounts", "rest/sessions/amount", false),
            ("weather", "rest/sessions/weather", false),
            ("options-settings", "rest/options/settings", false),
            ("save-json", "rest/sessions/SaveLoad/getSaveJSON", false),
            ("preset", "rest/sessions/SessionPresets/requestPreset", true),
        };
        var got = new Dictionary<string, JsonNode?>();
        foreach (var (name, path, post) in routes)
        {
            try
            {
                var node = post ? await Post(path) : await Get(path);
                got[name] = node;
                File.WriteAllText(Path.Combine(Dir, name + ".json"), node?.ToJsonString(Pretty) ?? "null");
                lines.Add($"{name}: {Shape(node)}");
            }
            catch (Exception e) when (e is not OutOfMemoryException) { lines.Add($"{name}: not read ({e.Message})"); }
        }

        Cars(lines, "all-vehicles", got.GetValueOrDefault("all-vehicles"));
        Cars(lines, "race-car", got.GetValueOrDefault("race-car"));
        if (got.GetValueOrDefault("sessions") is JsonObject sessions)
        {
            lines.Add($"session settings ({sessions.Count}):");
            foreach (var (k, v) in sessions) lines.Add($"  {k}: {Cut(v?.ToJsonString(), 260)}");
        }
        if (got.GetValueOrDefault("options-settings") is JsonObject options)
        {
            lines.Add($"options ({options.Count}):");
            foreach (var (k, v) in options) lines.Add($"  {k}: {Cut(v?.ToJsonString(), 200)}");
        }
        if (got.GetValueOrDefault("preset") is JsonObject preset)
        {
            lines.Add("preset top level: " + string.Join(", ", preset.Select(p => p.Key)));
            if (preset["Player"] is JsonObject player)
                foreach (var (section, body) in player)
                {
                    if (body is JsonObject o)
                    {
                        lines.Add($"preset Player.{section} ({o.Count}):");
                        foreach (var (k, v) in o) lines.Add($"  {k}: {Cut(v?.ToJsonString(), 160)}");
                    }
                    else lines.Add($"preset Player.{section}: {Cut(body?.ToJsonString(), 200)}");
                }
            foreach (var (k, v) in preset)
                if (k != "Player") lines.Add($"preset {k}: {Cut(v?.ToJsonString(), 600)}");
        }
        lines.Add("weather: " + Cut(got.GetValueOrDefault("weather")?.ToJsonString(), 3000));
        lines.Add("session setup: " + Cut(got.GetValueOrDefault("session-setup")?.ToJsonString(), 2500));
        lines.Add("amounts: " + Cut(got.GetValueOrDefault("session-amounts")?.ToJsonString(), 400));
        Log(lines);
        return true;
    }

    /// <summary>The car list: how entries look, per class counts, and every livery-like entry in full.</summary>
    private static void Cars(List<string> lines, string name, JsonNode? node)
    {
        if (node is not JsonArray cars) return;
        lines.Add($"{name}: {cars.Count} entries; first entry: {Cut(cars.FirstOrDefault()?.ToJsonString(), 1500)}");
        var byPath = cars.OfType<JsonObject>()
            .GroupBy(c => Cut(c["fullPathTree"]?.ToJsonString() ?? c["classes"]?.ToJsonString() ?? "?", 120))
            .OrderBy(g => g.Key);
        foreach (var g in byPath) lines.Add($"  {g.Key}: {g.Count()}");
        int listed = 0;
        foreach (var c in cars.OfType<JsonObject>())
        {
            string text = c.ToJsonString();
            bool custom = text.Contains("custom", StringComparison.OrdinalIgnoreCase) || text.Contains("livery", StringComparison.OrdinalIgnoreCase)
                          || c["owned"]?.ToJsonString() == "false";
            if (!custom || listed++ >= 40) continue;
            lines.Add($"  livery-like: {Cut(text, 700)}");
        }
        if (listed > 40) lines.Add($"  … {listed - 40} more livery-like entries (see {name}.json)");
    }

    private static string Shape(JsonNode? n) => n switch
    {
        JsonArray a => $"array of {a.Count}",
        JsonObject o => $"object with {o.Count} keys",
        null => "empty",
        _ => Cut(n.ToJsonString(), 80),
    };

    private static string Cut(string? s, int max) => s == null ? "-" : s.Length <= max ? s : s[..max] + "…";

    private static async Task<JsonNode?> Get(string path)
    {
        using var r = await Http.GetAsync(path);
        if (!r.IsSuccessStatusCode) throw new HttpRequestException($"HTTP {(int)r.StatusCode}");
        string text = await r.Content.ReadAsStringAsync();
        return text.Length == 0 ? null : JsonNode.Parse(text);
    }

    private static async Task<JsonNode?> Post(string path)
    {
        using var r = await Http.PostAsync(path, null);
        if (!r.IsSuccessStatusCode) throw new HttpRequestException($"HTTP {(int)r.StatusCode}");
        string text = await r.Content.ReadAsStringAsync();
        return text.Length == 0 ? null : JsonNode.Parse(text);
    }

    private static void Log(IEnumerable<string> lines)
    {
        try
        {
            Directory.CreateDirectory(Dir);
            // one probe per file run: the newest replaces the previous summary
            File.WriteAllLines(LogFile, lines.Select(l => $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {l}"), Encoding.UTF8);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
