// LMU Active Reset - (c) 2026 anonymous developer.
using System.Buffers.Binary;
using System.Data.Common;
using System.Globalization;
using System.Text;
using DuckDB.NET.Data;

namespace LmuActiveReset.Reset;

/// <summary>
/// v0.17.6: converts an LMU telemetry recording (.duckdb, LMU's own recorder) into a MoTeC log (.ld) and its lap summary
/// (.ldx), the way the converter the team's MoTeC workbooks were made with does: the same channels, names, rates and
/// file layout, so a converted file opens in those workbooks as before.
/// <list type="bullet">
/// <item>Channels: the table below, at the rate LMU recorded them (channelsList); event tables (ts, value) step-held at
/// 10 Hz; four-wheel tables as FL/FR/RL/RR channels.</item>
/// <item>Lap Number at 100 Hz from LMU's Lap table; a 1 Hz "Beacon (Internal)" with a marker at every line crossing
/// (Current Sector going to 1); a 1 Hz Marker channel.</item>
/// </list>
/// </summary>
public static class MotecConvert
{
    public sealed record Lap(int Number, double Start, double Length, bool Full, string Source, int LmuLap = 0);

    public sealed record Result(string Output, int Channels, double Duration, List<Lap> Laps, int Restores, int Splits,
        int Exact, int Estimated, bool LapRecord, string Fastest, SetupExport.Setup? Setup = null);

    private static readonly string[] Wheels = ["FL", "FR", "RL", "RR"];
    private const int EventStepFreq = 10;

    /// <summary>One channel: DuckDB table → MoTeC channel; Scale multiplies the value; Wheels: value1-4 → FL/FR/RL/RR.</summary>
    private sealed record Spec(string MotecName, string ShortName, string Table, string Unit, double Scale, bool Wheels);

    private static readonly Spec[] Map =
    [
        new("Engine RPM",      "RPM",  "Engine RPM",        "rpm",  1,    false),
        new("Throttle Pos",    "Thr",  "Throttle Pos",      "%",    1,    false),
        new("Brake Pos",       "Brk",  "Brake Pos",         "%",    1,    false),
        new("Steering Pos",    "Str",  "Steering Pos",      "%",    1,    false),
        new("Ground Speed",    "Spd",  "Ground Speed",      "km/h", 1,    false),
        new("G Force Lat",     "GLat", "G Force Long",      "G",    1,    false),
        new("G Force Long",    "GLng", "G Force Lat",       "G",    1,    false),
        new("G Force Vert",    "GVrt", "G Force Vert",      "G",    1,    false),
        new("Fuel Level",      "Fuel", "Fuel Level",        "l",    1,    false),
        new("Water Temp",      "WTmp", "Engine Water Temp", "C",    1,    false),
        new("Oil Temp",        "OTmp", "Engine Oil Temp",   "C",    1,    false),
        new("GPS Lat",         "Lat",  "GPS Latitude",      "deg",  1,    false),
        new("GPS Lon",         "Lon",  "GPS Longitude",     "deg",  1,    false),
        new("Susp Pos",        "SPos", "Susp Pos",          "mm",   1000, true),
        new("Ride Height",     "RHgt", "RideHeights",       "mm",   1000, true),
        new("Wheel Speed",     "WSpd", "Wheel Speed",       "km/h", 3.6,  true),
        new("Brake Temp",      "BrkT", "Brakes Temp",       "C",    1,    true),
        new("Tyre Temp Inner", "TTIn", "TyresTempLeft",     "C",    1,    true),
        new("Tyre Temp Mid",   "TTMd", "TyresTempCentre",   "C",    1,    true),
        new("Tyre Temp Outer", "TTOt", "TyresTempRight",    "C",    1,    true),
        new("Tyre Pressure",   "TyrP", "TyresPressure",     "kPa",  1,    true),
        new("Tyre Wear",       "TWr",  "Tyres Wear",        "%",    1,    true),
        new("Gear",            "Gear", "Gear",              "",     1,    false),
        new("TC",              "TC",   "TC",                "",     1,    false),
        new("ABS",             "ABS",  "ABS",               "",     1,    false),
        new("In Pits",         "Pits", "In Pits",           "",     1,    false),
        new("Speed Limiter",   "SpdL", "Speed Limiter",     "",     1,    false),
    ];

