// LMU Active Reset - (c) 2026 anonymous developer.
using System.Buffers.Binary;
using System.Data.Common;
using System.Globalization;
using System.Text;
using DuckDB.NET.Data;

namespace LmuActiveReset.Reset;

/// <summary>
/// v0.17.0: converts an LMU telemetry recording (.duckdb, LMU's own recorder) into a MoTeC log (.ld), every channel of
/// the recording included.
/// <list type="bullet">
/// <item>Time axis: LMU's session clock ("GPS Time", 100 Hz frames). The recording pauses at a restore (the clock jumps
/// about half a second); the gap holds the first values after the restore, so the restore is where the data change.</item>
/// <item>Channels at their own rate. Rows of a slower channel are taken every round(400 / rate) physics steps (LMU runs
/// 400 steps a second; 7 Hz is every 57 steps), else spread evenly over the recording. Event channels (ts, value) are
/// held at 100 Hz. Known channels keep the names, units and scales MoTeC workbooks for LMU use; the rest keep LMU's
/// names (four-wheel tables get FL/FR/RL/RR).</item>
/// <item>Laps: a lap beacon at every line crossing and at every restore (an attempt cut short by a restore is a lap of
/// its own), split beacons from LMU's sector times. The line crossings are LMU's lap start times: exact from the app's
/// lap record (<see cref="LapRecord"/>, kept while the app runs); otherwise from LMU's lap times, which put every valid
/// lap exactly where LMU timed it relative to the laps around it (the start itself is within 0.02 s: LMU writes its
/// events every 0.02 s).</item>
/// </list>
/// Beacon packets like MoTeC loggers write them (see <see cref="MotecLapFix"/>): 0xE000, 0x8000 + counter,
/// 0x4000 | milliseconds of log time, id (100 lap, 56 split), at 5 Hz.
/// </summary>
public static class MotecConvert
{
    public sealed record Lap(int Number, double Start, double Length, bool Full, string Source);

    public sealed record Result(string Output, int Channels, double Duration, List<Lap> Laps, int Restores, int Splits,
        int Exact, int Estimated, bool LapRecord);

    private static readonly string[] Wheels = ["FL", "FR", "RL", "RR"];

    // the names, units and scales LMU workbooks know: table -> (MoTeC name, '{}' = the corner; short name; unit; scale)
    private static readonly Dictionary<string, (string Name, string Short, string Unit, double Scale)> Known = new()
    {
        ["Engine RPM"] = ("Engine RPM", "RPM", "rpm", 1),
        ["Throttle Pos"] = ("Throttle Pos", "Thr", "%", 1),
        ["Brake Pos"] = ("Brake Pos", "Brk", "%", 1),
        ["Steering Pos"] = ("Steering Pos", "Str", "%", 1),
        ["Ground Speed"] = ("Ground Speed", "Spd", "km/h", 1),
        // LMU's "G Force Lat" is the lateral one (it follows steering x speed^2; "G Force Long" follows the brake)
        ["G Force Lat"] = ("G Force Lat", "GLat", "G", 1),
        ["G Force Long"] = ("G Force Long", "GLng", "G", 1),
        ["G Force Vert"] = ("G Force Vert", "GVrt", "G", 1),
        ["Fuel Level"] = ("Fuel Level", "Fuel", "l", 1),
        ["Engine Water Temp"] = ("Water Temp", "WTmp", "C", 1),
        ["Engine Oil Temp"] = ("Oil Temp", "OTmp", "C", 1),
        ["GPS Latitude"] = ("GPS Lat", "Lat", "deg", 1),
        ["GPS Longitude"] = ("GPS Lon", "Lon", "deg", 1),
        ["Susp Pos"] = ("Susp Pos {}", "SPos", "mm", 1000),
        ["RideHeights"] = ("Ride Height {}", "RHgt", "mm", 1000),
        ["Wheel Speed"] = ("Wheel Speed {}", "WSpd", "km/h", 3.6),
        ["Brakes Temp"] = ("Brake Temp {}", "BrkT", "C", 1),
        ["TyresTempLeft"] = ("Tyre Temp {} Inner", "TTIn", "C", 1),
        ["TyresTempCentre"] = ("Tyre Temp {} Mid", "TTMd", "C", 1),
        ["TyresTempRight"] = ("Tyre Temp {} Outer", "TTOt", "C", 1),
        ["TyresPressure"] = ("Tyre Pressure {}", "TyrP", "kPa", 1),
        ["Tyres Wear"] = ("Tyre Wear {}", "TWr", "%", 1),
        ["Gear"] = ("Gear", "Gear", "", 1),
        ["TC"] = ("TC", "TC", "", 1),
        ["ABS"] = ("ABS", "ABS", "", 1),
        ["In Pits"] = ("In Pits", "Pits", "", 1),
        ["Speed Limiter"] = ("Speed Limiter", "SpdL", "", 1),
    };

