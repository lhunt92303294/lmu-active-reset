// LMU Active Reset - (c) 2026 anonymous developer.
using System.Diagnostics;
using System.Runtime.InteropServices;
using LmuActiveReset.Reset;

namespace LmuActiveReset.Logger;

/// <summary>A finished log.</summary>
public sealed record LoggedRun(string Path, DateTime Start, string Track, string Vehicle, string Session, double Duration,
    int Laps, string? Fastest, long Bytes, int Channels);

/// <summary>
/// One run (from getting in the car until leaving it): takes the frames, keeps every channel at its own rate in a temp
/// file and builds the MoTeC log at the end.
/// <para>Time in the log is LMU's session clock: every frame moves the log on by the session time since the frame before.
/// Frames LMU did not put in the shared memory (a restore of the car leaves out about half a second) are filled with the
/// frame before, so laps across a restore keep LMU's length (v0.19.1). Only a jump back or a jump of more than 30 s is one
/// frame step. Lap beacons are placed at LMU's own lap start time and split beacons at LMU's sector times, both mapped
/// onto the log's time: the laps are LMU's laps, as in the team's previous logger, without its second-late splits.</para>
/// </summary>
internal sealed class LogRun : IDisposable
{
    private const int BlockLen = 4096;
    private const double Nominal = 0.01;          // one frame step where the clock jumped (LMU sends 100 frames a second)
    private const double MaxGap = 30;             // a longer jump of the session clock is not filled

    /// <summary>Channels worked out over a second: sample n holds the value at the end of second n (as the team's logs do).</summary>
    private static bool EndOfSecond(LogChannel c) => c.Name is "Realtime Loss" or "Max Straight Speed" or "Min Corner Speed";

    private sealed class Out
    {
        public required LogChannel C;
        public required int Rate;
        public required int Precision;            // 1 Normal (16-bit), 2 Precise (32-bit float), 3 High range (32-bit, scaled)
        public long Next;                          // next slot (sample index)
        public readonly float[] Buf = new float[BlockLen];   // values less the block's base (keeps full precision in 32 bits)
        public double BufBase;
        public int BufN;
        public readonly List<(long Pos, double Base)> Blocks = new();
        public long Count;
        public double Min = double.PositiveInfinity, Max = double.NegativeInfinity;
        public double Value;                       // the value of the latest frame
        public bool Late;                          // EndOfSecond channel
    }

    private readonly LoggerSettings _s;
    private readonly FileStream _tmp;
    private readonly string _tmpPath;
    private readonly List<Out> _outs = new();
    private readonly Out? _ffb;
    private readonly Frame _prev = new();
    private bool _hasPrev;
    private double _L;                             // log time of the latest frame
    private double _prevL;
    private readonly List<(double L, float V)> _ffbPending = new();
    private float _ffbLast;

    // the session clock -> log time of the latest frames (lap and sector times come a little after the moment)
    private readonly (double ET, double L)[] _ring = new (double, double)[1500];
    private int _ringN, _ringAt;

    private readonly List<(double T, int Id, string Kind, string Source)> _events = new();
    private int? _pendingLapFrame;                // the lap number went up: waiting for LMU's new lap start time
    private double _pendingLapL;
    private int _pendingAge;
    private long _teleportFrame = -10;            // the latest frame the car was moved further than its speed allows

    // speeds for Max Straight / Min Corner Speed: the last top speed and the last lowest speed (3 km/h apart)
    private double _runMax, _runMin = double.MaxValue, _maxStraight, _minCorner;
    private bool _speedFalling;
    // realtime loss: the session time of the current second that came without frames
    private double _lossAcc;
    private long _lossSecond;

    // what happened in the run (for the "keep a log when" setting)
    public bool Moved, LeftPits;
    public int Crossings, Restores;
    public int MaxMotorState;
    public long Frames;