    private sealed class Chan
    {
        public string Name = "", Short = "", Unit = "";
        public int Freq, Shift, Flag100;
        public int? ChanId;
        public bool Int16;
        public double[] Data = [];
        public float[]? Real;           // instead of Data: the extra channels, already in the file's 32-bit form (half the memory)
        public int Length => Real?.Length ?? Data.Length;
    }

    private sealed class Session
    {
        public double Start, Duration;
        public List<(double Ts, double LapNum)> Laps = [];
        public Dictionary<string, string> Meta = new();
        public List<Chan> Channels = [];
    }

    /// <summary>The folders where LMU keeps its telemetry recordings (the first that exists is the browser's start).</summary>
    public static IEnumerable<string> RecordingFolders(string? lmuFolder)
    {
        if (!string.IsNullOrEmpty(lmuFolder)) yield return Path.Combine(lmuFolder, "UserData", "Telemetry");
        yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Le Mans Ultimate", "UserData", "Telemetry");
    }

    /// <param name="allChannels">v0.23.0: also every other table of the recording, after the usual channels, under LMU's own
    /// names and units (the usual channels stay exactly as they are).</param>
    public static Result Convert(string path, bool allChannels = false)
    {
        if (!File.Exists(path)) throw new UserError("That file does not exist.");
        if (!path.EndsWith(".duckdb", StringComparison.OrdinalIgnoreCase)) throw new UserError("This is not an LMU telemetry recording (.duckdb).");
        Session session;
        try { session = ReadSession(path, allChannels); }
        catch (DbException e) { throw new UserError("This recording can't be read: " + e.Message); }

        string dir = OutputFolder(path);
        string baseName = Path.GetFileNameWithoutExtension(path);
        string ldPath = Path.Combine(dir, baseName + ".ld"), ldxPath = Path.Combine(dir, baseName + ".ldx");
        try
        {
            File.WriteAllBytes(ldPath, BuildLd(session));
            File.WriteAllText(ldxPath, BuildLdx(session), new UTF8Encoding(false));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new UserError("The MoTeC file can't be written: " + e.Message); }

        // the laps for the app's list: from one line crossing of LMU's Lap table to the next
        var laps = new List<Lap>();
        var l = session.Laps;
        for (int i = 0; i + 1 < l.Count; i++)
        {
            if (i == 0 && Math.Abs(l[0].Ts - session.Start) < 0.05) continue;   // the recording's start, not a crossing
            laps.Add(new Lap(i + 1, l[i].Ts - session.Start, l[i + 1].Ts - l[i].Ts, true, "", (int)Math.Round(l[i].LapNum)));
        }
        double? fastest = FastestLapSeconds(l);
        AppInfo.Log($"MoTeC convert: {Path.GetFileName(path)} -> {Path.GetFileName(ldPath)} - {session.Channels.Count} channels, " +
                    $"{session.Duration:0.0} s, {l.Count} laps, fastest {FormatLapTime(fastest) ?? "-"}.");
        return new Result(ldPath, session.Channels.Count, session.Duration, laps, 0, 0, 0, 0, false, FormatLapTime(fastest) ?? "", SetupExport.Read(session.Meta));
    }