    private static readonly HashSet<string> NotChannels = new(StringComparer.OrdinalIgnoreCase) { "channelsList", "eventsList", "metadata" };
    private const int LapId = 100, SplitId = 56, BeaconHz = 5;

    private sealed class Chan
    {
        public string Name = "", Short = "", Unit = "";
        public int Freq, Id = -1, Shift, Flag;
        public bool Ints;
        public float[] Data = [];
    }

    private sealed record Column(string Name, string Type);

    // ------------------------------------------------------------------------------------------------ conversion

    /// <summary>The folders where LMU keeps its telemetry recordings (the first that exists is the browser's start).</summary>
    public static IEnumerable<string> RecordingFolders(string? lmuFolder)
    {
        if (!string.IsNullOrEmpty(lmuFolder)) yield return Path.Combine(lmuFolder, "UserData", "Telemetry");
        yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Le Mans Ultimate", "UserData", "Telemetry");
    }

    public static Result Convert(string path)
    {
        try { return ConvertFile(path); }
        catch (DbException e) { throw new UserError("This recording can't be read: " + e.Message); }
    }

    private static Result ConvertFile(string path)
    {
        if (!File.Exists(path)) throw new UserError("That file does not exist.");
        if (!path.EndsWith(".duckdb", StringComparison.OrdinalIgnoreCase)) throw new UserError("This is not an LMU telemetry recording (.duckdb).");

        using var con = Open(path);
        var meta = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in Rows(con, "SELECT key, value FROM metadata")) meta[Str(r[0])] = Str(r[1]);
        var listed = new Dictionary<string, (int Freq, string Unit)>(StringComparer.Ordinal);
        foreach (var r in Rows(con, "SELECT channelName, frequency, unit FROM channelsList")) listed[Str(r[0])] = ((int)Num(r[1]), Str(r[2]));
        var eventUnits = new Dictionary<string, string>(StringComparer.Ordinal);
        try { foreach (var r in Rows(con, "SELECT eventName, unit FROM eventsList")) eventUnits[Str(r[0])] = Str(r[1]); }
        catch (DbException) { }
        var tables = new Dictionary<string, List<Column>>(StringComparer.Ordinal);
        foreach (var r in Rows(con, "SELECT table_name, column_name, data_type FROM information_schema.columns ORDER BY table_name, ordinal_position"))
        {
            string t = Str(r[0]);
            if (!tables.TryGetValue(t, out var cols)) tables[t] = cols = new List<Column>();
            cols.Add(new Column(Str(r[1]), Str(r[2]).ToUpperInvariant()));
        }
        if (!tables.ContainsKey("GPS Time")) throw new UserError("This recording has no \"GPS Time\" table, so it isn't an LMU telemetry recording this app knows.");

        // the session clock: one value per 100 Hz frame
        double[] g = Column0(con, "GPS Time", "value");
        int n = g.Length;
        if (n < 200) throw new UserError("This recording is too short to convert.");
        double t0 = g[0], span = g[n - 1] - t0;
        int Frame(double t)   // the frame whose data stand for session time t (inside a gap: the first frame after it)
        {
            int i = UpperBound(g, t + 0.005) - 1;
            i = Math.Clamp(i, 0, n - 1);
            if (i + 1 < n && t > g[i] + 0.0125) i++;
            return i;
        }
        int n100 = (int)Math.Floor(span * 100 + 1e-6) + 1;
        var frame100 = new int[n100];
        for (int k = 0; k < n100; k++) frame100[k] = Frame(t0 + k / 100.0);

