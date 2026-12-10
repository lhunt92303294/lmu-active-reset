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
<<<<<<< HEAD
/// <para>Time in the log: every frame moves the log on by the session time since the frame before, so the channels stay
/// in step with LMU's clock. A jump of the clock (a pause, a restore, a reset of the car) is one frame step in the log
/// instead, so the log has no holes. Lap beacons are placed at LMU's own lap start time (mapped onto the log's time),
/// split beacons at LMU's sector times, and a lap beacon at every restore of the car, so a lap cut short by a restore is
/// a lap of its own.</para>
=======
/// <para>Time in the log is LMU's session clock: every frame moves the log on by the session time since the frame before.
/// Frames LMU did not put in the shared memory (a restore of the car leaves out about half a second) are filled with the
/// frame before, so laps across a restore keep LMU's length (v0.19.1). Only a jump back or a jump of more than 30 s is one
/// frame step. Lap beacons are placed at LMU's own lap start time and split beacons at LMU's sector times, both mapped
/// onto the log's time: the laps are LMU's laps, as in the team's previous logger, without its second-late splits.</para>
>>>>>>> main
/// </summary>
internal sealed class LogRun : IDisposable
{
    private const int BlockLen = 4096;
    private const double Nominal = 0.01;          // one frame step where the clock jumped (LMU sends 100 frames a second)
<<<<<<< HEAD
=======
    private const double MaxGap = 30;             // a longer jump of the session clock is not filled

    /// <summary>Channels worked out over a second: sample n holds the value at the end of second n (as the team's logs do).</summary>
    private static bool EndOfSecond(LogChannel c) => c.Name is "Realtime Loss" or "Max Straight Speed" or "Min Corner Speed";
>>>>>>> main

    private sealed class Out
    {
        public required LogChannel C;
        public required int Rate;
        public required int Precision;            // 1 Normal (16-bit), 2 Precise (32-bit float), 3 High range (32-bit, scaled)
        public long Next;                          // next slot (sample index)
        public readonly float[] Buf = new float[BlockLen];
        public int BufN;
        public readonly List<long> Blocks = new();
        public long Count;
        public double Min = double.PositiveInfinity, Max = double.NegativeInfinity;
        public float Value;                        // the value of the latest frame
<<<<<<< HEAD
=======
        public bool Late;                          // EndOfSecond channel
>>>>>>> main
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
<<<<<<< HEAD
    private double _lastRestoreL = -10;

    // speeds for Max Straight / Min Corner Speed
    private double _runMax, _runMin = double.MaxValue, _maxStraight, _minCorner;
    // realtime loss per second
    private double _lossShown, _lossET;
    private long _lossSecond, _lossTicks;
    private readonly Dictionary<string, int> _terrain = new(StringComparer.Ordinal);

    // what happened in the run (for the "keep a log when" setting)
    public bool Moved, LeftPits;
    public int Crossings;
=======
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
>>>>>>> main
    public int MaxMotorState;
    public long Frames;

    public readonly DateTime StartUtc = DateTime.UtcNow;
    public string Track = "", Vehicle = "", VehicleClass = "", Driver = "", SessionName = "";
    public int Session = -1;
    public double Duration => _L;