    public readonly DateTime StartUtc = DateTime.UtcNow;
    public string Track = "", Vehicle = "", VehicleClass = "", Driver = "", SessionName = "";
    public double TrackLength;                     // LMU's lap length (m)
    public int Session = -1;
    public double Duration => _L;

    public LogRun(LoggerSettings s)
    {
        _s = s;
        foreach (var c in LogChannels.All)
        {
            int p = s.Precision(c.Group);
            int rate = s.RateOf(c);                       // v0.20.0: a channel can have its own rate, or be off
            if (p <= 0 || rate <= 0) continue;
            var o = new Out { C = c, Rate = rate, Precision = p, Late = EndOfSecond(c) };
            if (c.Kind == ChannelKind.Ffb) _ffb = o;
            if (c.Kind != ChannelKind.Beacon) _outs.Add(o);
        }
        Directory.CreateDirectory(TempDir);
        _tmpPath = Path.Combine(TempDir, $"run-{DateTime.Now:yyyyMMdd-HHmmss}-{Environment.ProcessId}.tmp");
        _tmp = new FileStream(_tmpPath, FileMode.Create, FileAccess.ReadWrite, FileShare.None, 1 << 16, FileOptions.DeleteOnClose);
    }

    public static string TempDir => Path.Combine(Path.GetTempPath(), "LMU Active Reset", "logger");

    public void Dispose() => _tmp.Dispose();

    // ------------------------------------------------------------------------------------------------ frames

    /// <summary>A new telemetry frame, with the force feedback values read since the frame before (Stopwatch time, value).</summary>
    public void Add(Frame f, List<(long Ticks, float V)> ffb)
    {
        double et = f.ET;
        if (!_hasPrev)
        {
            Track = f.Track; Vehicle = f.Vehicle; VehicleClass = f.VehicleClass;
            Driver = f.Driver.Length > 0 ? f.Driver : f.PlayerName;
            Session = f.Session; SessionName = SessionShort(f.Session);
            // v0.19.2: the log's time is the session time less a whole number of milliseconds, so a lap beacon's
            // milliseconds are those of LMU's lap start time and MoTeC's lap times are LMU's, rounded as LMU rounds them
            _L = et - Math.Floor(et * 1000 + 1e-6) / 1000;
        }
        else
        {
            double d = et - _prev.ET;
            bool jump = !(d > 0) || d > MaxGap;
            if (!jump) _L += d;
            else
            {
                double l = _L + Nominal;                             // one frame step, keeping the whole-millisecond offset
                _L = et - Math.Floor((et - l) * 1000 + 1e-6) / 1000;
            }
            // the car put somewhere else (a restore, back to the garage): moved much further than its speed allows
            double dx = f.PosX - _prev.PosX, dy = f.PosY - _prev.PosY, dz = f.PosZ - _prev.PosZ;
            double moved = Math.Sqrt(dx * dx + dy * dy + dz * dz);
            double allowed = Math.Max(f.Speed, _prev.Speed) * Math.Max(Nominal, Math.Min(d, MaxGap)) * 2 + 8;
            if (moved > allowed || d < -0.5) { _teleportFrame = Frames; Restores++; }
        }
        Frames++;
        Worked(f);

        // the channels: every slot before this frame carries the frame before (step hold)
        if (_hasPrev)
            foreach (var o in _outs)
            {
                if (o == _ffb) continue;
                // (a channel of a second: its sample n once the frames of second n are all in, i.e. a frame at or after n + 1)
                if (o.Late) Emit(o, _L - 1.0 / o.Rate, inclusive: true, eps: 1e-6);
                else Emit(o, _L, inclusive: false);
            }
        if (_ffb != null) AddFfb(f, ffb);

        foreach (var o in _outs)
        {
            if (o == _ffb || o.C.Read == null) continue;
            double v = o.C.Read(f);
            o.Value = double.IsFinite(v) ? v : 0;
        }

        // the lap: LMU's new lap start time (telemetry) once the lap number went up
        if (_hasPrev)
        {
            // (not when the car was put somewhere else in the same moment: back to the garage also counts a lap in LMU)
            if (f.LapNumber > _prev.LapNumber && _pendingLapFrame == null && Frames - _teleportFrame > 2)
            { _pendingLapFrame = f.LapNumber; _pendingLapL = _L; _pendingAge = 0; }
            if (_pendingLapFrame != null)
            {
                double lse = f.LapStartET;
                if (lse > _prev.LapStartET + 0.5 || (lse > et - 1 && lse <= et + 0.01 && lse > _prev.LapStartET))
                {
                    double? t = MapET(lse);
                    Line(t ?? _pendingLapL - 0.005, t != null ? "LMU lap start" : "estimated");
                    _pendingLapFrame = null;
                }
                else if (++_pendingAge > 50) { Line(_pendingLapL - 0.005, "estimated"); _pendingLapFrame = null; }
            }
            // splits: LMU's sector times, once they are in the scoring
            if (f.HasVeh && _prev.HasVeh)
            {
                // (only a sector just done: a restore can bring back older times)
                double t1 = f.VehLapStartET + f.CurSector1, t2 = f.VehLapStartET + f.CurSector2;
                if (f.CurSector1 > 0 && !(_prev.CurSector1 > 0) && t1 > et - 2 && MapET(t1) is { } s1) _events.Add((s1, SplitId, "split", "LMU sector time"));
                if (f.CurSector2 > 0 && !(_prev.CurSector2 > 0) && t2 > et - 2 && MapET(t2) is { } s2) _events.Add((s2, SplitId, "split", "LMU sector time"));
            }
        }

        _ring[_ringAt] = (et, _L);
        _ringAt = (_ringAt + 1) % _ring.Length;
        _ringN = Math.Min(_ringN + 1, _ring.Length);

        if (f.S(88) > TrackLength && f.S(88) < 100_000) TrackLength = f.S(88);
        if (f.Speed > 3) Moved = true;
        if (f.HasVeh && !f.InPits) LeftPits = true;
        MaxMotorState = Math.Max(MaxMotorState, f.MotorState);
        _prev.CopyFrom(f);
        _prevL = _L;
        _hasPrev = true;
    }

