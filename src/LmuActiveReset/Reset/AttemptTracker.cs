// LMU Active Reset - (c) 2026 anonymous developer.
using System.Globalization;
using System.Net.Http;
using System.Text;
using System.Text.Json.Nodes;
using LmuActiveReset.Logger;

namespace LmuActiveReset.Reset;

/// <summary>Attempt counter, attempt timer and practice log of Active Reset.
///
/// A checkpoint is created when the listener reports a save; every save and every restore starts an attempt. An attempt
/// is timed from that moment (the time stamp of the listener's status file, written right after the game acknowledged
/// the save / restore) until the car has driven the "finish distance" past the checkpoint. The car's position along the
/// lap (lapDistance) comes from LMU's shared memory (v0.22.8; before that from its local web interface, which made LMU
/// write out the standings of every car about 30 times a second); it changes a few times per second, so it is read often
/// and the finish crossing is interpolated between two positions. Restoring before the finish = "aborted".
/// Read-only: this class only reads data, it never writes anything into the game.</summary>
public sealed class AttemptTracker : IDisposable
{
    private static readonly HttpClient Http = new(new HttpClientHandler { UseProxy = false }) { Timeout = TimeSpan.FromMilliseconds(600) };
    private const string Standings = "http://127.0.0.1:6397/rest/watch/standings";
    private const string SessionInfo = "http://127.0.0.1:6397/rest/watch/sessionInfo";
    private const double MaxAttemptSeconds = 300;

    public sealed class Attempt
    {
        public int No;
        public DateTime Start;
        public double? Time;                   // seconds, when finished
        public string State = "running";       // running, done, aborted, timeout
        public string From = "restore";        // save or restore
    }

    public sealed class Checkpoint
    {
        public int No;
        public DateTime SavedAt;
        public double? SpeedKmh, Dist;           // lapDistance of the checkpoint (m), when known
        public double FinishM;
        public int Restores;
        public readonly List<Attempt> Attempts = new();
        public double? Best => Attempts.Where(a => a.Time != null).Select(a => a.Time).Min();
    }

    private readonly object _lock = new();
    private readonly List<Checkpoint> _cps = new();
    private readonly List<(DateTime T, double D)> _samples = new();     // position changes (time of detection, lapDistance)
    private double? _trackLen;          // from sessionInfo, or learned from line crossings
    private double _maxSeen;
    private double _lastD = double.NaN;
    private DateTime _lastSample = DateTime.MinValue;
    private volatile bool _live;
    private volatile bool _disposed;
    private string? _problem;
    private double _finishM;
    private DateTime _nextInfo = DateTime.MinValue;

    public AttemptTracker(double finishM)
    {
        _finishM = Clamp(finishM);
        _ = Task.Run(Loop);
    }

    public static double Clamp(double m) => Math.Max(20, Math.Min(20000, double.IsFinite(m) ? m : 400));

    /// <summary>Distance after the checkpoint at which an attempt is finished (m).</summary>
    public double FinishM
    {
        get { lock (_lock) return _finishM; }
        set
        {
            lock (_lock)
            {
                _finishM = Clamp(value);
                // the current checkpoint uses the new finish from now on; its finished attempts keep their times
                if (_cps.Count > 0) _cps[^1].FinishM = _finishM;
            }
        }
    }

    /// <summary>Set by the controller: true while the listener is connected and the player is driving.</summary>
    public bool Live
    {
        get => _live;
        set => _live = value;
    }

    // ------------------------------------------------------------------ events from the listener
    public void Saved(DateTime at, double? speedKmh)
    {
        lock (_lock)
        {
            if (_cps.Count > 0) Close(_cps[^1], "aborted");
            var cp = new Checkpoint { No = _cps.Count + 1, SavedAt = at, SpeedKmh = speedKmh, Dist = DistanceAt(at), FinishM = _finishM };
            cp.Attempts.Add(new Attempt { No = 1, Start = at, From = "save" });
            _cps.Add(cp);
        }
    }