    public LogRun(LoggerSettings s)
    {
        _s = s;
        foreach (var c in LogChannels.All)
        {
            int p = s.Precision(c.Group);
            if (p <= 0) continue;
<<<<<<< HEAD
            var o = new Out { C = c, Rate = c.Rate(s.DataRate), Precision = p };
=======
            var o = new Out { C = c, Rate = c.Rate(s.DataRate), Precision = p, Late = EndOfSecond(c) };
>>>>>>> main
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
            _L = 0;
        }
        else
        {
            double d = et - _prev.ET;
<<<<<<< HEAD
            bool jump = !(d > 0) || d > 0.25;
            _L += jump ? Nominal : d;
            // a restore: the car moved much further than its speed allows (or the clock went back)
            double dx = f.PosX - _prev.PosX, dy = f.PosY - _prev.PosY, dz = f.PosZ - _prev.PosZ;
            double moved = Math.Sqrt(dx * dx + dy * dy + dz * dz);
            double allowed = Math.Max(f.Speed, _prev.Speed) * Math.Max(Nominal, Math.Min(d, 0.25)) * 2 + 8;
            if ((moved > allowed || d < -0.5) && _L - _lastRestoreL > 1)
            {
                _events.Add((_L, LapId, "restore", ""));
                _lastRestoreL = _L;
            }
=======
            bool jump = !(d > 0) || d > MaxGap;
            _L += jump ? Nominal : d;
            // the car put somewhere else (a restore, back to the garage): moved much further than its speed allows
            double dx = f.PosX - _prev.PosX, dy = f.PosY - _prev.PosY, dz = f.PosZ - _prev.PosZ;
            double moved = Math.Sqrt(dx * dx + dy * dy + dz * dz);
            double allowed = Math.Max(f.Speed, _prev.Speed) * Math.Max(Nominal, Math.Min(d, MaxGap)) * 2 + 8;
            if (moved > allowed || d < -0.5) { _teleportFrame = Frames; Restores++; }
>>>>>>> main
        }
        Frames++;
        Worked(f);

        // the channels: every slot before this frame carries the frame before (step hold)
        if (_hasPrev)
            foreach (var o in _outs)
            {
                if (o == _ffb) continue;
<<<<<<< HEAD
                Emit(o, _L, inclusive: false);
=======
                Emit(o, o.Late ? _L - 1.0 / o.Rate : _L, inclusive: false);
>>>>>>> main
            }
        if (_ffb != null) AddFfb(f, ffb);

        foreach (var o in _outs)
        {
            if (o == _ffb || o.C.Read == null) continue;
            double v = o.C.Read(f);
            o.Value = double.IsFinite(v) ? (float)v : 0;
        }

        // the lap: LMU's new lap start time (telemetry) once the lap number went up
        if (_hasPrev)
        {
<<<<<<< HEAD
            if (f.LapNumber > _prev.LapNumber && _pendingLapFrame == null) { _pendingLapFrame = f.LapNumber; _pendingLapL = _L; _pendingAge = 0; }
=======
            // (not when the car was put somewhere else in the same moment: back to the garage also counts a lap in LMU)
            if (f.LapNumber > _prev.LapNumber && _pendingLapFrame == null && Frames - _teleportFrame > 2)
            { _pendingLapFrame = f.LapNumber; _pendingLapL = _L; _pendingAge = 0; }
>>>>>>> main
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
<<<<<<< HEAD
        // realtime loss: how much less session time than real time went by in the last second of the log
        long sec = (long)Math.Floor(_L);
        if (!_hasPrev) { _lossSecond = sec; _lossTicks = f.Ticks; _lossET = f.ET; }
        else if (sec != _lossSecond)
        {
            double wall = (f.Ticks - _lossTicks) / (double)Stopwatch.Frequency, game = f.ET - _lossET;
            _lossShown = game >= 0 ? Math.Round(Math.Max(0, wall - game), 2) : 0;
            _lossSecond = sec; _lossTicks = f.Ticks; _lossET = f.ET;
        }
        f.RealtimeLoss = _lossShown;

        double kmh = f.Speed * 3.6;
        if (kmh > _runMax) _runMax = kmh;
        if (kmh < _runMin) _runMin = kmh;
        if (_runMax - kmh > 5 && _runMax > 0) { _maxStraight = _runMax; _runMax = 0; _runMin = kmh; }
        if (kmh - _runMin > 5 && _runMin < double.MaxValue) { _minCorner = _runMin; _runMin = double.MaxValue; _runMax = kmh; }
        f.MaxStraight = _maxStraight;
        f.MinCorner = _minCorner;

        for (int w = 0; w < 4; w++)
        {
            string name = f.TerrainName(w);
            if (!_terrain.TryGetValue(name, out int idx)) _terrain[name] = idx = _terrain.Count;
            f.TerrainIdx[w] = idx;
        }
=======
        // realtime loss: the session time of this second of the log that came without frames
        double gap = _hasPrev ? f.ET - _prev.ET : 0;
        long sec = (long)Math.Floor(_L + 1e-9);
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
>>>>>>> main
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
<<<<<<< HEAD
                if (span > 0.25) return b.L - Nominal;   // inside a clock jump: the jump is one frame step in the log
=======
                if (span > MaxGap) return b.L - Nominal;   // inside a long clock jump: the jump is one frame step in the log
>>>>>>> main
                return a.L + (et - a.ET) / span * (b.L - a.L);
            }
        }
        return null;
    }

    private void Emit(Out o, double until, bool inclusive)
    {
        while (true)
        {
            double t = o.Next / (double)o.Rate;
            if (inclusive ? t > until + 1e-9 : t >= until - 1e-9) break;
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

    private void Append(Out o, float v)
    {
        o.Buf[o.BufN++] = v;
        o.Count++;
        o.Next++;
        if (v < o.Min) o.Min = v;
        if (v > o.Max) o.Max = v;
        if (o.BufN == BlockLen)
        {
            o.Blocks.Add(_tmp.Position);
            _tmp.Write(MemoryMarshal.AsBytes(o.Buf.AsSpan(0, BlockLen)));
            o.BufN = 0;
        }
    }

    private IEnumerable<ReadOnlyMemory<float>> Read(Out o)
    {
        var block = new float[BlockLen];
        foreach (long pos in o.Blocks)
        {
            _tmp.Position = pos;
            _tmp.ReadExactly(MemoryMarshal.AsBytes(block.AsSpan()));
            yield return block;
        }
        if (o.BufN > 0) yield return o.Buf.AsMemory(0, o.BufN);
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
        var placed = MotecLapFix.PlaceBeacons(nb, beaconHz, _events);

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
            if (ld.Storage == Storage.Int16 && c.Name.EndsWith("Elapsed Time", StringComparison.Ordinal)) ld.Storage = Storage.Int32;
            ld.ChooseScale();
            if (c.Kind == ChannelKind.Int) { ld.Dec = 0; ld.Mul = 1; ld.Shift = 0; }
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

        var details = new LdDetails(start, Driver, Vehicle, VehicleClass, Track, "LMU", SessionLong(Session));
        long bytes = LdWriter.Write(path, details, chans);
        LdWriter.WriteLdx(Path.ChangeExtension(path, ".ldx"), marks.Count + 1, fastest, fastestLap);
        return new LoggedRun(path, start, Track, Vehicle, SessionName, _L, marks.Count(m => m.Kind == "line"),
            fastest is { } f ? LdWriter.FormatLap(f) : null, bytes, chans.Count);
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