    private static string OutputFolder(string path)
    {
        string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "MoTeC");
        return Directory.Exists(dir) ? dir : Path.GetDirectoryName(Path.GetFullPath(path)) ?? ".";
    }

    /// <summary>v0.23.0: saves the car setup of a recording as a setup file, next to where its MoTeC log goes (never in LMU's
    /// own folders). CarFound: the first lines came from one of the player's setups for the same car.</summary>
    public static (string Output, bool CarFound) SaveSetup(string path, string? lmuFolder)
    {
        if (!File.Exists(path)) throw new UserError("That file does not exist.");
        SetupExport.Setup? setup;
        try
        {
            using var con = Open(path);
            setup = SetupExport.Read(ReadMeta(con));
        }
        catch (DbException e) { throw new UserError("This recording can't be read: " + e.Message); }
        if (setup == null) throw new UserError("LMU did not store a car setup in this recording.");
        string name = Path.GetFileNameWithoutExtension(path), output = Path.Combine(OutputFolder(path), name + ".svm");
        bool found;
        try { found = SetupExport.Write(setup, output, name, SetupExport.SettingsFolder(path, lmuFolder)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new UserError("The setup file can't be written: " + e.Message); }
        AppInfo.Log($"Setup export: {Path.GetFileName(path)} -> {Path.GetFileName(output)} - {setup.Sections.Sum(s => s.Items.Count)} settings, car lines {(found ? "from a setup of the same car" : "not found")}.");
        return (output, found);
    }

    // ------------------------------------------------------------------------------------------------ reading

    private static Dictionary<string, string> ReadMeta(DuckDBConnection con)
    {
        var meta = new Dictionary<string, string>();
        foreach (var r in Query(con, "SELECT key, value FROM metadata")) meta[Str(r[0])] = Str(r[1]);
        return meta;
    }

    private static DuckDBConnection Open(string dbPath)
    {
        var con = new DuckDBConnection("DataSource=:memory:");
        try
        {
            con.Open();
            Run(con, $"ATTACH '{Esc(dbPath.Replace('\\', '/'))}' AS src (READ_ONLY)");
            Run(con, "USE src");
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

    private static Session ReadSession(string dbPath, bool allChannels)
    {
        using var con = Open(dbPath);
        var gps = Query(con, "SELECT value FROM \"GPS Time\" ORDER BY rowid LIMIT 1");
        if (gps.Count == 0) throw new UserError("This recording has no session clock (\"GPS Time\" is empty).");
        double sessionStart = Num(gps[0][0]);

        var laps = Query(con, "SELECT ts, value FROM \"Lap\" ORDER BY ts").Select(r => (Num(r[0]), Num(r[1]))).ToList();

        // line crossings for the beacon: Current Sector going to 1 (also the formation lap's); the first entry isn't one
        List<double> beaconTimes;
        try
        {
            var crossings = new List<double>();
            double? prev = null;
            foreach (var r in Query(con, "SELECT ts, value FROM \"Current Sector\" ORDER BY ts"))
            {
                double v = Num(r[1]);
                if (v == 1 && prev is not null && prev != 1) crossings.Add(Num(r[0]));
                prev = v;
            }
            beaconTimes = crossings;
        }
        catch (DbException) { beaconTimes = laps.Skip(1).Select(x => x.Item1).ToList(); }

        long total100 = (long)Num(Query(con, "SELECT COUNT(*) as n FROM \"GPS Time\"")[0][0]);
        double duration = total100 / 100.0;

        var meta = ReadMeta(con);
        var freqMap = new Dictionary<string, int>();
        foreach (var r in Query(con, "SELECT channelName, frequency FROM channelsList")) freqMap[Str(r[0])] = (int)Num(r[1]);

        var channels = new List<Chan>();
        foreach (var ch in Map)
        {
            string table = ch.Table;
            if (Num(Query(con, $"SELECT COUNT(*) as n FROM information_schema.tables WHERE table_name = '{Esc(table)}'")[0][0]) == 0) continue;
            var cols = Query(con, $"SELECT column_name FROM information_schema.columns WHERE table_name = '{Esc(table)}'")
                .Select(r => Str(r[0])).ToHashSet(StringComparer.Ordinal);
            bool isEvent = cols.Contains("ts") && !ch.Wheels;   // LMU moved some channels between event and fixed tables
            int freq = isEvent ? EventStepFreq : freqMap.GetValueOrDefault(table, 100);

            if (ch.Wheels)
            {
                var rows = Query(con, $"SELECT value1, value2, value3, value4 FROM \"{table}\"");
                for (int w = 0; w < 4; w++)
                    channels.Add(new Chan
                    {
                        Name = $"{ch.MotecName} {Wheels[w]}", Short = ch.ShortName + Wheels[w], Unit = ch.Unit, Freq = freq,
                        Data = rows.Select(r => Num(r[w]) * ch.Scale).ToArray(),
                    });
            }
            else if (isEvent)
            {
                var rows = Query(con, $"SELECT ts, value FROM \"{table}\" ORDER BY ts");
                channels.Add(new Chan
                {
                    Name = ch.MotecName, Short = ch.ShortName, Unit = ch.Unit, Freq = freq,
                    Data = StepHold(rows.Select(r => Num(r[0]) - sessionStart).ToArray(), rows.Select(r => Num(r[1]) * ch.Scale).ToArray(), EventStepFreq, duration),
                });
            }
            else
            {
                var rows = Query(con, $"SELECT value FROM \"{table}\"");
                channels.Add(new Chan { Name = ch.MotecName, Short = ch.ShortName, Unit = ch.Unit, Freq = freq, Data = rows.Select(r => Num(r[0]) * ch.Scale).ToArray() });
            }
        }

        // Lap Number at 100 Hz, raw value = lap - 32760 with shift 32760, lap channel flag
        var lapNum = StepHold(laps.Select(x => x.Item1 - sessionStart).ToArray(), laps.Select(x => x.Item2).ToArray(), 100, duration)
            .Select(v => v - 32760).ToArray();
        channels.Add(new Chan { Name = "Lap Number", Freq = 100, Data = lapNum, Int16 = true, Shift = 32760, Flag100 = 0x0100, ChanId = 2101 });

        // Beacon (Internal) at 1 Hz: 0 before the first crossing, then 100; at a crossing: marker, crossing id, sub-second
        int maxValidSi = (int)Math.Floor(duration);
        int nBeacon = Math.Max(1, (int)Math.Ceiling(duration) + 10);
        var beacon = new double[nBeacon];
        int prevSi = -1, count = 0;
        foreach (double bt in beaconTimes)
        {
            double t = bt - sessionStart;
            if (t < 0.01) continue;
            int si = (int)Math.Ceiling(t);
            if (si <= 0) continue;
            if (si > maxValidSi) si = maxValidSi;   // MoTeC clips the beacon at the end of the telemetry
            if (prevSi >= 0) for (int k = prevSi + 3; k < si; k++) beacon[k] = 100;
            beacon[si] = -8192;
            if (si + 1 < nBeacon) beacon[si + 1] = -32754 + count;
            if (si + 2 < nBeacon) beacon[si + 2] = JsRound((t - Math.Floor(t)) * 978 + 16388);
            prevSi = si;
            count++;
        }
        if (prevSi >= 0) for (int k = prevSi + 3; k < nBeacon; k++) beacon[k] = 100;
        channels.Add(new Chan { Name = "Beacon (Internal)", Freq = 1, Data = beacon, Int16 = true, ChanId = 110 });
        channels.Add(new Chan { Name = "Marker", Freq = 1, Data = new double[nBeacon], Int16 = true, ChanId = 310, Flag100 = 0x0100 });

        if (allChannels) AddOtherChannels(con, channels, freqMap, sessionStart, duration);

        return new Session { Start = sessionStart, Duration = duration, Laps = laps, Meta = meta, Channels = channels };
    }

    // the session clock (too fine for a MoTeC channel's 32-bit numbers) and the lap number (its own channel above)
    private static readonly HashSet<string> NotAsChannel = new(StringComparer.Ordinal) { "GPS Time", "Lap" };

    /// <summary>Every table LMU lists (channelsList, eventsList) that the usual channels don't use.</summary>
    private static void AddOtherChannels(DuckDBConnection con, List<Chan> channels, Dictionary<string, int> freqMap, double sessionStart, double duration)
    {
        var units = new List<(string Table, string Unit)>();
        foreach (var (list, name) in new[] { ("channelsList", "channelName"), ("eventsList", "eventName") })
            try { units.AddRange(Query(con, $"SELECT {name}, unit FROM {list} ORDER BY {name}").Select(r => (Str(r[0]), Str(r[1])))); }
            catch (DbException) { }                     // an older recording without this list
        var used = Map.Select(m => m.Table).ToHashSet(StringComparer.Ordinal);
        var names = channels.Select(c => c.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var (table, unit) in units)
        {
            if (NotAsChannel.Contains(table) || !used.Add(table)) continue;
            try
            {
                var cols = Query(con, $"SELECT column_name FROM information_schema.columns WHERE table_name = '{Esc(table)}'").Select(r => Str(r[0])).ToHashSet(StringComparer.Ordinal);
                bool wheels = cols.Contains("value1") && cols.Contains("value4"), isEvent = cols.Contains("ts");
                if (!wheels && !cols.Contains("value")) continue;
                if (!isEvent && (!freqMap.TryGetValue(table, out var f) || f <= 0)) continue;   // no rate, no time axis
                string[] values = wheels ? ["value1", "value2", "value3", "value4"] : ["value"];
                var rows = Query(con, "SELECT " + (isEvent ? "ts, " : "") + string.Join(", ", values.Select(v => $"TRY_CAST({v} AS DOUBLE)")) +
                                      $" FROM \"{table.Replace("\"", "\"\"")}\"" + (isEvent ? " ORDER BY ts" : ""));
                if (rows.Count == 0) continue;
                int at = isEvent ? 1 : 0;
                for (int w = 0; w < values.Length; w++)
                {
                    string name = wheels ? $"{table} {Wheels[w]}" : table;
                    if (name.Length > 31 || !names.Add(name)) continue;
                    var data = rows.Select(r => Num(r[at + w])).ToArray();
                    channels.Add(new Chan
                    {
                        Name = name, Short = "", Unit = unit, Freq = isEvent ? EventStepFreq : freqMap[table],
                        Real = (isEvent ? StepHold(rows.Select(r => Num(r[0]) - sessionStart).ToArray(), data, EventStepFreq, duration) : data).Select(v => (float)v).ToArray(),
                    });
                }
            }
            catch (Exception e) when (e is DbException or InvalidCastException or FormatException or OverflowException)
            { AppInfo.Log($"MoTeC convert: {table} left out - {e.Message}"); }
        }
    }

    /// <summary>Step-hold of an event stream onto a fixed rate: each sample carries the last value at or before its time.</summary>
    private static double[] StepHold(double[] times, double[] values, int freq, double duration)
    {
        int n = (int)JsRound(duration * freq);
        var outv = new double[Math.Max(0, n)];
        int ei = 0;
        double last = 0;
        for (int i = 0; i < outv.Length; i++)
        {
            double t = (double)i / freq;
            while (ei < times.Length && times[ei] <= t) { last = values[ei]; ei++; }
            outv[i] = last;
        }
        return outv;
    }

    // ------------------------------------------------------------------------------------------------ the .ld file

    private const int VehiclePtr = 1762, VenuePtr = 5078, EventPtr = 8180, ChanMetaStart = 11336, ChanHeadSize = 124;

    private static byte[] BuildLd(Session s)
    {
        var chans = s.Channels;
        var meta = s.Meta;
        int n = chans.Count;
        var sizes = chans.Select(c => (long)c.Length * (c.Int16 ? 2 : 4)).ToArray();
        long fileSize = ChanMetaStart + (long)n * ChanHeadSize + sizes.Sum();
        if (fileSize > int.MaxValue) throw new UserError("This recording is too long for one MoTeC file.");
        var buf = new byte[fileSize];
        int metaPtr = ChanMetaStart, dataPtr = ChanMetaStart + n * ChanHeadSize;
        var (date, time) = DateAndTime(meta);

        U32(buf, 0, 0x40); U32(buf, 8, metaPtr); U32(buf, 12, dataPtr); U32(buf, 36, EventPtr);
        U16(buf, 64, 1); U16(buf, 66, 0x4240); U16(buf, 68, 0xF); U32(buf, 70, 0x1F44);
        Str(buf, "ADL", 74, 8);
        U16(buf, 82, 420); U16(buf, 84, 0xADB0); U32(buf, 86, n);
        Str(buf, date, 94, 16);
        Str(buf, time, 126, 16);
        Str(buf, meta.GetValueOrDefault("DriverName", ""), 158, 64);
        Str(buf, meta.GetValueOrDefault("CarName", ""), 222, 64);
        Str(buf, meta.GetValueOrDefault("TrackName", ""), 350, 64);
        U32(buf, 1502, 0xC81A4);

        Str(buf, meta.GetValueOrDefault("CarName", ""), VehiclePtr, 64);
        U32(buf, VehiclePtr + 192, 0);
        Str(buf, meta.GetValueOrDefault("CarClass", ""), VehiclePtr + 196, 32);
        Str(buf, meta.GetValueOrDefault("TrackName", ""), VenuePtr, 64);
        U16(buf, VenuePtr + 1098, VehiclePtr);
        Str(buf, "LMU", EventPtr, 64);
        Str(buf, meta.GetValueOrDefault("SessionType", ""), EventPtr + 64, 64);
        U16(buf, EventPtr + 1152, VenuePtr);

        long cur = dataPtr;
        for (int i = 0; i < n; i++)
        {
            var c = chans[i];
            int off = ChanMetaStart + i * ChanHeadSize;
            U32(buf, off, i == 0 ? 0 : ChanMetaStart + (i - 1) * ChanHeadSize);
            U32(buf, off + 4, i == n - 1 ? 0 : ChanMetaStart + (i + 1) * ChanHeadSize);
            U32(buf, off + 8, cur);
            U32(buf, off + 12, c.Length);
            U16(buf, off + 16, c.ChanId ?? 0x2EE1 + i);
            U16(buf, off + 18, c.Int16 ? 0x03 : 0x07);
            U16(buf, off + 20, c.Int16 ? 2 : 4);
            U16(buf, off + 22, c.Freq);
            U16(buf, off + 24, c.Shift);
            U16(buf, off + 26, 1);
            U16(buf, off + 28, 1);
            BinaryPrimitives.WriteInt16LittleEndian(buf.AsSpan(off + 30, 2), 0);
            Str(buf, c.Name, off + 32, 32);
            Str(buf, c.Short, off + 64, 8);
            Str(buf, c.Unit, off + 72, 12);
            if (c.Int16)
            {
                // the value range of a 16-bit channel (MoTeC uses it for the lap channels)
                double max = double.NegativeInfinity, min = double.PositiveInfinity;
                foreach (var v in c.Data) { if (v > max) max = v; if (v < min) min = v; }
                BinaryPrimitives.WriteInt32LittleEndian(buf.AsSpan(off + 84, 4), (int)max);
                BinaryPrimitives.WriteInt32LittleEndian(buf.AsSpan(off + 88, 4), (int)min);
            }
            if (c.Flag100 != 0) U16(buf, off + 100, c.Flag100);
            cur += sizes[i];
        }

        int d = dataPtr;
        foreach (var c in chans)
        {
            if (c.Int16) foreach (var v in c.Data) { BinaryPrimitives.WriteInt16LittleEndian(buf.AsSpan(d, 2), unchecked((short)(long)v)); d += 2; }
            else if (c.Real != null) foreach (var v in c.Real) { BinaryPrimitives.WriteSingleLittleEndian(buf.AsSpan(d, 4), v); d += 4; }
            else foreach (var v in c.Data) { BinaryPrimitives.WriteSingleLittleEndian(buf.AsSpan(d, 4), (float)v); d += 4; }
        }
        return buf;
    }

    /// <summary>The header's date (from the recording time) and time (the session's time of day when LMU gives it).</summary>
    private static (string Date, string Time) DateAndTime(Dictionary<string, string> meta)
    {
        string date = "", time = "";
        if (meta.TryGetValue("RecordingTime", out var rt) && !string.IsNullOrEmpty(rt))
        {
            int z = rt.IndexOf('Z');
            var parts = (z < 0 ? rt : rt[..z] + rt[(z + 1)..]).Split('T');
            var dp = parts[0].Split('-');
            if (dp.Length >= 3) date = $"{dp[2]}/{dp[1]}/{dp[0]}";
            string tp = parts.Length > 1 ? parts[1].Replace('_', ':') : "";
            time = tp.Length <= 8 ? tp : tp[..8];
        }
        if (meta.TryGetValue("SessionTime", out var st) && !string.IsNullOrEmpty(st)) time = st.Length <= 8 ? st : st[..8];
        var now = DateTime.Now;
        if (date.Length == 0) date = $"{now.Day:00}/{now.Month:00}/{now.Year}";
        if (time.Length == 0) time = $"{now.Hour:00}:{now.Minute:00}:{now.Second:00}";
        return (date, time);
    }

    // ------------------------------------------------------------------------------------------------ the .ldx file

    private static string BuildLdx(Session s)
    {
        var laps = s.Laps;
        if (laps.Count == 0)
            return string.Join('\n', "<?xml version=\"1.0\"?>", "<LDXFile Locale=\"English_US.1252\" DefaultLocale=\"C\" Version=\"1.6\">",
                " <Layers>", "  <Details>", "   <String Id=\"Total Laps\" Value=\"1\"/>", "   <String Id=\"Fastest Time\" Value=\"\"/>",
                "   <String Id=\"Fastest Lap\" Value=\"1\"/>", "  </Details>", " </Layers>", "</LDXFile>");
        var lapTimes = laps.Select((lap, i) => i + 1 < laps.Count ? laps[i + 1].Ts - lap.Ts : s.Start + s.Duration - lap.Ts).ToArray();
        bool initLap = Math.Abs(laps[0].Ts - s.Start) < 0.05;
        int first = initLap ? 1 : 0;
        var valid = lapTimes.Skip(first).Take(Math.Max(0, lapTimes.Length - 1 - first)).ToArray();
        int fastestIdx; double fastestSecs;
        if (valid.Length > 0) { int li = Array.IndexOf(valid, valid.Min()); fastestIdx = li + first; fastestSecs = valid[li]; }
        else { fastestIdx = 0; fastestSecs = lapTimes.Length > 0 ? lapTimes[0] : 0; }
        return string.Join('\n', "<?xml version=\"1.0\"?>", "<LDXFile Locale=\"English_US.1252\" DefaultLocale=\"C\" Version=\"1.6\">",
            " <Layers>", "  <Details>", $"   <String Id=\"Total Laps\" Value=\"{laps.Count}\"/>",
            $"   <String Id=\"Fastest Time\" Value=\"{LdxTime(fastestSecs)}\"/>", $"   <String Id=\"Fastest Lap\" Value=\"{fastestIdx + 1}\"/>",
            "  </Details>", " </Layers>", "</LDXFile>");
    }

    private static string LdxTime(double seconds)
    {
        int m = (int)Math.Floor(seconds / 60);
        double rem = seconds - m * 60;
        int sec = (int)Math.Floor(rem);
        int ms = (int)JsRound((rem - sec) * 1000);
        if (ms == 1000) { ms = 0; sec += 1; }
        return string.Create(CultureInfo.InvariantCulture, $"{m}:{sec:00}.{ms:000}");
    }

    private static double? FastestLapSeconds(List<(double Ts, double LapNum)> laps)
    {
        if (laps.Count < 2) return null;
        double best = double.PositiveInfinity;
        for (int i = 1; i < laps.Count; i++) { double dt = laps[i].Ts - laps[i - 1].Ts; if (dt > 0 && dt < best) best = dt; }
        return double.IsFinite(best) ? best : null;
    }

    private static string? FormatLapTime(double? sec)
    {
        if (sec is null || !double.IsFinite(sec.Value)) return null;
        int m = (int)Math.Floor(sec.Value / 60);
        double s = sec.Value - m * 60;
        return $"{m}:{s.ToString("F3", CultureInfo.InvariantCulture).PadLeft(6, '0')}";
    }

    // ------------------------------------------------------------------------------------------------ helpers

    /// <summary>JavaScript's Math.round: halves round up (2.5 → 3, -2.5 → -2).</summary>
    private static double JsRound(double x) => Math.Floor(x + 0.5);

    private static void Run(DuckDBConnection con, string sql)
    {
        using var cmd = con.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    private static List<object?[]> Query(DuckDBConnection con, string sql)
    {
        using var cmd = con.CreateCommand();
        cmd.CommandText = sql;
        using var r = cmd.ExecuteReader();
        var rows = new List<object?[]>();
        while (r.Read())
        {
            var row = new object?[r.FieldCount];
            for (int i = 0; i < r.FieldCount; i++) row[i] = r.IsDBNull(i) ? null : r.GetValue(i);
            rows.Add(row);
        }
        return rows;
    }

    private static string Esc(string s) => s.Replace("'", "''");

    /// <summary>A number from DuckDB; a missing value is 0.</summary>
    private static double Num(object? v) => v switch
    {
        null => 0,
        bool b => b ? 1 : 0,
        _ => System.Convert.ToDouble(v, CultureInfo.InvariantCulture),
    };

    private static string Str(object? v) => v?.ToString() ?? "";

    private static void U16(byte[] b, int o, int v) => BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(o, 2), unchecked((ushort)v));
    private static void U32(byte[] b, int o, long v) => BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(o, 4), unchecked((uint)v));

    /// <summary>A text field: the low 7 bits of each character, cut to the field's length.</summary>
    private static void Str(byte[] b, string? s, int o, int max)
    {
        s ??= "";
        for (int i = 0; i < Math.Min(s.Length, max); i++) b[o + i] = (byte)(s[i] & 0x7F);
    }
}