        var chans = new List<Chan>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string Unique(string name)
        {
            name = Ascii(name, 32);
            string b = name;
            for (int k = 2; !names.Add(name); k++) name = Ascii(b, 32 - (k.ToString(CultureInfo.InvariantCulture).Length + 1)) + " " + k;
            return name;
        }

        foreach (var (table, cols) in tables.OrderBy(t => t.Key, StringComparer.Ordinal))
        {
            if (NotChannels.Contains(table)) continue;
            bool isEvent = cols.Any(c => c.Name == "ts");
            var values = cols.Where(c => c.Name != "ts" && IsNumeric(c.Type)).ToList();
            if (values.Count == 0) continue;
            bool ints = values.All(c => IsInteger(c.Type));
            Known.TryGetValue(table, out var known);
            string unit = known.Name != null ? known.Unit
                        : isEvent ? eventUnits.GetValueOrDefault(table, "") : listed.TryGetValue(table, out var l) ? l.Unit : "";
            double scale = known.Name != null ? known.Scale : 1;

            string sql = $"SELECT {(isEvent ? "ts, " : "")}{string.Join(", ", values.Select(c => Quote(c.Name)))} FROM {Quote(table)} ORDER BY rowid";
            var data = Read(con, sql, values.Count + (isEvent ? 1 : 0));
            int rows = data[0].Length;
            if (rows == 0) continue;

            int freq;
            int[] pick;   // for each output sample: the row it shows
            if (isEvent)
            {
                double[] ts = data[0];
                var order = Enumerable.Range(0, rows).OrderBy(i => ts[i]).ThenBy(i => i).ToArray();   // stable by time
                for (int c = 0; c < data.Length; c++) data[c] = order.Select(i => data[c][i]).ToArray();
                ts = data[0];
                freq = 100;
                pick = new int[n100];
                for (int k = 0; k < n100; k++) pick[k] = Math.Max(0, UpperBound(ts, g[frame100[k]] + 0.005) - 1);
            }
            else
            {
                freq = listed.TryGetValue(table, out var lf) && lf.Freq > 0 ? lf.Freq
                     : Math.Max(1, (int)Math.Round((rows - 1) * 100.0 / Math.Max(1, n - 1)));
                freq = Math.Min(freq, 1000);
                int p = Math.Max(1, (int)Math.Round(400.0 / freq));
                var fi = new double[rows];
                bool steps = (int)Math.Floor((n - 1) * 4.0 / p) + 1 == rows;
                for (int j = 0; j < rows; j++) fi[j] = steps ? j * p / 4.0 : j * (n - 1.0) / Math.Max(1, rows - 1);
                int count = (int)Math.Floor(span * freq + 1e-6) + 1;
                pick = new int[count];
                for (int k = 0; k < count; k++)
                {
                    int f = freq == 100 ? frame100[Math.Min(k, n100 - 1)] : Frame(t0 + (double)k / freq);
                    pick[k] = Math.Clamp(UpperBound(fi, f + p / 8.0) - 1, 0, rows - 1);   // the row nearest that frame
                }
            }

            for (int v = 0; v < values.Count; v++)
            {
                double[] col = data[v + (isEvent ? 1 : 0)];
                var outv = new float[pick.Length];
                for (int k = 0; k < pick.Length; k++) outv[k] = (float)(col[pick[k]] * scale);
                string corner = values.Count == 4 ? Wheels[v] : values.Count > 1 ? values[v].Name : "";
                string name = known.Name != null
                    ? (known.Name.Contains("{}") ? known.Name.Replace("{}", corner) : (corner.Length > 0 ? known.Name + " " + corner : known.Name))
                    : (corner.Length > 0 ? table + " " + corner : table);
                string shortName = known.Name != null ? known.Short + corner : ShortName(table) + corner;
                chans.Add(new Chan
                {
                    Name = Unique(name), Short = Ascii(shortName, 8), Unit = Ascii(unit, 12), Freq = freq,
                    Ints = ints && scale == 1 && outv.All(x => x >= -32768 && x <= 32767), Data = outv,
                });
            }
        }