    public void Restored(DateTime at)
    {
        lock (_lock)
        {
            // v0.24.0: the listener can report a restore only after the pause: the attempt starts when the driving goes on
            if (at >= _heldFrom.AddSeconds(-2) && at <= _heldTo.AddSeconds(1.5)) at = _heldTo;
            if (_cps.Count == 0) return;            // a restore without a known checkpoint (saved before the app connected)
            var cp = _cps[^1];
            Close(cp, "aborted");
            cp.Restores++;
            cp.Attempts.Add(new Attempt { No = cp.Attempts.Count + 1, Start = at, From = "restore" });
        }
    }

    private DateTime _heldFrom = DateTime.MaxValue, _heldTo = DateTime.MinValue;

    /// <summary>v0.24.0: LMU waited after a restore: the attempt that began with it is timed from the end of the pause.</summary>
    public void Held(DateTime from, DateTime to)
    {
        lock (_lock)
        {
            _heldFrom = from;
            _heldTo = to;
            if (_cps.Count > 0 && _cps[^1].Attempts.LastOrDefault() is { State: "running", From: "restore" } a && a.Start >= from.AddSeconds(-2) && a.Start < to)
                a.Start = to;
        }
    }

    /// <summary>The checkpoint is gone (session change, car rebuilt): the running attempt stops.</summary>
    public void CheckpointLost()
    {
        lock (_lock) if (_cps.Count > 0) Close(_cps[^1], "aborted");
    }

    public void Clear()
    {
        lock (_lock) _cps.Clear();
    }

    private static void Close(Checkpoint cp, string state)
    {
        foreach (var a in cp.Attempts.Where(a => a.State == "running")) a.State = state;
    }

    // ------------------------------------------------------------------ position
    private double? DistanceAt(DateTime t)
    {
        // linear interpolation between the last position before t and the first after t
        (DateTime T, double D)? before = null, after = null;
        foreach (var s in _samples)
        {
            if (s.T <= t) before = s;
            else { after = s; break; }
        }
        if (before == null) return after?.D;
        if (after == null) return before.Value.D;
        double span = (after.Value.T - before.Value.T).TotalSeconds;
        double d0 = before.Value.D, d1 = after.Value.D;
        if (span <= 0 || Math.Abs(d1 - d0) > 400) return d0;          // line crossing or jump: no interpolation
        return d0 + (d1 - d0) * (t - before.Value.T).TotalSeconds / span;
    }

    /// <summary>Forward distance from the checkpoint to position d (m), across the start / finish line.</summary>
    private double Progress(double cpDist, double d)
    {
        double diff = d - cpDist;
        double len = _trackLen ?? Math.Max(_maxSeen, 1000);
        if (diff < -len / 2) diff += len;
        return diff;
    }

    private async Task Loop()
    {
        while (!_disposed)
        {
            if (!_live)
            {
                _shm?.Dispose();
                _shm = null;
                await Task.Delay(250).ConfigureAwait(false);
                continue;
            }
            try
            {
                bool web = !PollMemory();
                if (web) await PollOnce().ConfigureAwait(false);       // LMU's shared memory isn't there: its web interface
                lock (_lock) _problem = null;
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException or OperationCanceledException or FormatException
                                          or InvalidOperationException or System.Text.Json.JsonException)
            {
                lock (_lock) _problem = "No position data from LMU - attempt times are not available.";
                await Task.Delay(1000).ConfigureAwait(false);
            }
            await Task.Delay(_shm != null ? 15 : 100).ConfigureAwait(false);
        }
        _shm?.Dispose();
        _shm = null;
    }

    private LmuSharedMemory? _shm;                 // only used by the loop
    private readonly Frame _frame = new();
    private DateTime _nextOpen = DateTime.MinValue;

    /// <summary>v0.22.8: the car's lap distance and the lap length from LMU's shared memory. False when it can't be read there.</summary>
    private bool PollMemory()
    {
        if (_shm == null)
        {
            if (DateTime.UtcNow < _nextOpen) return false;
            _nextOpen = DateTime.UtcNow.AddSeconds(5);
            _shm = LmuSharedMemory.TryOpen();
            if (_shm == null) return false;
        }
        if (!_shm.Copy(_frame) || !_frame.HasVeh) return true;        // no new reading this time
        double len = _frame.S(88), d = _frame.V(104);
        if (len > 300 && len < 30000) TrackLength(len);
        if (double.IsFinite(d) && Math.Abs(d) < 100000) Position(d);
        return true;
    }

