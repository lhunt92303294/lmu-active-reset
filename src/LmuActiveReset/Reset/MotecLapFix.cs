// LMU Active Reset - (c) 2026 anonymous developer.
using System.Globalization;
using System.Text;

namespace LmuActiveReset.Reset;

/// <summary>
/// v0.16.4: fixes the laps of a MoTeC log (.ld) recorded in a session with restores. MoTeC i2 splits laps at the packets
/// of the log's "Beacon" channel; after a restore the logger writes them late (seconds into the next lap) or not at all,
/// so full laps show cut. This rewrites the Beacon channel of a copy of the file:
/// <list type="bullet">
/// <item>a lap beacon at every line crossing, at LMU's own lap start time - from the log's Lap Start Elapsed Time
/// channel, else the logger's own beacon, else the app's lap record (<see cref="LapRecord"/>), else estimated from the
/// Lap Number channel;</item>
/// <item>a lap beacon at every restore, so an attempt cut short by a restore is a lap of its own;</item>
/// <item>the logger's own split beacons that came on time.</item>
/// </list>
/// Beacon packet (four 16-bit samples): 0xE000, 0x8000 + counter, 0x4000 | milliseconds, id (100 lap, 56 split). i2
/// takes the beacon time as the latest moment at or before the packet's first sample with those milliseconds.
/// The original file is not changed.
/// </summary>
public static class MotecLapFix
{
    private sealed class Channel
    {
        public string Name = "";
        public int Head, DataPtr, Count, TypeA, Type, Freq;
        public short Shift, Mul, Scale, Dec;
    }

    public sealed record Lap(int Number, double Start, double Length, string Source, bool Full, int LmuLap = 0);

    public sealed record Result(string Output, List<Lap> Laps, int Restores, int Exact, int Estimated, int Splits, List<string> Notes);

    private const short PacketMark = unchecked((short)0xE000);
    private const int LapId = 100, SplitId = 56;

