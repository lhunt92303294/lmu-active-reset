// LMU Active Reset - (c) 2026 anonymous developer.
using System.Globalization;
using System.Text.Json;
using InactiveReset.Core;

namespace LmuActiveReset.Reset;

/// <summary>
/// v0.16.4: LMU's own lap start times (telemetry mLapStartET, the exact moment the car crossed the line in the session's
/// clock), kept while the app runs. MoTeC loggers write their lap beacons late or not at all after restores; the MoTeC
/// lap fix (<see cref="MotecLapFix"/>) uses these times to put every lap start back exactly where LMU timed it.
/// One JSON line per lap start: local wall time, track, car, lap number, lap start time.
/// </summary>
public static class LapRecord
{
    private static readonly object Lock = new();
    private static double _lastStart = double.NaN;
    private static string _lastTrack = "";
    private static bool _pruned;
    private const int KeepLines = 20000;

    public static string FilePath => Path.Combine(AppInfo.ConfigDir, "lap-starts.jsonl");

    public sealed record Entry(DateTime Wall, string Track, string Car, int Lap, double StartET);

    /// <summary>Called about ten times a second with the player's telemetry.</summary>
    public static void Observe(CarTelemetry t)
    {
        if (!double.IsFinite(t.LapStartET) || t.LapStartET <= 0 || t.LapNumber <= 0) return;
        lock (Lock)
        {
            if (t.LapStartET == _lastStart && t.TrackName == _lastTrack) return;
            _lastStart = t.LapStartET;
            _lastTrack = t.TrackName;
            try
            {
                Directory.CreateDirectory(AppInfo.ConfigDir);
                if (!_pruned) { Prune(); _pruned = true; }
                var line = JsonSerializer.Serialize(new Dictionary<string, object>
                {
                    ["wall"] = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss.fff", CultureInfo.InvariantCulture),
                    ["track"] = t.TrackName, ["car"] = t.VehicleName, ["lap"] = t.LapNumber,
                    ["start_et"] = t.LapStartET,
                });
                File.AppendAllText(FilePath, line + "\n");
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>The lap starts recorded between two local times.</summary>
    public static List<Entry> Between(DateTime from, DateTime to)
    {
        var list = new List<Entry>();
        string[] lines;
        lock (Lock)
        {
            try { lines = File.Exists(FilePath) ? File.ReadAllLines(FilePath) : Array.Empty<string>(); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return list; }
        }
        foreach (var l in lines)
        {
            try
            {
                using var d = JsonDocument.Parse(l);
                var r = d.RootElement;
                var wall = DateTime.ParseExact(r.GetProperty("wall").GetString()!, "yyyy-MM-ddTHH:mm:ss.fff", CultureInfo.InvariantCulture);
                if (wall < from || wall > to) continue;
                list.Add(new Entry(wall, r.GetProperty("track").GetString() ?? "", r.GetProperty("car").GetString() ?? "",
                    r.GetProperty("lap").GetInt32(), r.GetProperty("start_et").GetDouble()));
            }
            catch (Exception e) when (e is JsonException or FormatException or KeyNotFoundException or InvalidOperationException) { }
        }
        return list;
    }

    private static void Prune()
    {
        if (!File.Exists(FilePath)) return;
        var lines = File.ReadAllLines(FilePath);
        if (lines.Length > KeepLines) File.WriteAllLines(FilePath, lines[^(KeepLines / 2)..]);
    }
}
