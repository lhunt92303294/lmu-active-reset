// LMU Active Reset - (c) 2026 anonymous developer.
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using LmuActiveReset.Reset;

namespace LmuActiveReset.Logger;

/// <summary>
/// v0.19.0: the app's own telemetry logger. Reads LMU's official shared memory on a background thread (about 1000
/// times a second: every telemetry frame of the player's car, and the force feedback in between), records a run from
/// getting in the car until leaving it, and writes a MoTeC log (.ld + .ldx) with the channel names of the team's
/// previous logger when the run ends. The key (Ctrl+M by default) switches logging on and off.
/// </summary>
public sealed class TelemetryLogger : IDisposable
{
    private readonly object _lock = new();
    private LoggerSettings _settings;
    private readonly Thread _thread;
    private volatile bool _stop;

    // status (under _lock)
    private string _state = "off";               // off, waiting, ready, logging, building
    private string? _problem;
    private LogRun? _run;
    private double _frameRate, _ffbRate;
    private int _building;
    private readonly List<Task> _builds = new();   // v0.22.8: logs being written (the app waits for them when it closes)
    private readonly List<LoggedRun> _recent = new();
    private string? _lastNote;
    private DateTime _lastNoteAt;

    public TelemetryLogger()
    {
        _settings = LoggerSettings.Load();
        _state = _settings.Enabled ? "waiting" : "off";
        CleanTemp();
        _thread = new Thread(Loop) { IsBackground = true, Name = "Telemetry logger", Priority = ThreadPriority.AboveNormal };
        _thread.Start();
    }

    // ------------------------------------------------------------------------------------------------ the app's page

    public Dictionary<string, object?> View()
    {
        lock (_lock)
        {
            var s = _settings;
            var run = _run;
            return new Dictionary<string, object?>
            {
                ["settings"] = s.ToJson(),
                ["default_folder"] = LoggerSettings.DefaultFolder,
                ["folder"] = s.LogFolder,
                ["state"] = _state,
                ["problem"] = _problem,
                ["building"] = _building,
                ["frame_rate"] = Math.Round(_frameRate),
                ["ffb_rate"] = Math.Round(_ffbRate),
                ["run"] = run == null ? null : new Dictionary<string, object?>
                {
                    ["track"] = run.Track, ["vehicle"] = run.Vehicle, ["session"] = run.SessionName,
                    ["duration"] = Math.Round(run.Duration, 1), ["laps"] = run.Crossings,
                },
                ["note"] = _lastNote != null && DateTime.UtcNow - _lastNoteAt < TimeSpan.FromMinutes(10) ? _lastNote : null,
                ["recent"] = _recent.Select(r => new Dictionary<string, object?>
                {
                    ["path"] = r.Path, ["name"] = Path.GetFileName(r.Path), ["start"] = r.Start.ToString("yyyy-MM-dd HH:mm"),
                    ["track"] = r.Track, ["vehicle"] = r.Vehicle, ["session"] = r.Session, ["duration"] = Math.Round(r.Duration),
                    ["laps"] = r.Laps, ["fastest"] = r.Fastest, ["bytes"] = r.Bytes, ["channels"] = r.Channels,
                }).ToList(),
                ["groups"] = Enum.GetValues<Group>().Select(g => new Dictionary<string, object?>
                {
                    ["id"] = g.ToString(), ["base"] = LogChannels.IsBase(g), ["about"] = LogChannels.Describe(g),
                    ["channels"] = LogChannels.All.Count(c => c.Group == g),
                    ["max_rate"] = LogChannels.All.Where(c => c.Group == g && c.Kind != ChannelKind.Beacon).Select(s.RateOf).DefaultIfEmpty(0).Max(),
                    ["custom"] = LogChannels.All.Count(c => c.Group == g && s.ChannelRates.ContainsKey(c.Name)),
                }).ToList(),
            };
        }
    }