        // ---------------------------------------------------------------------------------------------- laps
        var lapRows = tables.ContainsKey("Lap") ? ReadPairs(con, "Lap") : new List<(double T, double V)>();
        var lapTimes = tables.ContainsKey("Lap Time") ? ReadPairs(con, "Lap Time") : new List<(double T, double V)>();
        var cross = lapRows.Where(r => r.T > t0 + 0.005).Select(r => (T: r.T, Lap: (int?)(int)r.V)).ToList();
        if (tables.ContainsKey("Current Sector"))
        {
            // a line crossing with no Lap row (the formation lap of a race): the sector goes from 3 (0) to 1
            var sec = ReadPairs(con, "Current Sector");
            for (int i = 1; i < sec.Count; i++)
                if (sec[i].V == 1 && sec[i - 1].V == 0 && sec[i].T > t0 + 0.005 && !cross.Any(c => Math.Abs(c.T - sec[i].T) < 0.5))
                    cross.Add((sec[i].T, null));
            cross.Sort((a, b) => a.T.CompareTo(b.T));
        }
        double LapTimeAt(double t)
        {
            // LMU writes the lap time when it changes, at the crossing that ended the lap; none there = unchanged (0: invalid)
            var e = lapTimes.Where(x => Math.Abs(x.T - t) < 0.03).Select(x => (double?)x.V).FirstOrDefault();
            return e ?? 0;
        }

        // the app's lap record of this recording's time
        DateTime? startLocal = DateTime.TryParseExact(meta.GetValueOrDefault("RecordingTime", ""), "yyyy-MM-dd'T'HH_mm_ss'Z'",
            CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var utc)
            ? DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToLocalTime() : null;
        var record = startLocal is { } sl
            ? LapRecord.Between(sl.AddMinutes(-10), sl.AddSeconds(span).AddMinutes(10)).Select(r => r.StartET).ToList()
            : new List<double>();

        var starts = new double[cross.Count];
        var source = new string[cross.Count];
        var linked = new bool[cross.Count];   // the lap that ends at this crossing has an LMU lap time
        int exact = 0;
        for (int i = 0; i < cross.Count;)
        {
            int j = i;
            var cum = new List<double> { 0 };
            while (j + 1 < cross.Count && LapTimeAt(cross[j + 1].T) is var lt && lt > 0)
            {
                cum.Add(cum[^1] + lt);
                linked[j + 1] = true;
                j++;
            }
            double lo = double.MinValue, hi = double.MaxValue;
            for (int k = i; k <= j; k++)
            {
                lo = Math.Max(lo, cross[k].T - 0.02 - cum[k - i]);
                hi = Math.Min(hi, cross[k].T - cum[k - i]);
            }
            double? anchor = null;
            for (int k = i; k <= j && anchor == null; k++)
            {
                double ct = cross[k].T;
                var m = record.Where(s => s >= ct - 0.03 && s <= ct + 0.001).Select(s => (double?)s).FirstOrDefault();
                if (m != null) anchor = m.Value - cum[k - i];
            }
            if (anchor is { } a) { lo = a - 0.0005; hi = a + 0.0005; }
            else if (lo > hi) lo = hi = cross[i].T - 0.01;
            double mid = (lo + hi) / 2, best = mid;
            // i2 shows a lap as the difference of its two beacons, each in whole milliseconds of log time: within the
            // window, take the start nearest its middle that makes every LMU lap time of the chain show exactly
            if (j > i)
            {
                var want = new long[j - i];
                for (int k = 0; k < j - i; k++) want[k] = RoundMs(cum[k + 1] - cum[k]);
                bool found = false;
                int steps = (int)Math.Ceiling((hi - lo) / 0.00005);
                for (int s = 0; s <= steps && !found; s++)
                    foreach (int sign in s == 0 ? new[] { 1 } : new[] { -1, 1 })
                    {
                        double b = mid + sign * s * 0.00005;
                        if (b < lo - 1e-9 || b > hi + 1e-9) continue;
                        bool ok = true;
                        for (int k = 0; k < j - i && ok; k++)
                            ok = RoundMs(b + cum[k + 1] - t0) - RoundMs(b + cum[k] - t0) == want[k];
                        if (ok) { best = b; found = true; break; }
                    }
            }
            for (int k = i; k <= j; k++)
            {
                starts[k] = best + cum[k - i];
                source[k] = anchor != null ? "lap record" : j > i ? "LMU lap time" : "estimated";
                if (anchor != null) exact++;
            }
            i = j + 1;
        }