    private void Line(double t, string source)
    {
        _events.Add((t, LapId, "line", source));
        Crossings++;
    }

    /// <summary>Values worked out from more than one frame: realtime loss, straight and corner speeds, terrain index.</summary>
    private void Worked(Frame f)
    {
        // realtime loss: the session time of this second of the log that came without frames
        double gap = _hasPrev ? f.ET - _prev.ET : 0;
        long sec = (long)Math.Floor(_L + 1e-6);
        if (sec != _lossSecond) { _lossSecond = sec; _lossAcc = 0; }
        if (gap > 0.015 && gap <= MaxGap) _lossAcc += gap - Nominal;
        f.RealtimeLoss = Math.Round(_lossAcc, 2);

        // the last top speed (before the speed fell 3 km/h) and the last lowest speed (before it rose 3 km/h)
        double kmh = f.Speed * 3.6;
        if (!_speedFalling)
        {
            if (kmh > _runMax) _runMax = kmh;
            else if (_runMax - kmh > 3) { _maxStraight = _runMax; _speedFalling = true; _runMin = kmh; }
        }
        else
        {
            if (kmh < _runMin) _runMin = kmh;
            else if (kmh - _runMin > 3) { _minCorner = _runMin; _speedFalling = false; _runMax = kmh; }
        }
        f.MaxStraight = _maxStraight;
        f.MinCorner = _minCorner;
    }