    public void Update(JsonObject b)
    {
        lock (_lock)
        {
            var s = _settings.Clone();
            s.Apply(b);
            if (s.Folder.Length > 0)
            {
                try { s.Folder = Path.GetFullPath(s.Folder); }
                catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { throw new UserError("That folder name is not valid."); }
            }
            bool was = _settings.Enabled;
            _settings = s;
            s.Save();
            if (was != s.Enabled) Switched(s.Enabled, fromKey: false);
        }
    }

    /// <summary>v0.20.0: every channel with the rate it is logged at, for the Advanced page (asked for when it opens).</summary>
    public Dictionary<string, object?> Channels()
    {
        LoggerSettings s;
        lock (_lock) s = _settings.Clone();
        double bytes = 0;
        var list = new List<Dictionary<string, object?>>();
        foreach (var c in LogChannels.All)
        {
            if (c.Kind == ChannelKind.Beacon) continue;
            int rate = s.RateOf(c), p = s.Precision(c.Group);
            if (rate > 0) bytes += rate * (c.Kind == ChannelKind.Int || p == 1 ? 2 : 4);
            list.Add(new Dictionary<string, object?>
            {
                ["name"] = c.Name, ["unit"] = c.Unit, ["group"] = c.Group.ToString(), ["base"] = LogChannels.IsBase(c.Group),
                ["normal"] = c.RateNormal, ["full"] = c.RateFull, ["auto"] = p > 0 ? c.Rate(s.DataRate) : 0, ["rate"] = rate,
                ["custom"] = s.ChannelRates.TryGetValue(c.Name, out int r) ? r : null,
                ["fixed"] = LoggerSettings.FixedRate(c), ["ffb"] = c.Kind == ChannelKind.Ffb, ["group_on"] = p > 0,
            });
        }
        return new Dictionary<string, object?>
        {
            ["channels"] = list, ["rates"] = LoggerSettings.Rates, ["ffb_rates"] = LoggerSettings.FfbRates,
            ["data_rate"] = s.DataRate, ["mb_per_hour"] = Math.Round(bytes * 3600 / 1048576.0, 1),
        };
    }

    /// <summary>v0.19.7: the folder the logs are written to (for the file chooser's shortcut).</summary>
    public string LogFolder { get { lock (_lock) return _settings.LogFolder; } }

    public void OpenFolder()
    {
        string dir;
        lock (_lock) dir = _settings.LogFolder;
        Directory.CreateDirectory(dir);
        AppInfo.OpenPath(dir);
    }

    // ------------------------------------------------------------------------------------------------ on / off

    private void Switched(bool on, bool fromKey)
    {
        // under _lock
        _state = on ? "waiting" : "off";
        if (fromKey) { _settings.Enabled = on; try { _settings.Save(); } catch (Exception e) { AppInfo.Log("Logger settings: " + e.Message); } }
        if (_settings.Sounds) Beep(on ? Tone.On : Tone.Off);
        AppInfo.Log($"Telemetry logger: logging {(on ? "on" : "off")}{(fromKey ? " (key)" : "")}.");
    }

    // ------------------------------------------------------------------------------------------------ the thread

