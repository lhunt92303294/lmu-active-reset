using System.IO.Compression;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using LmuActiveReset.Logger;

namespace LmuActiveReset.Reset;

/// <summary>v0.20.4 (test, read-only): what's needed to find out whether a checkpoint can be used on another layout
/// of the same venue (round 1 - nothing is restored differently).
/// - LMU's track catalog and each layout's track map (its path, from LMU's own web interface), once a day: shows which
///   layouts share world coordinates (and which part of the path they share).
/// - Every new session: the track name and length.
/// - Every save: track, position, heading, lap distance - and a copy of Sector's exact checkpoint (the carry section),
///   so two checkpoints saved at the same spot on two layouts can be compared field by field.</summary>
internal sealed class LayoutProbe
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(5) };
    private static readonly string Dir = Path.Combine(BasicReset.Root, "car-state", "layouts");
    public static string LogFile => Path.Combine(Dir, "layout-probe.log");
    private static string CatalogFile => Path.Combine(Dir, "track-catalog.json");
    private static string MapsFile => Path.Combine(Dir, "trackmaps.json");
    private const int KeepCheckpoints = 8;
    private string? _track;
    private DateTime _nextCatalog = DateTime.MinValue, _nextSession = DateTime.MinValue;
    private int _catalogBusy;

    /// <summary>Call every few hundred ms while LMU runs.</summary>
    public void Tick(bool driving)
    {
        if (!driving || DateTime.UtcNow < _nextSession) return;
        _nextSession = DateTime.UtcNow.AddSeconds(3);
        if (Read() is not { } f) return;
        string track = f.Track;
        if (track.Length == 0 || track == _track) return;
        _track = track;
        Log($"session: track \"{track}\", track length {Num(f.S(88), "F1")} m (shared memory), session {f.Session}, car \"{f.Vehicle}\"");
        if (DateTime.UtcNow >= _nextCatalog && Interlocked.Exchange(ref _catalogBusy, 1) == 0)
        {
            _nextCatalog = DateTime.UtcNow.AddMinutes(30);
            _ = Task.Run(async () =>
            {
                try { await Catalog(); }
                catch (Exception e) when (e is not OutOfMemoryException) { Log("track catalog: not read (" + e.Message + ")"); }
                finally { Interlocked.Exchange(ref _catalogBusy, 0); }
            });
        }
    }

    /// <summary>Sector saved a checkpoint: the car now, and (a moment later) the exact copy that save wrote.</summary>
    public async Task Saved(int pid)
    {
        try
        {
            if (Read() is not { } f) { Log("save: the car could not be read from shared memory"); return; }
            await Task.Delay(1500);
            double yaw = Math.Atan2(f.T(232 + 16), f.T(232 + 64)) * 180 / Math.PI;     // mOri[0].z, mOri[2].z
            string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
            string copy = "-";
            long seq = -1;
            if (SectorCarry.ReadData(pid) is { } d)
            {
                seq = d.Sequence;
                Directory.CreateDirectory(Dir);
                copy = $"checkpoint-{stamp}.bin.gz";
                using (var fs = File.Create(Path.Combine(Dir, copy)))
                using (var gz = new GZipStream(fs, CompressionLevel.SmallestSize))
                    gz.Write(d.Data);
                foreach (var old in new DirectoryInfo(Dir).GetFiles("checkpoint-*.bin.gz").OrderByDescending(x => x.Name).Skip(KeepCheckpoints))
                    old.Delete();
            }
            Log($"save: track \"{f.Track}\", lap distance {Num(f.V(104), "F2")} m of {Num(f.S(88), "F1")}, path lateral {Num(f.V(112), "F2")} m, " +
                $"position {Num(f.PosX, "F3")} / {Num(f.PosY, "F3")} / {Num(f.PosZ, "F3")}, heading {Num(yaw, "F2")}°, speed {Num(f.Speed * 3.6, "F1")} km/h, " +
                $"sector {f.Vb(102)}, exact copy {(copy == "-" ? "none" : $"#{seq} → {copy}")}");
        }
        catch (Exception e) when (e is not OutOfMemoryException) { Log("save: " + e.Message); }
    }

    /// <summary>LMU's catalog of tracks / layouts and each one's track map; then which layouts share their path.</summary>
    private async Task Catalog()
    {
        if (File.Exists(MapsFile) && DateTime.UtcNow - File.GetLastWriteTimeUtc(MapsFile) < TimeSpan.FromDays(1)) { Summary(); return; }
        var catalog = JsonNode.Parse(await Http.GetStringAsync("http://127.0.0.1:6397/rest/race/track")) as JsonArray
                      ?? throw new InvalidDataException("unexpected answer");
        Directory.CreateDirectory(Dir);
        File.WriteAllText(CatalogFile, catalog.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        var maps = new JsonObject();
        foreach (var t in catalog.OfType<JsonObject>())
        {
            if (t["id"]?.GetValue<string>() is not { Length: > 0 } id) continue;
            try
            {
                var points = JsonNode.Parse(await Http.GetStringAsync($"http://127.0.0.1:6397/rest/race/track/{Uri.EscapeDataString(id)}/trackmap"));
                maps[id] = points;
            }
            catch (Exception e) when (e is not OutOfMemoryException) { maps[id] = e.Message; }
            await Task.Delay(100);
        }
        File.WriteAllText(MapsFile, maps.ToJsonString());
        Summary();
    }

    /// <summary>Writes the catalog and the layouts that share their path (points within 3 m) to the log.</summary>
    private static void Summary()
    {
        var catalog = JsonNode.Parse(File.ReadAllText(CatalogFile)) as JsonArray ?? new JsonArray();
        var maps = JsonNode.Parse(File.ReadAllText(MapsFile)) as JsonObject ?? new JsonObject();
        var paths = new Dictionary<string, List<(double X, double Z)>>();
        var lines = new List<string> { $"track catalog: {catalog.Count} layouts" };
        foreach (var t in catalog.OfType<JsonObject>())
        {
            string id = t["id"]?.GetValue<string>() ?? "?";
            var pts = (maps[id] as JsonArray)?.OfType<JsonObject>()
                .Where(p => p["type"] is JsonValue k && k.TryGetValue(out int kind) && kind == 0)
                .Select(p => (X: p["x"]!.GetValue<double>(), Z: p["z"]!.GetValue<double>())).ToList() ?? [];
            if (pts.Count > 0) paths[id] = pts;
            string entry = t.ToJsonString();
            lines.Add($"  {id}: {pts.Count} path points  {(entry.Length > 300 ? entry[..300] + "…" : entry)}");
        }
        // shared path: share of A's points that lie within 3 m of B's path (B's points on a 3 m grid)
        var grids = paths.ToDictionary(p => p.Key, p => Grid(p.Value));
        var ids = paths.Keys.OrderBy(x => x).ToList();
        for (int i = 0; i < ids.Count; i++)
            for (int j = i + 1; j < ids.Count; j++)
            {
                double ab = Shared(paths[ids[i]], grids[ids[j]]), ba = Shared(paths[ids[j]], grids[ids[i]]);
                if (ab >= 0.3 || ba >= 0.3)
                    lines.Add($"shared path: {ids[i]} ↔ {ids[j]}: {ab:P0} of the first and {ba:P0} of the second within 3 m of the other");
            }
        File.AppendAllLines(LogFile, lines.Select(l => $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {l}"));
    }

    private const double Cell = 3;

    private static HashSet<(long, long)> Grid(List<(double X, double Z)> pts)
    {
        var set = new HashSet<(long, long)>();
        foreach (var (x, z) in pts) set.Add(((long)Math.Floor(x / Cell), (long)Math.Floor(z / Cell)));
        return set;
    }

    private static double Shared(List<(double X, double Z)> a, HashSet<(long, long)> b)
    {
        if (a.Count == 0) return 0;
        int hit = 0;
        foreach (var (x, z) in a)
        {
            long cx = (long)Math.Floor(x / Cell), cz = (long)Math.Floor(z / Cell);
            bool near = false;
            for (long dx = -1; dx <= 1 && !near; dx++)
                for (long dz = -1; dz <= 1 && !near; dz++)
                    near = b.Contains((cx + dx, cz + dz));
            if (near) hit++;
        }
        return (double)hit / a.Count;
    }

    private static Frame? Read()
    {
        using var shm = LmuSharedMemory.TryOpen();
        var f = new Frame();
        return shm != null && shm.Copy(f) ? f : null;
    }

    private static string Num(double v, string fmt) => double.IsFinite(v) ? v.ToString(fmt, System.Globalization.CultureInfo.InvariantCulture) : "?";

    private static void Log(string line)
    {
        try
        {
            Directory.CreateDirectory(Dir);
            File.AppendAllText(LogFile, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {line}{Environment.NewLine}", Encoding.UTF8);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