    private void TrackLength(double len)
    {
        lock (_lock)
            if (_trackLen is not double old || Math.Abs(old - len) > 1)
            {
                _trackLen = len;
                _maxSeen = 0;
                _samples.Clear();
                _lastD = double.NaN;
            }
    }

    private async Task PollOnce()
    {
        // v0.10.1: checked every 10 s, not only once - another track (a new session) has another lap length, and the old
        // one made attempts that cross the start / finish line look like a jump (they never finished)
        if (DateTime.UtcNow >= _nextInfo)
        {
            _nextInfo = DateTime.UtcNow.AddSeconds(10);
            try
            {
                var info = JsonNode.Parse(await Http.GetStringAsync(SessionInfo).ConfigureAwait(false)) as JsonObject;
                foreach (string k in new[] { "lapDistance", "trackLength", "lapDist" })
                    if (Num(info?[k]) is double len && len > 300 && len < 30000)
                    {
                        TrackLength(len);
                        break;
                    }
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException) { /* optional */ }
        }
        string body = await Http.GetStringAsync(Standings).ConfigureAwait(false);
        var arr = JsonNode.Parse(body) as JsonArray ?? throw new FormatException("standings");
        JsonObject? me = null;
        foreach (var n in arr)
            if (n is JsonObject o && o["player"] is JsonValue pv && pv.TryGetValue(out bool isMe) && isMe) { me = o; break; }
        if (me == null || Num(me["lapDistance"]) is not double d) return;
        Position(d);
    }

    private void Position(double d)
    {
        var now = DateTime.UtcNow;
        lock (_lock)
        {
            if (d == _lastD && (now - _lastSample).TotalSeconds < 2) return;     // no new position yet
            if (!double.IsNaN(_lastD) && _lastD - d > 1000 && _trackLen == null)
                _maxSeen = Math.Max(_maxSeen, _lastD);                           // crossed the line: learn the lap length
            _maxSeen = Math.Max(_maxSeen, Math.Min(d, 30000));
            _lastD = d;
            _lastSample = now;
            _samples.Add((now, d));
            while (_samples.Count > 0 && (now - _samples[0].T).TotalSeconds > 15) _samples.RemoveAt(0);
            Evaluate(now);
        }
    }