        // restores: the clock skips (the recording pauses), or the lap distance jumps
        var restores = new List<double>();
        for (int i = 0; i + 1 < n; i++)
            if (g[i + 1] - g[i] > 0.2)
            {
                double t = g[i] + 0.01;
                if (restores.Count == 0 || t - restores[^1] > 1.0) restores.Add(t);
            }
        if (tables.ContainsKey("Lap Dist"))
        {
            double[] d = Column0(con, "Lap Dist", "value");
            double len = d.Where(double.IsFinite).DefaultIfEmpty(0).Max();
            int p = listed.TryGetValue("Lap Dist", out var ld) && ld.Freq > 0 ? (int)Math.Round(400.0 / ld.Freq) : 40;
            for (int j = 0; j + 1 < d.Length; j++)
            {
                bool wrap = d[j] > len - 300 && d[j + 1] < 300 && d[j] - d[j + 1] > 1000;
                if (wrap || Math.Abs(d[j + 1] - d[j]) < 150) continue;
                double t = g[Math.Min(n - 1, (int)Math.Round((j + 1) * p / 4.0))];
                if (!restores.Any(r => Math.Abs(r - t) < 1.0)) restores.Add(t);
            }
            restores.Sort();
        }

        var events = new List<(double T, int Id, string Kind, string Source)>();
        for (int k = 0; k < cross.Count; k++) events.Add((starts[k], LapId, "line", source[k]));
        foreach (var r in restores) events.Add((r, LapId, "restore", ""));
        events.Sort((a, b) => a.T.CompareTo(b.T));

        // splits from LMU's sector times, in laps that start at the line, before any restore in that lap
        var splitTimes = new List<double>();
        var sectorTimes = new List<(double T, double V)>();
        foreach (var t in new[] { "Current Sector1", "Current Sector2" })
            if (tables.ContainsKey(t)) sectorTimes.AddRange(ReadPairs(con, t));
        foreach (var s in starts)
        {
            double next = events.Where(e => e.T > s + 0.5).Select(e => e.T).DefaultIfEmpty(g[n - 1]).Min();
            foreach (var (ts, v) in sectorTimes)
                if (v > 0 && ts > s && ts <= next + 0.05 && Math.Abs(s + v - ts) < 0.05 && s + v < next) splitTimes.Add(s + v);
        }
        foreach (var t in splitTimes) events.Add((t, SplitId, "split", ""));
        events.Sort((a, b) => a.T.CompareTo(b.T));

        // the beacon channel
        int nb = (int)Math.Floor(span * BeaconHz) + 1 + 8;
        var beacon = new float[nb];
        var placed = new List<(double T, int Id, string Kind, string Source)>();
        int counter = 1;
        foreach (var e in events)
        {
            double tl = e.T - t0;
            int s = Math.Max(0, (int)Math.Ceiling(tl * BeaconHz - 1e-9));
            while (s + 3 < nb && (beacon[s] != 0 || beacon[s + 1] != 0 || beacon[s + 2] != 0 || beacon[s + 3] != 0 || (s > 0 && beacon[s - 1] != 0))) s++;
            if (s + 3 >= nb || (double)s / BeaconHz - tl >= 0.95) continue;   // too close to the previous beacon to be told apart
            int ms = (int)Math.Round((tl - Math.Floor(tl)) * 1000);
            double tt = tl;
            if (ms == 1000) { ms = 0; tt = Math.Floor(tl) + 1; if ((double)s / BeaconHz < tt) s = (int)Math.Ceiling(tt * BeaconHz); }
            if (s + 3 >= nb) continue;
            beacon[s] = unchecked((short)0xE000);
            beacon[s + 1] = unchecked((short)(0x8000 | (counter++ & 0x7FFF)));
            beacon[s + 2] = (short)(0x4000 | ms);
            beacon[s + 3] = e.Id;
            placed.Add((Math.Floor(tt) + ms / 1000.0, e.Id, e.Kind, e.Source));
        }
        chans.Add(new Chan { Name = Unique("Beacon"), Unit = "", Freq = BeaconHz, Id = 110, Ints = true, Data = beacon });