    private void Loop()
    {
        using var timer = new MillisecondTimer();
        LmuSharedMemory? shm = null;
        var frame = new Frame();
        var ffb = new List<(long Ticks, float V)>();
        double lastEt = double.NaN;
        long lastFrameTicks = 0, lastOpenTry = 0, lastKeyCheck = 0, lastGameCheck = 0, rateFrom = Stopwatch.GetTimestamp();
        int rateFrames = 0, rateFfb = 0;
        float lastFfb = float.NaN;
        bool keyDown = false;
        long notInCarSince = 0;

        bool lmuUp = false;
        long lastUpCheck = 0;

        while (!_stop)
        {
            try
            {
                long now = Stopwatch.GetTimestamp();

                // the on/off key (about 50 times a second, only while LMU runs)
                if (Stopwatch.GetElapsedTime(lastUpCheck, now).TotalSeconds >= 2) { lastUpCheck = now; lmuUp = GameRunning(); }
                if (Stopwatch.GetElapsedTime(lastKeyCheck, now).TotalMilliseconds >= 20 && lmuUp)
                {
                    lastKeyCheck = now;
                    bool down = KeyDown();
                    if (down && !keyDown)
                        lock (_lock) Switched(!_settings.Enabled, fromKey: true);
                    keyDown = down;
                }

                bool enabled;
                lock (_lock) enabled = _settings.Enabled;
                if (!enabled)
                {
                    if (_run != null) EndRun("logging switched off");
                    shm?.Dispose(); shm = null;
                    Thread.Sleep(20);
                    continue;
                }

                if (shm == null)
                {
                    if (Stopwatch.GetElapsedTime(lastOpenTry, now).TotalSeconds >= 2)
                    {
                        lastOpenTry = now;
                        shm = LmuSharedMemory.TryOpen();
                        lock (_lock) if (_state != "building") _state = shm == null ? "waiting" : "ready";
                        lastEt = double.NaN;
                    }
                    if (shm == null) { Thread.Sleep(20); continue; }
                }

                // LMU closed: its shared memory stays mapped by us, but the game is gone
                if (lastFrameTicks != 0 && Stopwatch.GetElapsedTime(lastFrameTicks, now).TotalSeconds > 5
                    && Stopwatch.GetElapsedTime(lastGameCheck, now).TotalSeconds > 2)
                {
                    lastGameCheck = now;
                    if (!GameRunning())
                    {
                        if (_run != null) EndRun("LMU closed");
                        shm.Dispose(); shm = null; lastFrameTicks = 0;
                        lock (_lock) if (_state != "off") _state = "waiting";
                        continue;
                    }
                }

                // force feedback between frames
                if (_run != null)
                {
                    float v = shm.PeekFfb;
                    if (v != lastFfb) { ffb.Add((now, v)); lastFfb = v; rateFfb++; }
                    if (ffb.Count > 20000) ffb.RemoveRange(0, 10000);     // a long pause
                }

                double et = shm.PeekET;
                bool hasCar = shm.PlayerHasVehicle;
                if (hasCar && et != lastEt && shm.Copy(frame))
                {
                    lastEt = et;
                    lastFrameTicks = frame.Ticks;
                    rateFrames++;
                    if (!frame.InRealtime)
                    {
                        if (notInCarSince == 0) notInCarSince = now;
                    }
                    else notInCarSince = 0;

                    if (frame.InRealtime)
                    {
                        // a new session, track or car: a new run
                        if (_run != null && (frame.Session != _run.Session || frame.Track != _run.Track || frame.Vehicle != _run.Vehicle)) EndRun("new session");
                        if (_run == null) StartRun();
                        _run!.Add(frame, ffb);
                        ffb.Clear();
                    }
                }
                else if (!hasCar && notInCarSince == 0) notInCarSince = now;

                // out of the car (at the monitor, or the car is gone) for a moment: the run ends
                if (_run != null && notInCarSince != 0 && Stopwatch.GetElapsedTime(notInCarSince, now).TotalSeconds > 1)
                    EndRun("left the car");

                double sec = Stopwatch.GetElapsedTime(rateFrom, now).TotalSeconds;
                if (sec >= 2)
                {
                    lock (_lock) { _frameRate = rateFrames / sec; _ffbRate = rateFfb / sec; }
                    rateFrames = rateFfb = 0; rateFrom = now;
                }
            }
            catch (Exception e)
            {
                AppInfo.Log("Telemetry logger: " + e);
                lock (_lock) _problem = "The logger stopped a run after an error: " + e.Message;
                try { _run?.Dispose(); } catch { }
                _run = null;
                shm?.Dispose(); shm = null;
                Thread.Sleep(1000);
            }
            timer.Wait();
        }
        if (_run != null) EndRun("app closing", wait: true);
        shm?.Dispose();
    }

    private void StartRun()
    {
        LoggerSettings s;
        lock (_lock) s = _settings.Clone();
        _run = new LogRun(s);
        lock (_lock) { _state = "logging"; _problem = null; }
    }