    private static double? Num(JsonNode? n)
    {
        if (n is not JsonValue v) return null;
        if (v.TryGetValue(out double x)) return x;
        if (v.TryGetValue(out string? s) && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double y)) return y;
        return null;
    }

    /// <summary>Finish the running attempt when the car has passed the finish distance (interpolated crossing time).</summary>
    private void Evaluate(DateTime now)
    {
        if (_cps.Count == 0) return;
        var cp = _cps[^1];
        var a = cp.Attempts.LastOrDefault(x => x.State == "running");
        if (a == null) return;
        if ((now - a.Start).TotalSeconds > MaxAttemptSeconds) { a.State = "timeout"; return; }
        if (cp.Dist == null)
        {
            // no position from before the save: use the first position after it (the car is a few metres further)
            int i = _samples.FindIndex(s => s.T >= a.Start);
            if (i >= 0) cp.Dist = _samples[i].D;
        }
        if (cp.Dist is not double c) return;
        // positions measured after the start of the attempt (after a restore the car is back at the checkpoint)
        var pts = _samples.Where(s => s.T > a.Start).ToList();
        if (pts.Count == 0) return;
        double prevT = 0, prevP = 0;                     // the attempt starts at the checkpoint (progress 0) at its start time
        foreach (var s in pts)
        {
            double t = (s.T - a.Start).TotalSeconds;
            double p = Progress(c, s.D);
            if (p > cp.FinishM + 2000 || p < -200) { prevT = t; prevP = Math.Max(0, p); continue; }   // implausible jump
            if (p >= cp.FinishM)
            {
                double span = p - prevP;
                double tt = span > 0 ? prevT + (t - prevT) * (cp.FinishM - prevP) / span : t;
                a.Time = Math.Round(tt, 3);
                a.State = "done";
                return;
            }
            prevT = t;
            prevP = Math.Max(0, p);
        }
    }

    /// <summary>Distance the car has driven past the current checkpoint right now (m), e.g. to set the finish there.</summary>
    public double? CurrentProgress()
    {
        lock (_lock)
        {
            if (_cps.Count == 0 || _cps[^1].Dist is not double c || double.IsNaN(_lastD)) return null;
            if ((DateTime.UtcNow - _lastSample).TotalSeconds > 3) return null;
            double p = Progress(c, _lastD);
            return p > 0 ? p : null;
        }
    }

    // ------------------------------------------------------------------ view / export
    private static long Ms(DateTime t) => (long)(t - DateTime.UnixEpoch).TotalMilliseconds;

    /// <param name="all">v0.22.8: false = only the newest checkpoint.</param>
    public Dictionary<string, object?> View(bool all = true)
    {
        lock (_lock)
        {
            var now = DateTime.UtcNow;
            var cps = _cps.AsEnumerable().Reverse().Take(all ? int.MaxValue : 1).Select(cp =>
            {
                double? best = cp.Best;
                var done = cp.Attempts.Where(a => a.Time != null).Select(a => a.Time!.Value).ToList();
                return new Dictionary<string, object?>
                {
                    ["no"] = cp.No, ["saved_at"] = Ms(cp.SavedAt), ["speed_kmh"] = cp.SpeedKmh, ["finish_m"] = cp.FinishM,
                    ["restores"] = cp.Restores, ["best"] = best, ["avg"] = done.Count > 0 ? done.Average() : null, ["finished"] = done.Count,
                    ["attempts"] = cp.Attempts.AsEnumerable().Reverse().Select(a => new Dictionary<string, object?>
                    {
                        ["no"] = a.No, ["start"] = Ms(a.Start), ["time"] = a.Time, ["state"] = a.State, ["from"] = a.From,
                        ["delta"] = a.Time != null && best != null ? a.Time - best : null,
                        ["best"] = a.Time != null && best != null && a.Time == best,
                        ["running_s"] = a.State == "running" ? (now - a.Start).TotalSeconds : null,
                    }).ToList(),
                };
            }).ToList();
            double? prog = null;
            if (_cps.Count > 0 && _cps[^1].Dist is double c && !double.IsNaN(_lastD) && (now - _lastSample).TotalSeconds < 3)
                prog = Math.Max(0, Progress(c, _lastD));
            return new Dictionary<string, object?>
            {
                ["finish_m"] = _finishM, ["checkpoints"] = cps, ["live"] = _live, ["problem"] = _live ? _problem : null,
                ["progress_m"] = prog, ["track_m"] = _trackLen ?? (_maxSeen > 1000 ? _maxSeen : (double?)null),
            };
        }
    }

    /// <summary>Writes the practice log as CSV (Documents\LMU Active Reset\Practice logs) and returns the file path.</summary>
    public string ExportCsv()
    {
        var sb = new StringBuilder();
        sb.AppendLine("checkpoint,saved_at,speed_at_save_kmh,finish_distance_m,attempt,started_at,started_from,time_s,delta_to_best_s,result");
        string F(double? v, int d) => v == null ? "" : v.Value.ToString("F" + d, CultureInfo.InvariantCulture);
        string T(DateTime t) => t.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
        int rows = 0;
        lock (_lock)
            foreach (var cp in _cps)
            {
                double? best = cp.Best;
                foreach (var a in cp.Attempts)
                {
                    sb.Append(cp.No).Append(',').Append(T(cp.SavedAt)).Append(',').Append(F(cp.SpeedKmh, 1)).Append(',')
                      .Append(F(cp.FinishM, 0)).Append(',').Append(a.No).Append(',').Append(T(a.Start)).Append(',').Append(a.From).Append(',')
                      .Append(F(a.Time, 3)).Append(',').Append(F(a.Time != null && best != null ? a.Time - best : null, 3)).Append(',')
                      .AppendLine(a.State);
                    rows++;
                }
            }
        if (rows == 0) throw new UserError("The practice log is empty - save a checkpoint and drive a few attempts first.");
        string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), AppInfo.Name, "Practice logs");
        Directory.CreateDirectory(dir);
        string path = Path.Combine(dir, $"practice-log-{DateTime.Now:yyyy-MM-dd-HHmmss}.csv");
        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(true));
        return path;
    }

    public void Dispose() => _disposed = true;
}