    /// <summary>The log time of a session-clock moment of the last frames (null when it is not among them).</summary>
    private double? MapET(double et)
    {
        if (_ringN == 0) return null;
        int newest = (_ringAt - 1 + _ring.Length) % _ring.Length;
        if (et >= _ring[newest].ET) return et - _ring[newest].ET < 0.1 ? _ring[newest].L + (et - _ring[newest].ET) : null;
        for (int k = 1; k < _ringN; k++)
        {
            var b = _ring[(newest - k + 1 + _ring.Length) % _ring.Length];
            var a = _ring[(newest - k + _ring.Length) % _ring.Length];
            if (a.ET <= et && et <= b.ET)
            {
                double span = b.ET - a.ET;
                if (span <= 0) return b.L;
                if (span > MaxGap) return b.L - Nominal;   // inside a long clock jump: the jump is one frame step in the log
                return a.L + (et - a.ET) / span * (b.L - a.L);
            }
        }
        return null;
    }

    private void Emit(Out o, double until, bool inclusive, double eps = 1e-9)
    {
        while (true)
        {
            double t = o.Next / (double)o.Rate;
            if (inclusive ? t > until + eps : t >= until - eps) break;
            Append(o, o.Value);
        }
    }

    private void AddFfb(Frame f, List<(long Ticks, float V)> samples)
    {
        var o = _ffb!;
        if (!_hasPrev) { _ffbLast = f.Ffb; o.Value = f.Ffb * 100; return; }
        long t0 = _prev.Ticks, t1 = f.Ticks;
        foreach (var (ticks, v) in samples)
        {
            double frac = t1 > t0 ? Math.Clamp((ticks - t0) / (double)(t1 - t0), 0, 1) : 1;
            _ffbPending.Add((_prevL + frac * (_L - _prevL), v));
        }
        _ffbPending.Add((_L, f.Ffb));
        int i = 0;
        while (true)
        {
            double t = o.Next / (double)o.Rate;
            if (t >= _L - 1e-9) break;
            while (i < _ffbPending.Count && _ffbPending[i].L <= t + 1e-9) _ffbLast = _ffbPending[i++].V;
            Append(o, _ffbLast * 100);
        }
        while (i < _ffbPending.Count && _ffbPending[i].L < _L - 1e-9) _ffbLast = _ffbPending[i++].V;
        _ffbPending.RemoveRange(0, i);
    }

    /// <summary>
    /// v0.19.2: a value is kept as its difference to the first value of its block (4096 samples), so values far from 0
    /// keep their precision in 32 bits (GPS Longitude around -135 lost everything below 1.7 m as a plain float, which drew
    /// the track as steps).
    /// </summary>
    private void Append(Out o, double v)
    {
        if (o.BufN == 0) o.BufBase = v;
        o.Buf[o.BufN++] = (float)(v - o.BufBase);
        o.Count++;
        o.Next++;
        if (v < o.Min) o.Min = v;
        if (v > o.Max) o.Max = v;
        if (o.BufN == BlockLen)
        {
            o.Blocks.Add((_tmp.Position, o.BufBase));
            _tmp.Write(MemoryMarshal.AsBytes(o.Buf.AsSpan(0, BlockLen)));
            o.BufN = 0;
        }
    }

    private IEnumerable<ReadOnlyMemory<double>> Read(Out o)
    {
        var block = new float[BlockLen];
        var values = new double[BlockLen];
        foreach (var (pos, bas) in o.Blocks)
        {
            _tmp.Position = pos;
            _tmp.ReadExactly(MemoryMarshal.AsBytes(block.AsSpan()));
            for (int i = 0; i < BlockLen; i++) values[i] = bas + block[i];
            yield return values;
        }
        for (int i = 0; i < o.BufN; i++) values[i] = o.BufBase + o.Buf[i];
        if (o.BufN > 0) yield return values.AsMemory(0, o.BufN);
    }

    // ------------------------------------------------------------------------------------------------ the log

    /// <summary>Whether the run is worth a log under the "keep a log when" setting (and long enough to be one).</summary>
    public bool Keep(out string why)
    {
        why = "";
        if (Frames < 200 || _L < 2) { why = "the run was shorter than two seconds"; return false; }
        switch (_s.CaptureMode)
        {
            case 1 when !Moved: why = "the car did not move"; return false;
            case 2 when !LeftPits: why = "the car did not leave the pits"; return false;
            case 3 when Crossings < 1: why = "no timed lap was started"; return false;
            case 4 when Crossings < 2: why = "no timed lap was completed"; return false;
        }
        return true;
    }