        // the lap number, changing at LMU's lap start times
        var lapNum = new float[n100];
        float lapNow = lapRows.Count > 0 ? (float)lapRows[0].V : 0;
        int ci = 0;
        for (int k = 0; k < n100; k++)
        {
            double t = t0 + k / 100.0;
            while (ci < cross.Count && starts[ci] <= t + 1e-9) { if (cross[ci].Lap is { } ln) lapNow = ln; ci++; }
            lapNum[k] = lapNow - 32760;
        }
        chans.Add(new Chan { Name = Unique("Lap Number"), Freq = 100, Id = 2101, Shift = 32760, Flag = 0x0100, Ints = true, Data = lapNum });
        chans.Add(new Chan { Name = Unique("Marker"), Freq = 1, Id = 310, Flag = 0x0100, Ints = true, Data = new float[(int)Math.Floor(span) + 1] });

        // ------------------------------------------------------------------------------------------- the file
        string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "MoTeC");
        if (!Directory.Exists(dir)) dir = Path.GetDirectoryName(Path.GetFullPath(path)) ?? ".";
        string output = Path.Combine(dir, Path.GetFileNameWithoutExtension(path) + ".ld");
        byte[] bytes = Build(chans, meta, startLocal ?? File.GetLastWriteTime(path));
        try
        {
            File.WriteAllBytes(output, bytes);
            string ldx = Path.ChangeExtension(output, ".ldx");
            if (File.Exists(ldx)) File.Delete(ldx);   // i2 keeps the laps it worked out in the .ldx: let it work them out again
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new UserError("The MoTeC file can't be written: " + e.Message); }

        // the laps as i2 will show them
        var laps = new List<Lap>();
        var marks = placed.Where(p => p.Id == LapId).ToList();
        int estimated = 0;
        for (int i = 0; i + 1 < marks.Count; i++)
        {
            bool full = marks[i].Kind == "line" && marks[i + 1].Kind == "line";
            string src = "";
            if (full)
            {
                int k = Array.FindIndex(starts, s => Math.Abs(s - t0 - marks[i + 1].T) < 0.002);
                src = k >= 0 && linked[k] ? "LMU lap time" : marks[i].Source == "lap record" && marks[i + 1].Source == "lap record" ? "lap record" : "estimated";
                if (src == "estimated") estimated++;
            }
            laps.Add(new Lap(i + 1, marks[i].T, marks[i + 1].T - marks[i].T, full, src));
        }
        AppInfo.Log($"MoTeC convert: {Path.GetFileName(path)} -> {Path.GetFileName(output)} - {chans.Count} channels, {span:0.0} s, " +
                    $"{cross.Count} line crossings ({exact} from the lap record), {restores.Count} restores, {splitTimes.Count} splits, " +
                    $"{laps.Count(l => l.Full)} full laps ({estimated} estimated).");
        return new Result(output, chans.Count, span, laps, restores.Count, splitTimes.Count, exact, estimated, record.Count > 0);
    }

    private static long RoundMs(double seconds) => (long)Math.Floor(seconds * 1000 + 0.5);

    // ------------------------------------------------------------------------------------------------ the .ld file

    private static byte[] Build(List<Chan> chans, Dictionary<string, string> meta, DateTime local)
    {
        const int vehicle = 1762, venue = 5078, evt = 8180, metaStart = 11336, head = 124;
        int n = chans.Count;
        var size = chans.Select(c => c.Data.Length * (c.Ints ? 2 : 4)).ToArray();
        long total = metaStart + (long)n * head + size.Sum(x => (long)x);
        if (total > int.MaxValue) throw new UserError("This recording is too long for one MoTeC file.");
        var b = new byte[total];
        int dataStart = metaStart + n * head;
        string track = meta.GetValueOrDefault("TrackName", "");
        string car = meta.GetValueOrDefault("CarName", "");

        U32(b, 0, 0x40); U32(b, 8, metaStart); U32(b, 12, dataStart); U32(b, 36, evt);
        U16(b, 64, 1); U16(b, 66, 0x4240); U16(b, 68, 0xF); U32(b, 70, 0x1F44); Text(b, "ADL", 74, 8);
        U16(b, 82, 420); U16(b, 84, 0xADB0); U32(b, 86, n);
        Text(b, local.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture), 94, 16);
        Text(b, local.ToString("HH:mm:ss", CultureInfo.InvariantCulture), 126, 16);
        Text(b, meta.GetValueOrDefault("DriverName", ""), 158, 64);
        Text(b, car, 222, 64);
        Text(b, track, 350, 64);
        U32(b, 1502, 0xC81A4);
        Text(b, car, vehicle, 64); Text(b, meta.GetValueOrDefault("CarClass", ""), vehicle + 196, 32);
        Text(b, track, venue, 64); U16(b, venue + 1098, vehicle);
        Text(b, "LMU", evt, 64); Text(b, meta.GetValueOrDefault("SessionType", ""), evt + 64, 64); U16(b, evt + 1152, venue);

        int dp = dataStart;
        for (int i = 0; i < n; i++)
        {
            var c = chans[i];
            int o = metaStart + i * head;
            U32(b, o, i == 0 ? 0 : o - head);
            U32(b, o + 4, i == n - 1 ? 0 : o + head);
            U32(b, o + 8, dp);
            U32(b, o + 12, c.Data.Length);
            U16(b, o + 16, c.Id >= 0 ? c.Id : 0x2EE1 + i);
            U16(b, o + 18, c.Ints ? 0x03 : 0x07);
            U16(b, o + 20, c.Ints ? 2 : 4);
            U16(b, o + 22, c.Freq);
            I16(b, o + 24, (short)c.Shift);
            U16(b, o + 26, 1); U16(b, o + 28, 1); I16(b, o + 30, 0);   // mul, scale, dec
            Text(b, c.Name, o + 32, 32);
            Text(b, c.Short, o + 64, 8);
            Text(b, c.Unit, o + 72, 12);
            if (c.Ints)
            {
                // the value range of a 16-bit channel (i2 uses it for the beacon and the lap number)
                float max = c.Data.Length > 0 ? c.Data.Max() : 0, min = c.Data.Length > 0 ? c.Data.Min() : 0;
                BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(o + 84, 4), (int)max);
                BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(o + 88, 4), (int)min);
            }
            if (c.Flag != 0) U16(b, o + 100, c.Flag);
            if (c.Ints)
                foreach (var v in c.Data) { BinaryPrimitives.WriteInt16LittleEndian(b.AsSpan(dp, 2), (short)Math.Clamp(Math.Round(v), -32768, 32767)); dp += 2; }
            else
                foreach (var v in c.Data) { BinaryPrimitives.WriteSingleLittleEndian(b.AsSpan(dp, 4), float.IsFinite(v) ? v : 0f); dp += 4; }
        }
        return b;
    }

    private static void U16(byte[] b, int o, int v) => BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(o, 2), unchecked((ushort)v));
    private static void I16(byte[] b, int o, short v) => BinaryPrimitives.WriteInt16LittleEndian(b.AsSpan(o, 2), v);
    private static void U32(byte[] b, int o, long v) => BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(o, 4), unchecked((uint)v));

    private static void Text(byte[] b, string s, int o, int max)
    {
        s = Ascii(s, max);
        for (int i = 0; i < s.Length; i++) b[o + i] = (byte)s[i];
    }

    private static string Ascii(string s, int max)
    {
        var sb = new StringBuilder();
        foreach (char ch in s ?? "")
        {
            if (sb.Length >= max) break;
            sb.Append(ch >= 32 && ch < 127 ? ch : ch == '°' ? 'd' : '?');
        }
        return sb.ToString();
    }

    private static string ShortName(string table)
    {
        var sb = new StringBuilder();
        foreach (var w in table.Split(' ', StringSplitOptions.RemoveEmptyEntries)) sb.Append(w.Length > 3 ? w[..3] : w);
        return sb.ToString();
    }

    // ------------------------------------------------------------------------------------------------ DuckDB

    private static DuckDBConnection Open(string path)
    {
        var con = new DuckDBConnection("DataSource=:memory:");
        try
        {
            con.Open();
            Exec(con, $"ATTACH '{path.Replace('\\', '/').Replace("'", "''")}' AS rec (READ_ONLY)");
            Exec(con, "USE rec");
            return con;
        }
        catch (DbException e)
        {
            con.Dispose();
            string m = e.Message;
            if (m.Contains("lock", StringComparison.OrdinalIgnoreCase) || m.Contains("being used", StringComparison.OrdinalIgnoreCase))
                throw new UserError("LMU is still writing this recording. Convert it after the session (or after LMU stops recording).");
            throw new UserError("This recording can't be opened: " + m);
        }
    }

    private static void Exec(DuckDBConnection con, string sql)
    {
        using var cmd = con.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    private static List<object?[]> Rows(DuckDBConnection con, string sql)
    {
        using var cmd = con.CreateCommand();
        cmd.CommandText = sql;
        using var r = cmd.ExecuteReader();
        var list = new List<object?[]>();
        while (r.Read())
        {
            var row = new object?[r.FieldCount];
            for (int i = 0; i < r.FieldCount; i++) row[i] = r.IsDBNull(i) ? null : r.GetValue(i);
            list.Add(row);
        }
        return list;
    }

    /// <summary>Reads numeric columns into arrays (a missing value repeats the one before it).</summary>
    private static double[][] Read(DuckDBConnection con, string sql, int columns)
    {
        var cols = new List<double>[columns];
        for (int c = 0; c < columns; c++) cols[c] = new List<double>();
        using var cmd = con.CreateCommand();
        cmd.CommandText = sql;
        using var r = cmd.ExecuteReader();
        while (r.Read())
            for (int c = 0; c < columns; c++)
                cols[c].Add(r.IsDBNull(c) ? (cols[c].Count > 0 ? cols[c][^1] : 0) : Num(r.GetValue(c)));
        return cols.Select(l => l.ToArray()).ToArray();
    }

    private static double[] Column0(DuckDBConnection con, string table, string column) =>
        Read(con, $"SELECT {Quote(column)} FROM {Quote(table)} ORDER BY rowid", 1)[0];

    private static List<(double T, double V)> ReadPairs(DuckDBConnection con, string table)
    {
        var d = Read(con, $"SELECT ts, value FROM {Quote(table)} ORDER BY ts, rowid", 2);
        return d[0].Select((t, i) => (t, d[1][i])).ToList();
    }

    private static string Quote(string name) => "\"" + name.Replace("\"", "\"\"") + "\"";

    private static bool IsInteger(string type) =>
        type is "BOOLEAN" or "TINYINT" or "UTINYINT" or "SMALLINT" or "USMALLINT" or "INTEGER" or "UINTEGER" or "BIGINT" or "UBIGINT";

    private static bool IsNumeric(string type) => IsInteger(type) || type is "FLOAT" or "DOUBLE" or "REAL" || type.StartsWith("DECIMAL", StringComparison.Ordinal);

    private static double Num(object? v) => v switch
    {
        null => 0,
        bool x => x ? 1 : 0,
        _ => System.Convert.ToDouble(v, CultureInfo.InvariantCulture),
    };

    private static string Str(object? v) => v switch
    {
        null => "",
        string s => s,
        _ => System.Convert.ToString(v, CultureInfo.InvariantCulture) ?? "",
    };

    /// <summary>The index of the first element greater than x (the array is sorted).</summary>
    private static int UpperBound(double[] a, double x)
    {
        int lo = 0, hi = a.Length;
        while (lo < hi)
        {
            int m = (lo + hi) >> 1;
            if (a[m] <= x) lo = m + 1; else hi = m;
        }
        return lo;
    }
}