    public static Result Fix(string path)
    {
        byte[] f;
        try { f = File.ReadAllBytes(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new UserError("The file can't be read: " + e.Message); }
        if (f.Length < 0x800 || BitConverter.ToUInt32(f, 0) != 0x40) throw new UserError("This is not a MoTeC log (.ld) file.");

        var chans = Channels(f);
        Channel Need(string name) => chans.FirstOrDefault(c => c.Name == name)
            ?? throw new UserError($"This MoTeC log has no \"{name}\" channel, so its laps can't be fixed (it was written by a logger this fix doesn't know).");
        var etC = Need("Session Elapsed Time");
        var lapC = Need("Lap Number");
        var distC = Need("Lap Distance");
        var beaconC = Need("Beacon");
        if (beaconC.Type != 2 || beaconC.Freq <= 0 || lapC.Freq <= 0 || etC.Freq <= 0 || distC.Freq <= 0)
            throw new UserError("This MoTeC log's channels don't have the layout this fix knows.");
        var sec = chans.FirstOrDefault(c => c.Name == "Current Sector" && c.Freq > 0);
        var lseC = chans.FirstOrDefault(c => c.Name == "Lap Start Elapsed Time" && c.Freq > 0);

        // v0.18.1: loggers can record these channels at different rates (Lap Distance at 5 Hz, the lap channels at
        // 50 Hz), so all of them are taken onto the Lap Number's samples
        double hz = lapC.Freq;
        double[] lap = Values(f, lapC);
        double[] et = OnLap(Values(f, etC), etC.Freq, hz, hold: false);
        double[] dist = OnLap(Values(f, distC), distC.Freq, hz, hold: true);
        double[]? sector = sec != null ? OnLap(Values(f, sec), sec.Freq, hz, hold: true) : null;
        // LMU's own lap start time (session clock) - used when the logger wrote it to the millisecond (some write whole seconds)
        double[]? lse = lseC != null && (lseC.TypeA == 0x07 || Math.Abs((double)lseC.Mul / (lseC.Scale == 0 ? 1 : lseC.Scale) * Math.Pow(10, -lseC.Dec)) <= 0.001)
            ? OnLap(Values(f, lseC), lseC.Freq, hz, hold: true) : null;
        int n = Math.Min(et.Length, Math.Min(lap.Length, dist.Length));
        if (n < hz * 10) throw new UserError("This MoTeC log is too short.");
        short[] beacon = new short[beaconC.Count];
        Buffer.BlockCopy(f, beaconC.DataPtr, beacon, 0, beaconC.Count * 2);
        double bhz = beaconC.Freq;

        // the packets already in the file: (time, id, sample). i2 reads a packet as the second it sits in plus its
        // milliseconds; loggers put the packet after the moment, so for a moment late in a second it sits in the next
        // one. Each packet gives both readings (that second, and the second before); the use picks the one that fits.
        var own = new List<(double T, int Id, int Sample)>();
        for (int s = 0; s + 3 < beacon.Length; s++)
            if (beacon[s] == PacketMark && (beacon[s + 1] & 0x8000) != 0)
            {
                double t1 = Math.Floor(s / bhz + 1e-9) + (beacon[s + 2] & 0x3FF) / 1000.0;
                own.Add((t1, beacon[s + 3], s));
                own.Add((t1 - 1, beacon[s + 3], s));
                s += 3;
            }

        double trackLength = dist.Take(n).Where(double.IsFinite).DefaultIfEmpty(0).Max();
        if (trackLength < 500) throw new UserError("This MoTeC log has no usable lap distance.");

        // the lap record of this log's time (local wall time from the file header)
        var start = LogStart(f);
        var record = start is { } st
            ? LapRecord.Between(st.AddMinutes(-10), st.AddSeconds(n / hz).AddMinutes(10))
            : new List<LapRecord.Entry>();

        var events = new List<(double T, int Id, string Kind, string Source)>();
        int exact = 0, estimated = 0, restores = 0;
        var usedLate = new HashSet<int>();
        var diffs = new List<double>();   // logger beacon minus the lap record (ms), for the app log
        for (int i = 0; i + 1 < n; i++)
        {
            // a restore: the lap distance jumps (not the line) - or the clock stands still for a moment and the car moves
            double a = dist[i], b = dist[i + 1];
            bool wrap = a > trackLength - 300 && b < 300 && a - b > 1000;
            if (!wrap && Math.Abs(b - a) > 60)
            {
                // the restore itself is where the clock paused (a sample gap) just before the jump, if there is one
                int k = i;
                for (int j = i; j > Math.Max(0, i - (int)(hz * 0.3)); j--)
                    if (et[j + 1] - et[j] > 3.0 / hz) { k = j; break; }
                events.Add(((k + 1) / hz, LapId, "restore", ""));
                restores++;
            }
            if (lap[i + 1] > lap[i] && WrapNear(dist, i, n, trackLength, (int)hz))
            {
                double guess = (i + 1) / hz;   // the lap number changes on the first telemetry update after the line
                double? t = null; string source = "";
                // 0. v0.18.1: LMU's lap start time in the log's Lap Start Elapsed Time channel, mapped onto the log's time.
                // The logger's own beacons are 0-20 ms off it, so laps between them can be off by that much.
                if (lse is { Length: > 0 })
                {
                    double v = lse[Math.Min(lse.Length - 1, i + 1 + (int)(hz * 0.2))];
                    if (v >= et[i + 1] - 0.5 && v <= et[i + 1] + 0.02 && LogTime(et, i + 1, v, hz) is { } lt) { t = lt; source = "LMU lap start"; }
                }
                // 1. the logger's own beacon, if it came on time (its time is LMU's lap start)
                var o = t != null ? (double?)null : own.Where(p => p.Id == LapId && p.T <= guess + 0.01 && p.T >= guess - 0.3 && p.Sample / bhz - guess < 0.5 && guess - p.Sample / bhz < 1)
                           .OrderBy(p => Math.Abs(p.T - guess)).Select(p => (double?)p.T).FirstOrDefault();
                if (o != null) { t = o; source = "logger"; }
                // 2. the logger's beacon that came late: its milliseconds are still those of the crossing (taken in order)
                if (t == null)
                {
                    int gms = (int)Math.Round(guess * 1000) % 1000;
                    int Back((double T, int Id, int Sample) p) => (gms - (int)Math.Round(p.T * 1000) % 1000 + 1000) % 1000;
                    var late = own.Where(p => p.Id == LapId && !usedLate.Contains(p.Sample) && p.Sample / bhz > guess &&
                                              p.Sample / bhz <= guess + 30 && Back(p) <= 30)
                                  .OrderBy(p => p.Sample).ToList();
                    if (late.Count > 0)
                    {
                        usedLate.Add(late[0].Sample);
                        t = guess - Back(late[0]) / 1000.0;
                        source = "logger";
                    }
                }
                // 3. the app's lap record: LMU's lap start time in the session clock, mapped onto the log's time
                var rec = record.Where(r => r.StartET <= et[i + 1] + 0.02 && r.StartET >= et[i + 1] - 0.5)
                                .OrderBy(r => Math.Abs(r.StartET - et[i + 1])).FirstOrDefault();
                double? recT = rec != null ? LogTime(et, i + 1, rec.StartET, hz) : null;
                if (t != null && recT != null) diffs.Add((t.Value - recT.Value) * 1000);
                if (t == null && recT != null) { t = recT; source = "LMU lap time"; }
                if (t != null) exact++;
                else { t = guess - 0.012; source = "estimated (±0.02 s)"; estimated++; }
                events.Add((t.Value, LapId, "line", source));
            }
        }
        // the logger's split beacons that came on time (within 0.3 s after a sector change that is not a restore)
        int splits = 0;
        var splitSamples = new HashSet<int>();
        if (sector != null)
            foreach (var p in own.Where(p => p.Id == SplitId))
            {
                if (splitSamples.Contains(p.Sample) || Math.Abs(p.Sample / bhz - p.T) >= 1 || p.T < 0) continue;
                int i = (int)Math.Round(p.T * hz);
                bool real = false;
                for (int j = Math.Max(0, i - 2); j < Math.Min(n - 1, i + (int)(hz * 0.3)); j++)
                    if (sector[j + 1] == sector[j] + 1 && Math.Abs(dist[j + 1] - dist[j]) < 60) { real = true; break; }
                if (real && p.Sample / bhz - p.T < 0.5 && !events.Any(e => Math.Abs(e.T - p.T) < 0.9))
                { events.Add((p.T, SplitId, "split", "logger")); splits++; splitSamples.Add(p.Sample); }
            }
        events.Sort((x, y) => x.T.CompareTo(y.T));

        // rebuild the Beacon channel
        var nb = new short[beacon.Length];
        var placed = PlaceBeacons(nb, bhz, events);
        var outBytes = (byte[])f.Clone();
        Buffer.BlockCopy(nb, 0, outBytes, beaconC.DataPtr, nb.Length * 2);

        // v0.17.2: i2 ends the log where its fastest channel ends. A logger can drop samples of a fast channel (FFB
        // Output at 400 Hz), which then ends seconds early and cuts the last laps (a full lap showed as an "In Lap"
        // 0.7 s short). Channels that end before the lap channels are extended to their length with their last value
        // (the beacon with the id it holds); their samples before stay as the logger wrote them.
        var notes = new List<string>();
        double length = lapC.Count / (double)lapC.Freq;
        var extra = new List<byte>();
        foreach (var c in chans)
        {
            if (c.Freq <= 0 || c.Type <= 0 || c.Count <= 0) continue;
            int want = (int)Math.Ceiling(length * c.Freq - 1e-6);
            if (c.Count >= want) continue;
            int at = outBytes.Length + extra.Count;
            for (int k = 0; k < c.Count * c.Type; k++) extra.Add(outBytes[c.DataPtr + k]);
            for (int k = c.Count; k < want; k++)
                for (int b = 0; b < c.Type; b++) extra.Add(outBytes[c.DataPtr + (c.Count - 1) * c.Type + b]);   // (the beacon: its held id)
            BitConverter.TryWriteBytes(outBytes.AsSpan(c.Head + 8, 4), (uint)at);
            BitConverter.TryWriteBytes(outBytes.AsSpan(c.Head + 12, 4), (uint)want);
            double missing = (want - c.Count) / (double)c.Freq;
            if (want - c.Count > 1 && missing >= 0.5) notes.Add($"{c.Name} ended {missing:0.0} s before the rest of the log (the logger dropped samples), so MoTeC cut the laps after it. It was extended to the end; its data before is as the logger wrote it.");
        }
        if (extra.Count > 0) outBytes = [.. outBytes, .. extra];

        string dir = Path.GetDirectoryName(path) ?? ".";
        string output = Path.Combine(dir, Path.GetFileNameWithoutExtension(path) + " (laps fixed).ld");
        try
        {
            File.WriteAllBytes(output, outBytes);
            string ldx = Path.ChangeExtension(output, ".ldx");
            if (File.Exists(ldx)) File.Delete(ldx);   // i2 keeps the laps it worked out in the .ldx: let it work them out again
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new UserError("The fixed file can't be written: " + e.Message); }

        // the laps as i2 will show them
        var laps = new List<Lap>();
        var marks = placed.Where(p => p.Id == LapId).ToList();
        for (int i = 0; i + 1 < marks.Count; i++)
        {
            bool full = marks[i].Kind == "line" && marks[i + 1].Kind == "line";
            int at = Math.Clamp((int)Math.Ceiling(marks[i].T * hz) + 5, 0, n - 1);   // LMU's lap number just after the start
            laps.Add(new Lap(i + 1, marks[i].T, marks[i + 1].T - marks[i].T, full ? marks[i + 1].Source : "", full, (int)Math.Round(lap[at])));
        }
        AppInfo.Log($"MoTeC lap fix: {Path.GetFileName(path)} - {laps.Count(l => l.Full)} full laps, {restores} restores, " +
                    $"{exact} exact and {estimated} estimated line crossings, {splits} splits kept" +
                    (diffs.Count > 0 ? $"; logger vs lap record {diffs.Min():0.#}..{diffs.Max():0.#} ms over {diffs.Count}." : "."));
        foreach (var note in notes) AppInfo.Log("MoTeC lap fix: " + note);
        return new Result(output, laps, restores, exact, estimated, splits, notes);
    }

    /// <summary>
    /// v0.17.1: writes beacon packets (0xE000, 0x8000 + counter, 0x4000 | ms, id) for the events (times in log seconds),
    /// with the id held between packets (v0.19.1), into an empty beacon channel and returns where they landed (time, id, kind, source), in time order.
    /// i2 reads a packet's time as the whole second its packet sits in plus the milliseconds in it. So a packet goes in
    /// the same second as its moment - its first sample at or after the moment, or before it if that sample is already
    /// in the next second (a moment in the last 0.2 s of a second; loggers put the packet in the next second there,
    /// and i2 then shows the lap a second off). Line crossings are placed first, then restores and splits; a moment
    /// with no free room in its second is left out. The counters run in time order.
    /// </summary>
    internal static List<(double T, int Id, string Kind, string Source)> PlaceBeacons(
        short[] nb, double hz, IEnumerable<(double T, int Id, string Kind, string Source)> events)
    {
        int per = Math.Max(1, (int)Math.Round(hz));
        var used = new bool[nb.Length];
        var got = new List<(int S, double T, int Ms, int Id, string Kind, string Source)>();
        bool Free(int s)
        {
            if (s < 0 || s + 3 >= nb.Length) return false;
            for (int k = Math.Max(0, s - 1); k <= Math.Min(nb.Length - 1, s + 4); k++) if (used[k]) return false;
            return true;
        }
        foreach (var e in events.Where(e => e.T >= 0).OrderBy(e => e.Kind == "line" ? 0 : 1).ThenBy(e => e.T))
        {
            double tt = Math.Round(e.T, 3, MidpointRounding.AwayFromZero);
            double sec = Math.Floor(tt + 1e-9);
            int ms = (int)Math.Round((tt - sec) * 1000);
            if (ms >= 1000) { sec += 1; ms -= 1000; }
            int first = (int)sec * per;                              // the samples of that second: first .. first + per - 1
            int last = first + Math.Max(0, per - 3);                 // keep the milliseconds word (third sample) in it too
            int after = Math.Max(first, (int)Math.Ceiling(tt * hz - 1e-9));
            int at = -1;
            for (int s = after; s <= last && at < 0; s++) if (Free(s)) at = s;
            for (int s = Math.Min(after - 1, last); s >= first && at < 0; s--) if (Free(s)) at = s;
            if (at < 0) continue;
            for (int k = at; k < at + 4; k++) used[k] = true;
            got.Add((at, sec + ms / 1000.0, ms, e.Id, e.Kind, e.Source));
        }
        got.Sort((a, b) => a.S.CompareTo(b.S));
        int counter = 1;
        for (int i = 0; i < got.Count; i++)
        {
            var g = got[i];
            nb[g.S] = PacketMark;
            nb[g.S + 1] = unchecked((short)(0x8000 | (counter++ & 0x7FFF)));
            nb[g.S + 2] = (short)(0x4000 | g.Ms);
            nb[g.S + 3] = (short)g.Id;
            // v0.19.1: between packets the channel holds the id of the last one (100 after a lap packet, 56 after a
            // split), as MoTeC loggers write it; with zeros there i2 counts split packets as laps
            int end = i + 1 < got.Count ? got[i + 1].S : nb.Length;
            for (int k = g.S + 4; k < end; k++) nb[k] = (short)g.Id;
        }
        return got.Select(g => (g.T, g.Id, g.Kind, g.Source)).OrderBy(g => g.T).ToList();
    }

    private static bool WrapNear(double[] dist, int i, int n, double length, int window)
    {
        for (int j = Math.Max(0, i - window); j < Math.Min(n - 1, i + window); j++)
            if (dist[j] > length - 300 && dist[j + 1] < 300 && dist[j] - dist[j + 1] > 1000) return true;
        return false;
    }

    /// <summary>
    /// v0.18.1: a channel recorded at another rate, on the samples of a channel at <paramref name="hz"/>: held (steps such as
    /// a lap distance jump stay one step) or interpolated (the session clock).
    /// </summary>
    private static double[] OnLap(double[] v, double freq, double hz, bool hold)
    {
        if (freq == hz || v.Length == 0) return v;
        int m = (int)Math.Floor(v.Length * hz / freq + 1e-9);
        var r = new double[m];
        for (int i = 0; i < m; i++)
        {
            double x = i * freq / hz;
            int j = Math.Min(v.Length - 1, (int)Math.Floor(x + 1e-9));
            r[i] = hold || j + 1 >= v.Length ? v[j] : v[j] + (v[j + 1] - v[j]) * (x - j);
        }
        return r;
    }

    /// <summary>The log time of a session-clock moment, interpolated on the Session Elapsed Time channel near sample i.</summary>
    private static double? LogTime(double[] et, int i, double target, double hz)
    {
        int lo = Math.Max(0, i - (int)hz), hi = Math.Min(et.Length - 1, i + (int)hz);
        for (int j = lo; j < hi; j++)
            if (et[j] <= target && et[j + 1] > target)
                return (j + (target - et[j]) / (et[j + 1] - et[j])) / hz;
        return null;
    }

    private static DateTime? LogStart(byte[] f)
    {
        // header: date at 0x5E (16 bytes), time at 0x7E (16 bytes), e.g. "08/12/2026" and "17:58:08"
        string date = Ascii(f, 0x5E, 16), time = Ascii(f, 0x7E, 16);
        return DateTime.TryParseExact(date + " " + time, new[] { "dd/MM/yyyy HH:mm:ss", "dd/MM/yy HH:mm:ss" },
            CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;
    }

    private static string Ascii(byte[] f, int at, int len)
    {
        int end = at;
        while (end < at + len && end < f.Length && f[end] != 0) end++;
        return Encoding.ASCII.GetString(f, at, end - at).Trim();
    }

    private static List<Channel> Channels(byte[] f)
    {
        var list = new List<Channel>();
        int p = (int)BitConverter.ToUInt32(f, 8);
        var seen = new HashSet<int>();
        while (p > 0 && p + 124 <= f.Length && seen.Add(p) && list.Count < 4096)
        {
            var c = new Channel
            {
                Head = p, DataPtr = (int)BitConverter.ToUInt32(f, p + 8), Count = (int)BitConverter.ToUInt32(f, p + 12),
                TypeA = BitConverter.ToUInt16(f, p + 18), Type = BitConverter.ToUInt16(f, p + 20), Freq = BitConverter.ToUInt16(f, p + 22),
                Shift = BitConverter.ToInt16(f, p + 24), Mul = BitConverter.ToInt16(f, p + 26),
                Scale = BitConverter.ToInt16(f, p + 28), Dec = BitConverter.ToInt16(f, p + 30),
                Name = Ascii(f, p + 32, 32),
            };
            if (c.DataPtr < 0 || c.Count < 0 || (long)c.DataPtr + (long)c.Count * Math.Max(1, c.Type) > f.Length)
                throw new UserError("This MoTeC log is damaged or incomplete.");
            list.Add(c);
            p = (int)BitConverter.ToUInt32(f, p + 4);
        }
        return list;
    }

    private static double[] Values(byte[] f, Channel c)
    {
        var v = new double[c.Count];
        bool real = c.TypeA == 0x07;
        double scale = c.Scale == 0 ? 1 : c.Scale, pow = Math.Pow(10, -c.Dec);
        for (int i = 0; i < c.Count; i++)
        {
            int at = c.DataPtr + i * c.Type;
            double raw = c.Type switch
            {
                1 => (sbyte)f[at],
                2 => real ? (double)BitConverter.ToHalf(f, at) : BitConverter.ToInt16(f, at),
                4 => real ? BitConverter.ToSingle(f, at) : BitConverter.ToInt32(f, at),
                8 => real ? BitConverter.ToDouble(f, at) : BitConverter.ToInt64(f, at),
                _ => double.NaN,
            };
            // v0.17.0: the multiplier scales the raw value only, the shift is added after it (loggers write channels such
            // as Lap Distance and Session Elapsed Time as 32-bit values with mul 2 or 5; scaling the shift too put them
            // tens of thousands off, so no line crossing was found)
            v[i] = real ? raw : raw / scale * pow * c.Mul + c.Shift;
        }
        return v;
    }
}