    public LoggedRun Build(string folder)
    {
        if (_ffb != null) _ffb.Value = (_ffbPending.Count > 0 ? _ffbPending[^1].V : _ffbLast) * 100;
        foreach (var o in _outs) Emit(o, _L, inclusive: true);    // the last frame's values to the end of the log

        // the beacon: 5 samples a second, packets placed in the seconds i2 reads them in
        int beaconHz = 5;
        int nBeacon = (int)Math.Ceiling(_L * beaconHz - 1e-9) + 1;
        var nb = new short[Math.Max(4, nBeacon)];
        var placed = MotecLapFix.PlaceBeacons(nb, beaconHz, ShiftForWholeMs(_events));

        var chans = new List<LdChannel>();
        foreach (var c in LogChannels.All)
        {
            if (LogChannels.IsHybrid(c) && MaxMotorState == 0) continue;   // a car without a hybrid motor
            if (c.Kind == ChannelKind.Beacon)
            {
                chans.Add(new LdChannel { Name = c.Name, Short = c.Short, Unit = c.Unit, Id = c.Id, Freq = beaconHz, Count = nb.Length, Storage = Storage.Beacon, Raw = nb });
                continue;
            }
            var o = _outs.FirstOrDefault(x => x.C == c);
            if (o == null || o.Count == 0) continue;
            var ld = new LdChannel
            {
                Name = c.Name, Short = c.Short, Unit = c.Unit, Id = c.Id, Freq = o.Rate, Count = (int)o.Count,
                Min = o.Min, Max = o.Max,
                Storage = c.Kind == ChannelKind.Int ? Storage.Int16 : o.Precision switch { 1 => Storage.Int16, 2 => Storage.Float32, _ => Storage.Int32 },
                Samples = () => Read(o),
            };
            if (c.Kind == ChannelKind.Int && (o.Max > 32000 || o.Min < -32000)) ld.Storage = Storage.Int32;
            // the session clock channels keep their milliseconds at any precision (the lap fix and lap analysis need them)
            if (ld.Storage != Storage.Int32 && c.Name.EndsWith("Elapsed Time", StringComparison.Ordinal)) ld.Storage = Storage.Int32;
            // a 32-bit float far from 0 with little variation (GPS Longitude around -135) loses its detail: scaled 32-bit instead
            double maxAbs = Math.Max(Math.Abs(o.Min), Math.Abs(o.Max));
            if (ld.Storage == Storage.Float32 && maxAbs * 1.2e-7 > (o.Max - o.Min) / 50_000) ld.Storage = Storage.Int32;
            ld.ChooseScale();
            if (c.Kind == ChannelKind.Int) { ld.Dec = 0; ld.Mul = 1; ld.Shift = 0; }
            if (c.Name == "Lap Number") { ld.Storage = Storage.Int16; ld.Shift = 32760; }   // as the team's logs store it
            chans.Add(ld);
        }

        // laps for the summary: between two line crossings with no restore in between
        var marks = placed.Where(p => p.Id == LapId).ToList();
        double? fastest = null;
        int fastestLap = 0;
        for (int i = 0; i + 1 < marks.Count; i++)
        {
            if (marks[i].Kind != "line" || marks[i + 1].Kind != "line") continue;
            double len = marks[i + 1].T - marks[i].T;
            if (len > 5 && (fastest == null || len < fastest)) { fastest = len; fastestLap = i + 2; }
        }

        DateTime start = _s.LocalTime ? StartUtc.ToLocalTime() : StartUtc;
        string name = FileName(start);
        string dir = folder;
        if (_s.ClassSubfolder && VehicleClass.Length > 0) dir = Path.Combine(dir, Safe(VehicleClass));
        if (_s.TrackSubfolder && Track.Length > 0) dir = Path.Combine(dir, Safe(Track));
        Directory.CreateDirectory(dir);
        string path = Path.Combine(dir, name + ".ld");
        for (int k = 2; File.Exists(path); k++) path = Path.Combine(dir, $"{name} ({k}).ld");

        var details = new LdDetails(start, Driver, Vehicle, VehicleClass, Track, "LMU", SessionLong(Session), TrackLength);
        long bytes = LdWriter.Write(path, details, chans);
        LdWriter.WriteLdx(Path.ChangeExtension(path, ".ldx"), marks.Count + 1, fastest, fastestLap);
        return new LoggedRun(path, start, Track, Vehicle, SessionName, _L, marks.Count(m => m.Kind == "line"),
            fastest is { } f ? LdWriter.FormatLap(f) : null, bytes, chans.Count);
    }

