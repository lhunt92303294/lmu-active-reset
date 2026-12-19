// LMU Active Reset - (c) 2026 anonymous developer.
using System.Net.Http;
using System.Text.Json.Nodes;
using LmuActiveReset.Logger;
using LmuActiveReset.Reset;

namespace LmuActiveReset.Host;

/// <summary>
/// v0.20.0: the Balance of Performance page. The BoP tables (bop/bop.json, made from LMU's official BoP document) come
/// with the app and are kept up to date from the repository: the newest of the copy that came with the app, the last
/// downloaded copy and the repository's copy is used, so the page also works offline. The page is told which track
/// and car LMU is on, read once from LMU's shared memory when it asks (it matches them to the tables itself).
/// </summary>
public sealed class BopService
{
    private const string Url = "https://raw.githubusercontent.com/lhunt92303294/lmu-active-reset/main/bop/bop.json";
    private static readonly TimeSpan CheckEvery = TimeSpan.FromHours(6);

    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(15) };
    private readonly object _lock = new();
    private JsonObject? _data;
    private string _source = "";
    private DateTime _checkedAt = DateTime.MinValue;
    private bool _checking;
    private string? _error;

    private (DateTime At, Dictionary<string, object?>? Car) _context = (DateTime.MinValue, null);
    private Dictionary<string, object?>? _lastCar;

    private static string BundledPath => Path.Combine(AppInfo.AppDir, "bop", "bop.json");
    private static string CachePath => Path.Combine(AppInfo.ConfigDir, "bop.json");

    public BopService()
    {
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("LMU-Active-Reset/" + AppInfo.Version);
        var bundled = Read(BundledPath);
        var cached = Read(CachePath);
        if (Newer(cached, bundled)) { _data = cached; _source = "downloaded"; }
        else if (bundled != null) { _data = bundled; _source = "app"; }
    }

    private static JsonObject? Read(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            return JsonNode.Parse(File.ReadAllText(path)) is JsonObject o && Valid(o) ? o : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            AppInfo.Log("BoP file " + path + ": " + e.Message);
            return null;
        }
    }

    private static bool Valid(JsonObject o) =>
        o["format"] is JsonValue f && f.TryGetValue(out int v) && v == 1 && o["tracks"] is JsonArray { Count: > 0 };

    /// <summary>True when a is newer than b (by the document's date, then its version text).</summary>
    private static bool Newer(JsonObject? a, JsonObject? b)
    {
        if (a == null) return false;
        if (b == null) return true;
        int c = string.CompareOrdinal(J.Str(a["date"]), J.Str(b["date"]));
        if (c != 0) return c > 0;
        return string.CompareOrdinal(J.Str(a["bop_version"]), J.Str(b["bop_version"])) > 0;
    }

    /// <summary>The tables, where they came from, and the track and car LMU is on. Asks the repository for a newer copy
    /// now and then (at most every 6 hours, or when <paramref name="check"/> is set), in the background.</summary>
    public Dictionary<string, object?> View(bool check)
    {
        bool start;
        lock (_lock)
        {
            start = !_checking && (check || DateTime.UtcNow - _checkedAt > CheckEvery);
            if (start) _checking = true;
        }
        if (start) _ = Task.Run(Download);
        var car = Car();
        lock (_lock)
            return new Dictionary<string, object?>
            {
                ["data"] = _data?.DeepClone(), ["source"] = _source, ["checking"] = _checking, ["error"] = _error,
                ["checked"] = _checkedAt == DateTime.MinValue ? null : new DateTimeOffset(_checkedAt).ToUnixTimeSeconds(),
                ["car"] = car,
            };
    }

    private async Task Download()
    {
        string? error = null;
        try
        {
            string text = await _http.GetStringAsync(Url).ConfigureAwait(false);
            if (JsonNode.Parse(text) is not JsonObject o || !Valid(o)) throw new InvalidDataException("The BoP file in the repository is not readable.");
            bool newer;
            lock (_lock) newer = Newer(o, _data);
            if (newer)
            {
                Directory.CreateDirectory(AppInfo.ConfigDir);
                ResetSettings.WriteAtomic(CachePath, text);
                lock (_lock) { _data = o; _source = "downloaded"; }
            }
        }
        catch (Exception e)       // whatever goes wrong, the page keeps the BoP it has and can check again
        {
            error = e is HttpRequestException or TaskCanceledException ? "Could not reach GitHub - showing the BoP the app has." : e.Message;
        }
        lock (_lock) { _checking = false; _checkedAt = DateTime.UtcNow; _error = error; }
    }

    /// <summary>The track, car and class LMU reports for the player's car (read at most every 2 s; the last one seen is
    /// kept while LMU is in the menus).</summary>
    private Dictionary<string, object?>? Car()
    {
        lock (_lock)
            if (DateTime.UtcNow - _context.At < TimeSpan.FromSeconds(2)) return _context.Car ?? _lastCar;
        Dictionary<string, object?>? car = null;
        try
        {
            using var shm = LmuSharedMemory.TryOpen();
            if (shm != null)
            {
                var f = new Frame();
                if (shm.Copy(f))
                    car = new Dictionary<string, object?>
                    {
                        ["track"] = f.Track, ["vehicle"] = f.Vehicle, ["class"] = f.VehicleClass, ["live"] = true,
                    };
            }
        }
        catch (Exception e) { AppInfo.Log("BoP: reading the car from LMU failed: " + e.Message); }
        lock (_lock)
        {
            _context = (DateTime.UtcNow, car);
            if (car != null) _lastCar = new Dictionary<string, object?>(car) { ["live"] = false };
            return car ?? _lastCar;
        }
    }
}