    private void EndRun(string why, bool wait = false)
    {
        var run = _run!;
        _run = null;
        LoggerSettings s;
        lock (_lock) { s = _settings.Clone(); _state = s.Enabled ? "ready" : "off"; }
        if (!run.Keep(out string skip))
        {
            AppInfo.Log($"Telemetry logger: run not kept ({skip}).");
            lock (_lock) { _lastNote = "Last run not saved: " + skip + "."; _lastNoteAt = DateTime.UtcNow; }
            run.Dispose();
            return;
        }
        lock (_lock) _building++;
        var task = Task.Run(() =>
        {
            try
            {
                var log = run.Build(s.LogFolder);
                AppInfo.Log($"Telemetry logger: {log.Path} ({log.Duration:0} s, {log.Laps} laps, {log.Channels} channels, {log.Bytes / 1e6:0.0} MB; {why}).");
                lock (_lock)
                {
                    _recent.Insert(0, log);
                    if (_recent.Count > 12) _recent.RemoveAt(_recent.Count - 1);
                    _lastNote = null;
                }
                if (s.Sounds) Beep(Tone.Built);
            }
            catch (Exception e)
            {
                AppInfo.Log("Telemetry logger: building the log failed: " + e);
                lock (_lock) { _problem = "The log could not be written: " + e.Message; }
                if (s.Sounds) Beep(Tone.Error);
            }
            finally
            {
                run.Dispose();
                lock (_lock) _building--;
            }
        });
        lock (_lock) { _builds.RemoveAll(t => t.IsCompleted); _builds.Add(task); }
        if (wait) task.Wait(TimeSpan.FromSeconds(60));
    }

    /// <summary>Temp files of runs that never finished (the app was closed hard) are removed at start.</summary>
    private static void CleanTemp()
    {
        try
        {
            if (!Directory.Exists(LogRun.TempDir)) return;
            foreach (var f in Directory.GetFiles(LogRun.TempDir, "run-*.tmp"))
                try { File.Delete(f); } catch { /* in use */ }
        }
        catch { /* best effort */ }
    }

    private static bool GameRunning()
    {
        foreach (var name in new[] { "Le Mans Ultimate", "LMU" })
        {
            var ps = Process.GetProcessesByName(name);
            bool any = ps.Length > 0;
            foreach (var p in ps) p.Dispose();
            if (any) return true;
        }
        return false;
    }

    // ------------------------------------------------------------------------------------------------ key and sounds

    private bool KeyDown()
    {
        string key; int mod;
        lock (_lock) { key = _settings.Key; mod = _settings.Modifier; }
        if (key.Length != 1) return false;
        bool Down(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;
        if (!Down(char.ToUpperInvariant(key[0]))) return false;
        bool shift = Down(0x10), ctrl = Down(0x11), alt = Down(0x12);
        return mod switch
        {
            1 => shift && !ctrl && !alt,
            2 => ctrl && !shift && !alt,
            3 => alt && !ctrl && !shift,
            _ => !ctrl && !alt && !shift,
        };
    }

    private enum Tone { On, Off, Built, Error }

    private static void Beep(Tone t)
    {
        var tones = t switch
        {
            Tone.On => new[] { (600.0, 0.08), (900.0, 0.12) },
            Tone.Off => new[] { (900.0, 0.08), (600.0, 0.12) },
            Tone.Built => new[] { (1000.0, 0.07), (1000.0, 0.07) },
            _ => new[] { (300.0, 0.15), (200.0, 0.2) },
        };
        Task.Run(() => Sounds.PlayTones(tones));
    }

    public void Dispose()
    {
        _stop = true;
        _thread.Join(TimeSpan.FromSeconds(70));
        Task[] left;
        lock (_lock) left = _builds.Where(t => !t.IsCompleted).ToArray();
        if (left.Length > 0 && !Task.WaitAll(left, TimeSpan.FromSeconds(60))) AppInfo.Log("Telemetry logger: a log was not finished when the app closed.");
    }

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vk);
}