    /// <summary>
    /// v0.19.2: a beacon holds whole milliseconds, so each lap time in MoTeC is the difference of two rounded times and
    /// can be 1 ms off LMU's lap time. All beacons are moved by the same fraction of a millisecond (less than 1 ms) that
    /// makes the most lap times equal to LMU's, rounded to the millisecond.
    /// </summary>
    private static List<(double T, int Id, string Kind, string Source)> ShiftForWholeMs(List<(double T, int Id, string Kind, string Source)> events)
    {
        var lines = events.Where(e => e.Kind == "line").Select(e => e.T).OrderBy(t => t).ToList();
        static long Ms(double x) => (long)Math.Round(x * 1000, MidpointRounding.AwayFromZero);
        double best = 0; int bestHits = -1;
        for (int k = 0; k < 100; k++)
        {
            double d = k / 100_000.0;
            int hits = 0;
            for (int i = 0; i + 1 < lines.Count; i++)
                if (Ms(lines[i + 1] + d) - Ms(lines[i] + d) == Ms(lines[i + 1] - lines[i])) hits++;
            if (hits > bestHits) { bestHits = hits; best = d; }
        }
        return events.Select(e => (e.T + best, e.Id, e.Kind, e.Source)).ToList();
    }

    private string FileName(DateTime start)
    {
        string f = string.IsNullOrWhiteSpace(_s.FileNameFormat) ? LoggerSettings.DefaultFormat : _s.FileNameFormat;
        f = f.Replace("<date>", start.ToString("yyyy-MM-dd"), StringComparison.OrdinalIgnoreCase)
             .Replace("<time>", start.ToString("HH-mm-ss"), StringComparison.OrdinalIgnoreCase)
             .Replace("<track>", Track, StringComparison.OrdinalIgnoreCase)
             .Replace("<session>", SessionName, StringComparison.OrdinalIgnoreCase)
             .Replace("<vehicle>", Vehicle, StringComparison.OrdinalIgnoreCase)
             .Replace("<driver>", Driver, StringComparison.OrdinalIgnoreCase);
        f = Safe(f);
        return f.Length > 0 ? f : start.ToString("yyyy-MM-dd - HH-mm-ss");
    }

    private static string Safe(string s)
    {
        var bad = Path.GetInvalidFileNameChars();
        return new string(s.Select(ch => bad.Contains(ch) ? '_' : ch).ToArray()).Trim().TrimEnd('.');
    }

    public static string SessionShort(int s) => s switch
    {
        0 => "TD",
        >= 1 and <= 4 => "P" + s,
        >= 5 and <= 8 => "Q" + (s - 4),
        9 => "WU",
        >= 10 and <= 13 => "R" + (s - 9),
        _ => "S" + s,
    };

    private static string SessionLong(int s) => s switch
    {
        0 => "Test Day",
        >= 1 and <= 4 => "Practice " + s,
        >= 5 and <= 8 => "Qualifying " + (s - 4),
        9 => "Warm-up",
        >= 10 and <= 13 => "Race " + (s - 9),
        _ => "Session " + s,
    };

    private const int LapId = 100, SplitId = 56;
}
