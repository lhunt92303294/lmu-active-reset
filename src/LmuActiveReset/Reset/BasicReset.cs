// LMU Active Reset - (c) 2026 anonymous developer.
// "Basic reset" uses the reset engine of Inactive Reset by Kyraws (MIT licence, third_party\inactive-reset).
using InactiveReset.Core;

namespace LmuActiveReset.Reset;

/// <summary>
/// Basic reset: the fallback for LMU builds that Sector's reset module does not support. Saves a checkpoint from LMU's
/// shared memory (position, direction, speed, gear) and resets the car on track with Inactive Reset's direct reset.
/// The engine finds its memory addresses in the running game by itself and refuses when it cannot prove them.
/// Offline Practice only, never with Easy Anti-Cheat (the engine checks both again before every write).
/// One operation at a time; everything runs on a background thread.
/// </summary>
public sealed class BasicReset
{
    public sealed record Result(bool Ok, string Message, double? SpeedKmh = null, bool Rolling = false, string? Detail = null);

    private readonly SemaphoreSlim _one = new(1, 1);
    private readonly object _lock = new();
    private LmuSessionClient? _menu;
    private bool _standardRoutes;           // LMU's UI bundle could not be read: the engine uses LMU's standard local routes

    /// <summary>Own client for LMU's local web interface. Handing the engine a client makes it use LMU's standard routes
    /// (the same ones Sector uses) instead of reading them from the installed UI bundle.</summary>
    private static readonly System.Net.Http.HttpClient StandardHttp = new(new System.Net.Http.HttpClientHandler { AllowAutoRedirect = false, UseProxy = false })
    {
        BaseAddress = new Uri("http://127.0.0.1:6397/"),
        Timeout = TimeSpan.FromSeconds(15),
    };
    private Checkpoint? _checkpoint;
    private LapMark? _lapMark;               // the game's lap at the save (both engines), for the lap count after a restore
    private LapHistoryMark? _historyMark;    // v0.19.9: LMU's fuel / VE lap history at the save (both engines)

    /// <summary>After a restore, put LMU's lap count back to the checkpoint's lap (setting, on by default).</summary>
    public bool LapFixEnabled { get; set; } = true;

    private string? _savedName;             // the checkpoint was loaded from the saved checkpoints (its name), null = saved now
    private string? _rollingIssue;          // why this checkpoint can only be restored standing (null = rolling possible)
    // "through the pits" (v0.9.5): with the full reset, a copy of each checkpoint is taken here at the same moment and
    // kept as a candidate until the full reset confirms its save; after a pit visit (car rebuilt) Basic reset restores it
    private (Checkpoint Cp, string? Issue, CarStateSnapshot? Car, DateTime At, LapMark? Lap, LapHistoryMark? History, string? Session)? _candidate;
    // v0.24.2: LMU's session name (PRACTICE1, RACE1, ...) of the checkpoint, and whether that session was restarted since
    private string? _checkpointSession;
    private bool _restarted;
    private bool? _inPitsAtSave;            // kept when the lap mark is dropped at a restart (PitStatePlace)

    /// <summary>v0.24.2: also take copies in offline Qualifying, Warm-up and Race (setting "All sessions").</summary>
    public bool AllSessions { get; set; }

    /// <summary>v0.24.2: the checkpoint's session was restarted since the save.</summary>
    public bool Restarted { get { lock (_lock) return _restarted; } }

    /// <summary>v0.24.2: LMU's session was restarted. The checkpoint stays, for the exact restore; the lap count and the lap
    /// history of the save belong to the old session clock and are not written into the new session.</summary>
    public void NoteSessionRestart()
    {
        CarStateService? service;
        lock (_lock)
        {
            _candidate = null;
            if (_checkpoint == null || _savedName != null || _restarted) return;
            _restarted = true;
            _inPitsAtSave = _lapMark?.InPits;
            _lapMark = null;
            _historyMark = null;
            service = _car;
        }
        service?.LapNote("LMU's session was restarted: the lap of the save is no longer put back");
    }

    /// <summary>The offline session LMU runs now (its name), or null when unknown or not an offline event.</summary>
    private static string? OfflineSession(System.Text.Json.Nodes.JsonObject navigation)
    {
        var state = navigation["state"];
        return state?["settingMode"]?.GetValue<string>() == "SETTING_GRANDPRIX" ? state["gameSession"]?.GetValue<string>() : null;
    }

    private static bool IsPractice(string? session) => session != null && session.StartsWith("PRACTICE", StringComparison.Ordinal);

    /// <summary>v0.24.2: the copy waiting for Sector's answer can be used by the position restore (Practice only).</summary>
    public bool CandidateInPractice { get { lock (_lock) return _candidate is { } c && IsPractice(c.Session); } }

    /// <summary>v0.24.2: why the position restore can't take over from the exact one here, or null. It writes only in
    /// offline Practice, and never across a restart of the session (saved checkpoints: any session, as before).</summary>
    public string? PositionRestoreIssue()
    {
        bool restarted;
        lock (_lock) restarted = _restarted && _savedName == null;
        if (restarted) return "the session was restarted, and then only the exact restore can bring you back";
        try
        {
            string? now = OfflineSession(Menu().NavigationAsync().GetAwaiter().GetResult());
            return IsPractice(now) ? null : "outside Practice only the exact restore can bring you back";
        }
        catch (Exception e) when (e is not OutOfMemoryException) { return null; }     // the position restore checks it again itself
    }

    // build check (read-only attach + address discovery), once per LMU process
    private int _probedPid;
    private string? _probeProblem;
    private bool _probeRunning, _motionSupported;
    private bool _probeTransient;           // LMU was still starting (menu not reachable yet): check again soon
    private DateTime _probeDoneAt;
    private string? _buildScan;             // read-only scan of an unrecognised build (for Copy log), null = none

    // car state (v0.8): fuel, energy, battery, temperatures, tyre wear and tyre thermal state
    private CarStateService? _car;
    private int _carPid;
    private CancellationTokenSource? _carLoop;
    private string? _carProblem;
    private CarStateSnapshot? _carSnapshot;
    private static string CarDirectory => Path.Combine(Root, "car-state");
    /// <summary>The battery probe's log (CarStateService.ProbeFile), for the Copy log.</summary>
    public static string ProbeFile => Path.Combine(CarDirectory, "battery-probe.log");

    /// <summary>The lap count corrections (CarStateService.LapLogFile), for the Copy log.</summary>
    public static string LapLogFile => Path.Combine(CarDirectory, "lap-count.log");

    /// <summary>The lap probe's log (CarStateService.LapProbeFile), for the Copy log.</summary>
    public static string LapProbeFile => Path.Combine(CarDirectory, "lap-probe.log");

    /// <summary>A save or restore (of either engine): the lap probe logs the game's lap state around it.</summary>
    /// <param name="now">Read before returning (inside a restore); otherwise in the background.</param>
    public void LapEvent(string what, bool now = false)
    {
        CarStateService? service;
        lock (_lock) service = _car;
        if (service == null) return;
        void Log()
        {
            try { service.LapEvent(what); }
            catch (Exception e) when (e is not OutOfMemoryException) { AppInfo.Log("Lap probe: " + e.Message); }
        }
        if (now) Log(); else Task.Run(Log);
    }

    /// <summary>v0.20.4: a raw read-only copy of the car's physics object (setup check), null when not readable now.</summary>
    public (ulong Physics, byte[] Data)? ReadPhysicsBlock(int length)
    {
        CarStateService? service;
        lock (_lock) service = _car;
        return service?.ReadPhysicsBlock(length);
    }

    /// <summary>Car state values that did not match at a save (CarStateService.CarLogFile), for the Copy log.</summary>
    public static string CarLogFile => Path.Combine(CarDirectory, "car-state.log");

    /// <summary>A checkpoint was saved (either engine): keep the game's lap of this moment with it.</summary>
    public void MarkLap()
    {
        CarStateService? service;
        lock (_lock) service = _car;
        var mark = service?.ReadLapMark();
        var history = service?.ReadLapHistory();
        lock (_lock) { _lapMark = mark; _historyMark = history; }
        service?.LapNote(mark == null ? "lap at the save: not readable (no lap count fix for this checkpoint)" : $"lap at the save: lap {mark.LapNumber}");
    }

    /// <summary>v0.19.10: "Restore the lap counter" was switched on. The checkpoint's lap was kept when it was saved; while
    /// the switch was off LMU counted on (each crossing after a restore is a lap), so going back to that lap would throw
    /// away the laps counted since (lap 50 back to lap 2). The checkpoint's lap now follows LMU's lap count of this
    /// moment: the lap the car is in, or the one before when the car is already past the checkpoint's point of the lap.</summary>
    public void RebaseLapMark()
    {
        CarStateService? service;
        LapMark? mark;
        lock (_lock) { service = _car; mark = _lapMark; if (_savedName != null) mark = null; }
        if (mark == null || service == null) return;
        var now = service.ReadLapMark();
        if (now == null || now.Vehicle != mark.Vehicle) return;
        int lap = now.LapDistance < mark.LapDistance ? now.LapNumber - 1 : now.LapNumber;
        if (lap <= mark.LapNumber) return;                       // nothing counted since the save
        lock (_lock) { if (ReferenceEquals(_lapMark, mark)) _lapMark = mark with { LapNumber = lap }; }
        service.LapNote($"lap counter switched on: the checkpoint's lap follows LMU's count now (lap {mark.LapNumber} -> {lap})");
    }

    private CancellationTokenSource? _historyWatch;

    /// <summary>
    /// v0.20.2: after every restore, watch LMU's next two line crossings (at most 3 minutes) and take a "lap" that used
    /// next to nothing out of the fuel / VE history again (LapHistory.Repair) - also when no history could be kept with
    /// the checkpoint. Only writes LMU's lap history, and only on builds whose layout is known. A new restore starts over.
    /// </summary>
    private void WatchLapHistory()
    {
        var cts = new CancellationTokenSource();
        lock (_lock) { _historyWatch?.Cancel(); _historyWatch = cts; }
        var token = cts.Token;
        Task.Run(async () =>
        {
            try
            {
                await Task.Delay(300, token);
                using var session = GameSession.Attach(Offsets, forWriting: true);
                if (!LapHistory.Known(session)) return;
                var last = LapHistory.Crossing(session);
                // the exact restore reports a moment late: a crossing right after the restore may already be counted
                string? first = LapHistory.Repair(session);
                if (first != null) { CarStateService? service; lock (_lock) service = _car; service?.LapNote(first); }
                var until = DateTime.UtcNow + TimeSpan.FromMinutes(3);
                for (int crossings = 0; crossings < 2 && DateTime.UtcNow < until;)
                {
                    await Task.Delay(500, token);
                    var now = LapHistory.Crossing(session);
                    if (now == null || now == last) continue;
                    last = now;
                    crossings++;
                    await Task.Delay(300, token);                  // LMU has written the lap
                    string? done = LapHistory.Repair(session);
                    if (done != null) { CarStateService? service; lock (_lock) service = _car; service?.LapNote(done); }
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception e) when (e is not OutOfMemoryException) { AppInfo.Log("Fuel/VE lap history watch: " + e.Message); }
            finally { lock (_lock) if (_historyWatch == cts) _historyWatch = null; cts.Dispose(); }
        });
    }

    /// <summary>After a restore: LMU's lap number back to the checkpoint's lap (see LapFix). Never fails the restore.</summary>
    private void FixLaps(GameSession session)
    {
        WatchLapHistory();
        LapMark? mark;
        LapHistoryMark? history;
        CarStateService? service;
        lock (_lock) { mark = _lapMark; history = _historyMark; service = _car; }
        // v0.19.9: LMU's fuel / VE lap history as at the save - whatever the lap count setting is
        if (history != null)
        {
            try
            {
                using var sdk = new SharedMemoryReader(SharedMemoryOffsets.Load(Path.Combine(Offsets, "shared-memory.json")));
                service?.LapNote(LapHistory.Apply(session, sdk, history));
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                AppInfo.Log("Fuel/VE lap history after restore: " + e.Message);
                service?.LapNote("fuel/VE lap history not put back: " + e.Message);
            }
        }
        if (!LapFixEnabled || mark == null)
        {
            service?.LapNote(!LapFixEnabled ? "lap count not put back (switched off)" : "lap count not put back (no lap kept with this checkpoint)");
            return;
        }
        try
        {
            using var sdk = new SharedMemoryReader(SharedMemoryOffsets.Load(Path.Combine(Offsets, "shared-memory.json")));
            string done = LapFix.Apply(session, sdk, mark);
            service?.LapNote(done);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            AppInfo.Log("Lap count after restore: " + e.Message);
            service?.LapNote("lap count not put back: " + e.Message);
        }
    }

    /// <summary>Active Reset patch 32 (v0.15.7): the lap count put back before a position restore (LapFix.Before).</summary>
    private LapFix.LapUndo? FixLapsBefore(GameSession session)
    {
        LapMark? mark;
        CarStateService? service;
        lock (_lock) { mark = _lapMark; service = _car; }
        if (!LapFixEnabled || mark == null) return null;
        try
        {
            using var sdk = new SharedMemoryReader(SharedMemoryOffsets.Load(Path.Combine(Offsets, "shared-memory.json")));
            var (text, undo) = LapFix.Before(session, sdk, mark);
            service?.LapNote(text);
            return undo;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            service?.LapNote("lap count before the restore not put back: " + e.Message);
            return null;
        }
    }

    private void UndoLaps(GameSession session, LapFix.LapUndo undo)
    {
        CarStateService? service;
        lock (_lock) service = _car;
        try { LapFix.Undo(session, undo); service?.LapNote($"restore did not happen: lap count back to lap {undo.Lap}"); }
        catch (Exception e) when (e is not OutOfMemoryException) { service?.LapNote("restore did not happen; lap count not put back: " + e.Message); }
    }

    /// <summary>A checkpoint at least this fast was not saved in a pit lane (LMU's pit limits are well below it).</summary>
    private const double SurelyOnTrackKmh = 120;

    /// <summary>v0.23.1: where LMU keeps its "in the pits" state, for an exact restore after the pits: the module clears it
    /// with the car, otherwise LMU gives a pit speeding penalty on track. Null (with the reason) when the checkpoint is not
    /// known to be on track or the place is not certain: then nothing is cleared.</summary>
    /// <param name="ownSave">The checkpoint to restore is the one this copy belongs to (not a newer save).</param>
    public PitPlace? PitStatePlace(bool ownSave, out string why)
    {
        bool? inPits;
        double speed;
        lock (_lock)
        {
            inPits = ownSave ? _lapMark?.InPits ?? _inPitsAtSave : null;
            speed = ownSave ? _checkpoint?.SpeedKmh ?? 0 : 0;
        }
        if (inPits == true) { why = "the checkpoint was saved in the pits"; return null; }
        if (inPits == null && !(speed >= SurelyOnTrackKmh)) { why = "it is not known whether the checkpoint was saved on track"; return null; }
        try
        {
            using var session = GameSession.Attach(Offsets, forWriting: false);
            return PitPlace.Find(session, out why);
        }
        catch (Exception e) when (e is not OutOfMemoryException) { why = e.Message; return null; }
    }

    /// <summary>The exact restore (Sector) restored the car: put the lap count back the same way.</summary>
    public void FixLapsAfterExact()
    {
        LapMark? mark;
        CarStateService? service;
        bool history;
        lock (_lock) { mark = _lapMark; service = _car; history = _historyMark != null; }
        if ((!LapFixEnabled || mark == null) && !history)
        {
            WatchLapHistory();          // v0.20.2: also without a kept history
            service?.LapNote(!LapFixEnabled ? "lap count not put back (switched off)" : "lap count not put back (no lap kept with this checkpoint)");
            return;
        }
        Task.Run(() =>
        {
            try
            {
                using var session = GameSession.Attach(Offsets, forWriting: true);
                FixLaps(session);
            }
            catch (Exception e) when (e is not OutOfMemoryException) { AppInfo.Log("Lap count after restore: " + e.Message); }
        });
    }


    /// <summary>Car-state places known for the running LMU build (car-seeds.json of Sector's build or its build pack), or null.</summary>
    public string? SeedFile { get; set; }

    /// <summary>Only restore with released pedals and a centred wheel (setting; off = restore with any input).</summary>
    public bool RequireReleasedControls { get; set; }

    /// <summary>v0.24.0: called when a position restore is written and checked, while LMU's physics still wait.</summary>
    public Action? BeforeResume { get; set; }

    /// <summary>Save and restore the car state with the checkpoint (setting).</summary>
    public bool CarStateEnabled { get; set; } = true;

    public static string Root => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppInfo.Name, "basic-reset");
    private static string Offsets => Path.Combine(Root, "offsets");
    public static string OffsetsFolder => Offsets;
    /// <summary>v0.16.0: LMU's shared-memory layout (for the damage check), once Basic reset has set it up.</summary>
    public static string SharedMemoryLayout => Path.Combine(Offsets, "shared-memory.json");
    private static string Data => Path.Combine(Root, "data");
    private static string BundledLayout => Path.Combine(AppInfo.AppDir, "basic-reset", "shared-memory.json");

    public bool Busy => _one.CurrentCount == 0;

    /// <summary>True when the engine works with LMU's standard routes (shown in the support log).</summary>
    public bool StandardRoutes { get { lock (_lock) return _standardRoutes; } }

    public bool HasCheckpoint { get { lock (_lock) return _checkpoint != null; } }

    /// <summary>Speed of the checkpoint when it was saved (km/h), or null.</summary>
    public double? CheckpointSpeedKmh { get { lock (_lock) return _checkpoint?.SpeedKmh; } }

    /// <summary>Scan of the last unrecognised LMU build (code fingerprints for a resolver update), or null.</summary>
    public string? BuildScanText { get { lock (_lock) return _buildScan; } }

    /// <summary>The engine's working folders; the shared-memory layout is copied next to the cached build profiles.</summary>
    /// <summary>v0.21.0: LMU's menu interface, for the Launch page.</summary>
    public LmuSessionClient MenuClient() => Menu();

    private LmuSessionClient? _launchMenu;
    private bool _launchStandard, _launchChecked;
    /// <summary>v0.22.1: the Launch page's own client, which also works in LMU's main menu while its last session is
    /// still loaded there (patch 45). v0.22.2: like the reset's client, it uses LMU's standard local routes when LMU's
    /// menu files can't be read for them.</summary>
    public LmuSessionClient LaunchClient()
    {
        Menu();
        LmuSessionClient client;
        lock (_lock)
        {
            if (_launchMenu == null || (_standardRoutes && !_launchStandard))
            {
                _launchStandard = _launchChecked = _standardRoutes;
                _launchMenu = _launchStandard ? new LmuSessionClient(http: StandardHttp) { AllowLoadedSession = true }
                                              : new LmuSessionClient(dataDirectory: Data) { AllowLoadedSession = true };
            }
            if (_launchChecked) return _launchMenu;
            client = _launchMenu;
        }
        try
        {
            client.NavigationAsync().GetAwaiter().GetResult();
            lock (_lock) _launchChecked = true;
        }
        catch (GateException e) when (e.Message.StartsWith("LMU API discovery", StringComparison.Ordinal))
        {
            AppInfo.Log("Launch: " + e.Message + " Using LMU's standard local routes.");
            lock (_lock)
            {
                _launchStandard = _launchChecked = true;
                return _launchMenu = new LmuSessionClient(http: StandardHttp) { AllowLoadedSession = true };
            }
        }
        catch (GateException) { }        // LMU isn't answering yet: checked again next time
        return client;
    }

    private LmuSessionClient Menu()
    {
        lock (_lock)
        {
            if (_menu != null) return _menu;
            Directory.CreateDirectory(Offsets);
            Directory.CreateDirectory(Data);
            if (!File.Exists(BundledLayout)) throw new InvalidOperationException("Basic reset is incomplete (basic-reset\\shared-memory.json is missing). Reinstall the app.");
            File.Copy(BundledLayout, Path.Combine(Offsets, "shared-memory.json"), true);
            _menu = new LmuSessionClient(dataDirectory: Data);
            return _menu;
        }
    }

    // ------------------------------------------------------------------ build check
    /// <summary>null = still checking; "" = ready; otherwise why Basic reset cannot be used on this LMU.</summary>
    public string? ProbeState(int pid)
    {
        lock (_lock)
        {
            if (_probeRunning) return null;
            if (_probedPid == pid)
            {
                if (!_probeTransient) return _probeProblem ?? "";
                if (DateTime.UtcNow - _probeDoneAt < TimeSpan.FromSeconds(6)) return null;     // LMU still starting: wait, then check again
            }
            _probedPid = pid;
            _probeRunning = true;
            _probeProblem = null;
        }
        Task.Run(() =>
        {
            string? problem = null;
            bool motion = false, transient = false;
            try
            {
                // LMU's menu interface (the engine reads its routes from the installed game files). Some builds pack their
                // menu differently; then use LMU's standard routes - a wrong route only makes a request fail (= refusal).
                try { Menu().NavigationAsync().GetAwaiter().GetResult(); }
                catch (GateException e) when (e.Message.StartsWith("LMU API discovery", StringComparison.Ordinal))
                {
                    AppInfo.Log("Basic reset: " + e.Message + " Using LMU's standard local routes.");
                    lock (_lock)
                    {
                        _menu = new LmuSessionClient(http: StandardHttp);
                        _standardRoutes = true;
                    }
                    Menu().NavigationAsync().GetAwaiter().GetResult();
                }
                // read-only: finds (and caches) the memory addresses for this build, verifies the engine's code probes
                using var session = GameSession.Attach(Offsets, forWriting: false);
                motion = session.Offsets.Motion != null;
                if (!motion)
                {
                    problem = "the reset code of this LMU build could not be recognised (" +
                              Clean(session.Offsets.MotionUnavailableReason ?? "no reason given") + ").";
                    // read-only: where the unrecognised code moved to in this build (goes into Copy log)
                    string scan;
                    try
                    {
                        scan = BuildScan.Run(session);
                        File.WriteAllText(Path.Combine(Root, "build-scan-" + session.ExecutableSha256[..8] + ".txt"), scan);
                    }
                    catch (Exception e) { scan = "build scan failed: " + e.Message; }
                    lock (_lock) _buildScan = scan;
                }
            }
            catch (Exception e)
            {
                problem = Clean(e.Message);
                // LMU's menu is not up yet (the game is still starting): not a verdict about the build
                transient = e is System.Net.Http.HttpRequestException or TaskCanceledException ||
                            problem.Contains("menu connection is unavailable", StringComparison.OrdinalIgnoreCase) ||
                            problem.Contains("actively refused", StringComparison.OrdinalIgnoreCase) ||
                            problem.Contains("is not running", StringComparison.OrdinalIgnoreCase);
            }
            if (problem != null) AppInfo.Log("Basic reset check" + (transient ? " (LMU still starting, trying again)" : "") + ": " + problem);
            else StartCar(pid);
            lock (_lock)
            {
                _probeProblem = problem;
                _motionSupported = motion;
                _probeTransient = transient;
                _probeDoneAt = DateTime.UtcNow;
                _probeRunning = false;
            }
        });
        return null;
    }

    /// <summary>Check again (Reconnect, or a new LMU process).</summary>
    public void ForgetProbe()
    {
        StopCar();
        lock (_lock)
        {
            if (_probeRunning) return;
            _probedPid = 0;
            _probeProblem = null;
            _probeTransient = false;
            _menu = null;
            _standardRoutes = false;
        }
    }

    /// <summary>A new LMU process or another track: the checkpoint belongs to the old one.</summary>
    public void DropCheckpoint()
    {
        lock (_lock)
        {
            _checkpoint = null;
            _savedName = null;
            _rollingIssue = null;
            _carSnapshot = null;
            _candidate = null;
            _lapMark = null;
            _historyMark = null;
            NewCheckpoint(null);
        }
    }

    /// <summary>v0.24.2: another checkpoint (or none): nothing known of a restart since. Call inside the lock.</summary>
    private void NewCheckpoint(string? session) { _checkpointSession = session; _restarted = false; _inPitsAtSave = null; }

    /// <summary>The full reset confirmed its save: the copy taken at the same moment becomes the checkpoint.</summary>
    public bool CommitCandidate(TimeSpan maxAge, bool refused = false)
    {
        LapMark? lap;
        CarStateService? service;
        lock (_lock)
        {
            service = _car;
            if (_candidate is not { } c || DateTime.UtcNow - c.At > maxAge) { _candidate = null; return false; }
            lap = c.Lap;
            _checkpoint = c.Cp;
            NewCheckpoint(c.Session);
            _savedName = null;
            _rollingIssue = c.Issue;
            _carSnapshot = c.Car;
            // v0.19.14: the lap and the lap history of the press (when read) - also for a copy kept after a refused save
            // (after a refused save nothing else marked this checkpoint: the press's values, even when not readable)
            if (c.Lap != null || refused) _lapMark = c.Lap;
            if (c.History != null || refused) _historyMark = c.History;
            _candidate = null;
        }
        if (refused)
            service?.LapNote(lap == null ? "lap at the save (kept for the position restore): not readable (no lap count fix for this checkpoint)"
                                         : $"lap at the save (kept for the position restore): lap {lap.LapNumber}");
        return true;
    }

    public void DiscardCandidate() { lock (_lock) _candidate = null; }

    /// <summary>Ready to take copies: the build check passed for this LMU process.</summary>
    public bool ReadyFor(int pid) { lock (_lock) return _probedPid == pid && !_probeRunning && !_probeTransient && _probeProblem == null; }

    // ------------------------------------------------------------------ car state
    /// <summary>Learns where this LMU build keeps the car state, read-only, while the player drives (about once a second).</summary>
    private void StartCar(int pid)
    {
        lock (_lock)
        {
            if (_carLoop != null && _carPid == pid) return;
        }
        StopCar();
        var cts = new CancellationTokenSource();
        lock (_lock) { _carLoop = cts; _carPid = pid; }
        var token = cts.Token;
        Task.Run(async () =>
        {
            CarStateService? service = null;
            string? logged = null;
            try
            {
                while (!token.IsCancellationRequested)
                {
                    try
                    {
                        if (CarStateEnabled)
                        {
                            if (service == null)
                            {
                                service = new CarStateService(Offsets, CarDirectory, SeedFile);
                                lock (_lock) _car = service;
                            }
                            if (!Busy) service.Learn();
                            lock (_lock) _carProblem = null;
                        }
                    }
                    catch (Exception e) when (e is not OperationCanceledException)
                    {
                        string m = Clean(e.Message);
                        lock (_lock) _carProblem = m;
                        if (m != logged) { AppInfo.Log("Basic reset car state: " + m); logged = m; }
                        if (e is not GateException and not SharedMemoryException)
                        {
                            lock (_lock) if (_car == service) _car = null;
                            service?.Dispose();
                            service = null;
                            await Task.Delay(4000, token);
                        }
                    }
                    await Task.Delay(1000, token);
                }
            }
            catch (OperationCanceledException) { }
            finally
            {
                lock (_lock) if (_car == service) _car = null;
                service?.Dispose();
            }
        });
    }

    private void StopCar()
    {
        StopGuard();
        CancellationTokenSource? loop;
        lock (_lock) { loop = _carLoop; _carLoop = null; _carPid = 0; _carProblem = null; }
        loop?.Cancel();
    }

    /// <summary>Learning progress per value (grouped per axle set), for the Controls page and Copy log.</summary>
    public List<Dictionary<string, object?>> CarStatusView()
    {
        CarStateService? car;
        string? problem;
        lock (_lock) { car = _car; problem = _carProblem; }
        var rows = new List<Dictionary<string, object?>>();
        var status = car?.Learner?.Status();
        if (status == null)
        {
            rows.Add(new() { ["label"] = "Car state", ["status"] = problem ?? (CarStateEnabled ? "starts when you drive on track" : "off"), ["learned"] = false });
            return rows;
        }
        foreach (var group in status.GroupBy(s => s.Key.EndsWith("brake temperature") ? "Brake temperatures"
                     : s.Key.EndsWith("brake pressure") ? "Brake pressure" : s.Key.EndsWith("tyre pressure") ? "Tyre pressures" : s.Key.EndsWith("tyre wear") ? "Tyre wear" : char.ToUpper(s.Key[0]) + s.Key[1..]))
        {
            int learned = group.Count(g => g.Value == "learned"), total = group.Count();
            string text = learned == total ? "learned"
                : learned > 0 ? $"learned {learned} of {total}, " + group.First(g => g.Value != "learned").Value
                : group.First().Value;
            if (group.Key == "Pit limiter" && learned < total) text += " - switch the pit limiter on and off a few times while driving";
            if (group.Key == "Battery charge" && text == "waiting for the value to change") text = "no change seen yet (not used by cars without a hybrid)";
            rows.Add(new() { ["label"] = group.Key, ["status"] = text, ["learned"] = learned == total });
        }
        rows.Add(new() { ["label"] = "Tyre temperatures", ["status"] = "from the engine's tyre layout (checked at every save)", ["learned"] = true });
        bool gasKnown = car!.TyreGasKnown;
        rows.Add(new() { ["label"] = "Tyre pressures and rims", ["status"] = gasKnown ? "known for this LMU build" : "not known for this LMU build yet (not restored)", ["learned"] = gasKnown });
        return rows;
    }

    /// <summary>Learned locations per value (Copy log).</summary>
    public string CarLocations()
    {
        CarStateService? car;
        lock (_lock) car = _car;
        var learner = car?.Learner;
        if (learner == null) return "(car state not started)";
        var lines = CarQuantity.All.Where(q => learner.Learned(q.Id) != null)
            .Select(q => "  " + q.Label + ": " + string.Join(", ", learner.Learned(q.Id)!.Select(s => s.Describe()))).ToList();
        return lines.Count == 0 ? "  (nothing learned yet for " + learner.Vehicle + ")" : "  car: " + learner.Vehicle + "\n" + string.Join("\n", lines);
    }

    /// <summary>The places learned for the cars driven last (Copy log, also when LMU is closed): car, value, place.</summary>
    public static string CarFiles(int count = 3)
    {
        try
        {
            if (!Directory.Exists(CarDirectory)) return "  (no car learned yet)";
            var sb = new System.Text.StringBuilder();
            foreach (var f in new DirectoryInfo(CarDirectory).GetFiles("*.json").OrderByDescending(f => f.LastWriteTimeUtc).Take(count))
            {
                if (System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(f.FullName)) is not System.Text.Json.Nodes.JsonObject root) continue;
                sb.AppendLine($"  {root["vehicle"]?.GetValue<string>() ?? f.Name} (LMU {f.Name[..Math.Min(8, f.Name.Length)]}, {f.LastWriteTime:yyyy-MM-dd HH:mm})");
                foreach (var part in new[] { "quantities", "rejected" })
                    if (root[part] is System.Text.Json.Nodes.JsonObject list)
                        foreach (var (id, node) in list)
                            if (node is System.Text.Json.Nodes.JsonArray slots)
                                sb.AppendLine($"    {(part == "rejected" ? "does not hold - " : "")}{id}: " + string.Join(", ", slots.Select(x =>
                                    System.Text.Json.JsonSerializer.Deserialize<CarSlot>(x!.ToJsonString())!.Describe())));
            }
            return sb.Length > 0 ? sb.ToString().TrimEnd() : "  (no car learned yet)";
        }
        catch (Exception e) { return "  (could not be read: " + e.Message + ")"; }
    }

    /// <summary>The car values in a few words (fuel, virtual energy, battery, pit limiter, engine temperatures, brakes, tyres).</summary>
    private static string Brief(IEnumerable<string> labels)
    {
        var groups = labels.Select(l => l.Split(" (")[0]).Select(l =>
            l.Contains("brake") ? "brakes" : l.Contains("tyre") ? "tyres" : l is "water temperature" or "oil temperature" ? "engine temperatures"
            : l == "battery charge" ? "battery" : l).Distinct().ToList();
        string[] order = ["fuel", "virtual energy", "battery", "pit limiter", "engine temperatures", "brakes", "tyres"];
        return string.Join(", ", groups.OrderBy(g => Array.IndexOf(order, g) is var i && i >= 0 ? i : 99));
    }

    private static string Summarise(IEnumerable<string> labels)
    {
        var list = labels.Select(l => l.Contains("brake temperature") ? "brake temperatures" : l.Contains("brake pressure") ? "brake pressure" : l.Contains("tyre pressure") ? "tyre pressures" : l.Contains("tyre wear") ? "tyre wear"
                                    : l.Split(" (")[0]).Distinct().ToList();
        return string.Join(", ", list);
    }

    // ------------------------------------------------------------------ save / restore
    /// <param name="candidate">Keep it as a candidate (see CommitCandidate) instead of making it the checkpoint.</param>
    public async Task<Result> SaveAsync(bool candidate = false)
    {
        if (!await _one.WaitAsync(0)) return new(false, "A reset is already in progress.");
        try { return await Task.Run(() => Save(candidate)); }
        catch (Exception e) { return new(false, Clean(e.Message)); }
        finally { _one.Release(); }
    }

    private Result Save(bool candidate)
    {
        StopGuard();
        var menu = Menu();
        var navigation = menu.NavigationAsync().GetAwaiter().GetResult();
        if (navigation["state"]?["gameState"]?.GetValue<string>() != "GSTATE_DYN" ||
            navigation["loadingStatus"]?["loading"]?.GetValue<bool>() == true)
            return new(false, "Drive in an offline Practice session before saving.");
        string? gameSession = OfflineSession(navigation);
        // v0.24.2: the copy (read-only) also in the other offline sessions, for the exact restore after a pit visit or restart
        bool other = candidate && AllSessions && gameSession != null &&
                     System.Text.RegularExpressions.Regex.IsMatch(gameSession, "^(QUALIFY[1-4]|WARMUP|RACE[1-4])$");
        if (!other) menu.RequirePracticeAsync().GetAwaiter().GetResult();
        var offsets = SharedMemoryOffsets.Load(Path.Combine(Offsets, "shared-memory.json"));
        using var reader = new SharedMemoryReader(offsets);
        var result = new CaptureService(reader).Capture(CaptureService.QuickCaptureName);
        if (!result.Usable)
            return new(false, "Save rejected: this position can't be used as a checkpoint (" +
                              string.Join("; ", result.Target.Failures) + ").");
        var cp = result.Checkpoint;
        string? issue = RollingMotion.CaptureIssue(cp.LocalVelocityMetresPerSecond, cp.Gear);
        CarStateSnapshot? car = null;
        string carText = "";
        CarStateService? service;
        lock (_lock) service = _car;
        if (CarStateEnabled && service != null)
        {
            // like the full reset: damage can't be restored, so a damaged car can't be saved
            if (service.ReadTelemetry()?.DamageIssue is { } damage)
                return new(false, "Save rejected: " + damage + ". Repair the car in the pits before saving - the position restore can't undo damage.");
            try
            {
                car = service.Capture();
                var included = car.Included.ToList();
                carText = included.Count > 0 ? "Car state: " + Brief(included) + "." : "Car state: still being learned - drive a few laps.";
            }
            catch (Exception e) when (e is not OperationCanceledException) { carText = "Car state not saved (" + Clean(e.Message) + ")."; }
        }
        else if (CarStateEnabled) carText = "Car state: still connecting.";
        // v0.19.14: the copy for the position restore keeps the game's lap and LMU's fuel / VE lap history of this press,
        // so a copy the full reset refused (kept for the position restore only) gets its own, not the last checkpoint's
        LapMark? candidateLap = null;
        LapHistoryMark? candidateHistory = null;
        if (candidate)
        {
            CarStateService? lapService;
            lock (_lock) lapService = _car;
            candidateLap = lapService?.ReadLapMark();
            candidateHistory = lapService?.ReadLapHistory();
        }
        lock (_lock)
        {
            if (candidate) _candidate = (cp, issue, car, DateTime.UtcNow, candidateLap, candidateHistory, gameSession);
            else
            {
                _checkpoint = cp;
                NewCheckpoint(gameSession);
                _savedName = null;
                _rollingIssue = issue;
                _carSnapshot = car;
            }
        }
        LapEvent(candidate ? "save (copy for the position restore)" : "save (position restore)");
        if (!candidate) MarkLap();
        return new(true, issue == null ? "Checkpoint saved." : "Checkpoint saved - restores standing still here (" + issue + ").",
            cp.SpeedKmh, issue == null, carText.Length > 0 ? carText : null);
    }

    /// <summary>v0.14.5: the kept copy still belongs to what is driven now (same track, car and session) - checked before
    /// the exact restore after the pits, which has no track or session of its own. Null = matches.</summary>
    public string? CopyMismatch(bool otherSessionAllowed = false)
    {
        Checkpoint? cp;
        string? session;
        bool restarted;
        lock (_lock) { cp = _checkpoint; session = _checkpointSession; restarted = _restarted; }
        if (cp == null) return "no checkpoint";
        try
        {
            using var check = new SharedMemoryReader(SharedMemoryOffsets.Load(Path.Combine(Offsets, "shared-memory.json")));
            var now = check.Read();
            if (now == null) return "LMU's telemetry is not available";
            if (!string.Equals(now.TrackName, cp.TrackName, StringComparison.OrdinalIgnoreCase)) return "another track";
            if (!string.Equals(now.VehicleName, cp.VehicleName, StringComparison.OrdinalIgnoreCase)) return "another car";
            // v0.15.6: a saved checkpoint (kept on disk) comes from another session on purpose
            if (otherSessionAllowed) return null;
            // v0.24.2: after Restart Session the clock runs from 0 again; it is still the same session when its name is
            if (!restarted && cp.CapturedSimulationTime is double t && now.ElapsedTime + 1 < t) return "another session";
            if (restarted || !IsPractice(session))
            {
                string? current;
                try { current = OfflineSession(Menu().NavigationAsync().GetAwaiter().GetResult()); }
                catch (Exception e) when (e is not OutOfMemoryException) { return "LMU's session could not be checked: " + Clean(e.Message); }
                if (current == null || current != session) return "another session";
            }
            return null;
        }
        catch (Exception e) when (e is SharedMemoryException or IOException or InvalidDataException or UnauthorizedAccessException) { return "telemetry: " + e.Message; }
    }

    /// <param name="withSpeed">Restore speed and gear when the checkpoint allows it (setting).</param>
    /// <param name="afterPits">The car was rebuilt since the save (garage / setup change): check that it is still the same
    /// track, car and session, and give the new tyres the saved tyre temperatures.</param>
    public async Task<Result> RestoreAsync(bool withSpeed, Action<string>? progress = null, bool afterPits = false)
    {
        if (!await _one.WaitAsync(0)) return new(false, "A reset is already in progress.");
        try { return await Task.Run(() => Restore(withSpeed, progress, afterPits)); }
        catch (Exception e) { return new(false, Clean(e.Message)); }
        finally { _one.Release(); }
    }

    private Result Restore(bool withSpeed, Action<string>? progress, bool afterPits)
    {
        StopGuard();
        Checkpoint? cp;
        string? issue;
        bool motion;
        CarStateSnapshot? car;
        bool fromDisk;
        lock (_lock)
        {
            cp = _checkpoint;
            issue = _rollingIssue;
            motion = _motionSupported;
            car = CarStateEnabled ? _carSnapshot : null;
            fromDisk = _savedName != null;
        }
        if (cp == null) return new(false, "Save a checkpoint before restoring.");
        if (fromDisk)
        {
            // a saved checkpoint: any session, but this track and this car (the pose and the speed belong to the car)
            using var check = new SharedMemoryReader(SharedMemoryOffsets.Load(Path.Combine(Offsets, "shared-memory.json")));
            var now = check.Read();
            if (now == null) return new(false, "Drive on track first - the saved checkpoint is restored on track.");
            if (!string.Equals(now.TrackName, cp.TrackName, StringComparison.OrdinalIgnoreCase))
                return new(false, $"This saved checkpoint is for {cp.TrackName}; you are on {now.TrackName}.");
            if (!string.Equals(now.VehicleName, cp.VehicleName, StringComparison.OrdinalIgnoreCase))
                return new(false, $"This saved checkpoint was made with {cp.VehicleName}; you are driving {now.VehicleName}.");
            afterPits = true;                // another car object than at the save: the new tyres get the saved state
        }
        else if (afterPits)
        {
            using var check = new SharedMemoryReader(SharedMemoryOffsets.Load(Path.Combine(Offsets, "shared-memory.json")));
            var now = check.Read();
            if (now == null) return new(false, "Drive out of the garage first - the checkpoint is restored on track.");
            if (!string.Equals(now.TrackName, cp.TrackName, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(now.VehicleName, cp.VehicleName, StringComparison.OrdinalIgnoreCase) ||
                (cp.CapturedSimulationTime is double t && now.ElapsedTime + 1 < t))
            {
                DropCheckpoint();
                return new(false, "The checkpoint from before the pits belongs to another session, track or car. Save a new checkpoint.");
            }
        }
        var menu = Menu();
        menu.RequirePracticeAsync().GetAwaiter().GetResult();
        var session = GameSession.Attach(Offsets, forWriting: true);
        SharedMemoryReader? carTelemetry = null;
        bool guarded = false;                // the session and the telemetry reader went to the guard (it disposes them)
        try
        {
            var live = new LiveStateReader(session);
            if (live.ReadControlOwner(live.ResolveSlotIndex()) != 0)
                return new(false, "Drive out of the garage first - the restore works on track.");

            bool rolling = withSpeed && issue == null && motion;
            if (rolling)
            {
                try
                {
                    using var reader = new SharedMemoryReader(SharedMemoryOffsets.Load(Path.Combine(Offsets, "shared-memory.json")));
                    var identity = SessionIdentity.RequireKnown(SessionIdentity.From(reader));
                    RollingMotion.RequireEligible(cp, session.Offsets.Motion != null, identity);
                }
                catch (Exception e) when (e is GateException or CheckpointException or SharedMemoryException)
                {
                    rolling = false;                 // e.g. not a straight: restore standing still instead
                    progress?.Invoke("Restoring standing still: " + Clean(e.Message));
                }
            }
            carTelemetry = car != null ? new SharedMemoryReader(SharedMemoryOffsets.Load(Path.Combine(Offsets, "shared-memory.json"))) : null;
            var carRestore = car != null ? new CarStateRestore(session, car, carTelemetry!, newTyres: true) : null;
            LapEvent("restore starts (position restore)", now: true);
            var lapUndo = fromDisk ? null : FixLapsBefore(session);
            DirectResetResult reset;
            try
            {
                reset = DirectReset.Restore(session, cp, Offsets, menu, rolling, m => progress?.Invoke(m), CancellationToken.None, carRestore,
                    requireReleasedControls: RequireReleasedControls, beforeResume: BeforeResume);
            }
            catch
            {
                if (lapUndo != null) UndoLaps(session, lapUndo);
                throw;
            }
            if (reset.Timing.Length > 0) AppInfo.Log("Position restore: " + reset.Timing + ".");
            LapEvent("restore done (position restore)", now: true);
            if (!fromDisk) FixLaps(session);
            double? kmh = reset.Motion?.ObservedSpeedKmh;
            string head = rolling ? "Restored with speed and gear." : "Restored (standing still).";
            string text = "";
            if (carRestore != null)
            {
                var problems = carRestore.CheckTelemetry();
                if (carRestore.Restored.Count > 0) text += " Car state: " + Brief(carRestore.Restored) + ".";
                if (carRestore.Confirmed.Count > 0) text += " Confirmed by the telemetry: " + Summarise(carRestore.Confirmed) + ".";
                var skipped = carRestore.Skipped.Where(s => !s.Contains("not learned yet")).ToList();
                if (skipped.Count > 0) text += " Not restored: " + string.Join("; ", skipped) + ".";
                // values learned only after this checkpoint was saved: a new save includes them
                CarStateService? service;
                lock (_lock) service = _car;
                var later = carRestore.Skipped.Where(s => s.EndsWith(" (not learned yet)"))
                    .Select(s => s[..^" (not learned yet)".Length])
                    .Where(label => CarQuantity.All.FirstOrDefault(x => x.Label == label) is { } quantity && service?.Learner?.Learned(quantity.Id) != null)
                    .ToList();
                if (later.Count > 0) text += " Not in this checkpoint yet (learned after it was saved): " + Summarise(later) + " - save a new checkpoint to include them.";
                // values still being learned (and reported by this car): say so, so a missing value is not a surprise
                var status = service?.Learner?.Status();
                var learning = carRestore.Skipped.Where(s => s.EndsWith(" (not learned yet)"))
                    .Select(s => s[..^" (not learned yet)".Length])
                    .Where(label => !later.Contains(label) && status != null && status.TryGetValue(label, out var st) &&
                                    st != "learned" && st != "not reported by this car" && st != "waiting for the value to change")
                    .ToList();
                if (learning.Count > 0) text += " Still being learned, so not restored yet: " + Summarise(learning) + " (see Restore).";
                if (problems.Count > 0)
                {
                    text += " Check: " + string.Join("; ", problems) + ".";
                    AppInfo.Log("Basic reset car state check: " + string.Join("; ", problems));
                }
                if (car!.Telemetry.DamageIssue == null && carTelemetry!.ReadCar()?.DamageIssue is { } damage)
                    text += " Damage since the save stays (" + damage + ") - repair it in the pits.";
                if (carRestore.Restored.Count > 0)
                {
                    StartGuard(session, carTelemetry!, carRestore, car!.Telemetry.VehicleName, afterPits || carRestore.CarRebuilt);
                    guarded = true;
                }
            }
            return new(true, head, kmh, rolling, text.Length > 0 ? text.Trim() : null);
        }
        finally
        {
            if (!guarded) { carTelemetry?.Dispose(); session.Dispose(); }
        }
    }

    // ------------------------------------------------------------------ saved checkpoints (v0.10.1)
    // A checkpoint kept on disk: the pose, speed and gear (Inactive Reset's checkpoint file) and, next to it, the car
    // state (<name>.carstate, only usable with the same LMU build and car). Restored as a position restore, in any later
    // session on the same track with the same car.

    public static string SavedRoot => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppInfo.Name, "saved-checkpoints");

    /// <summary>v0.15.6: the file of the checkpoint kept last / loaded last (for Sector's exact copy next to it).</summary>
    public string? LastKeptPath { get; private set; }
    public string? LastUsedPath { get; private set; }

    /// <summary>The name of the saved checkpoint in use, or null.</summary>
    public string? SavedName { get { lock (_lock) return _savedName; } }

    /// <summary>Track and car driven right now (LMU's shared memory), or null.</summary>
    public (string Track, string Vehicle)? CurrentCar()
    {
        try
        {
            using var reader = new SharedMemoryReader(SharedMemoryOffsets.Load(Path.Combine(Offsets, "shared-memory.json")));
            return reader.Read() is { } now && !string.IsNullOrEmpty(now.TrackName) ? (now.TrackName, now.VehicleName) : null;
        }
        catch (Exception) { return null; }          // LMU not running, or the layout not copied yet
    }

    /// <summary>Keeps the current checkpoint (with its car state) on disk under a name.</summary>
    public Result Keep(string name)
    {
        Checkpoint? cp;
        CarStateSnapshot? car;
        lock (_lock) { cp = _checkpoint; car = _carSnapshot; }
        if (cp == null) return new(false, "There is no checkpoint to keep yet - save one on track first.");
        var invalid = Path.GetInvalidFileNameChars();
        name = new string(name.Trim().Select(c => invalid.Contains(c) ? '-' : c).ToArray()).Trim(' ', '.');
        if (name.Length == 0) name = cp.TrackName + " " + DateTime.Now.ToString("yyyy-MM-dd HH.mm");
        if (name.Length > 80) name = name[..80].Trim(' ', '.');
        string? path = null;
        for (int n = 1; n < 100 && path == null; n++)
        {
            var copy = new Checkpoint
            {
                Name = n == 1 ? name : $"{name} ({n})", TrackName = cp.TrackName, VehicleName = cp.VehicleName, Pose = cp.Pose,
                CapturedUtc = cp.CapturedUtc ?? DateTimeOffset.UtcNow, CapturedSimulationTime = cp.CapturedSimulationTime,
                LapDistance = cp.LapDistance, Gear = cp.Gear, Tyres = cp.Tyres, LocalVelocityMetresPerSecond = cp.LocalVelocityMetresPerSecond,
                Restoration = cp.Restoration, ExecutableSha256 = ResetRuntime.CurrentExeHash ?? cp.ExecutableSha256,
            };
            try { path = CaptureService.Save(copy, SavedRoot); }
            catch (CheckpointException e) when (e.Message.Contains("already exists", StringComparison.Ordinal)) { }
            catch (CheckpointException e) { return new(false, "The checkpoint could not be kept: " + Clean(e.Message)); }
        }
        if (path == null) return new(false, "There are too many saved checkpoints with that name - choose another name.");
        string carText = "";
        CarStateService? service;
        lock (_lock) service = _car;
        if (car != null && service != null)
        {
            try
            {
                File.WriteAllText(Path.ChangeExtension(path, ".carstate"), car.ToJson(service.ExecutableSha256));
                carText = " With its car state (" + Brief(car.Included) + ").";
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
            { carText = " Without its car state (" + e.Message + ")."; }
        }
        else if (car == null) carText = " Without car state (none was saved with this checkpoint).";
        string kept = Path.GetFileNameWithoutExtension(path);
        lock (_lock) { if (_checkpoint == cp) _savedName = kept; LastKeptPath = path; }
        return new(true, $"Checkpoint kept as “{kept}”.{carText}");
    }

    /// <summary>Every saved checkpoint (newest first), with whether it can be used with the car driven now.</summary>
    public List<Dictionary<string, object?>> SavedList()
    {
        var current = CurrentCar();
        var list = new List<(DateTimeOffset At, Dictionary<string, object?> Row)>();
        foreach (var cp in Checkpoint.LoadAll(SavedRoot))
        {
            if (cp.SourcePath == null) continue;
            var at = cp.CapturedUtc ?? new DateTimeOffset(File.GetLastWriteTimeUtc(cp.SourcePath));
            bool track = current is { } c1 && string.Equals(c1.Track, cp.TrackName, StringComparison.OrdinalIgnoreCase);
            bool sameCar = current is { } c2 && track && string.Equals(c2.Vehicle, cp.VehicleName, StringComparison.OrdinalIgnoreCase);
            list.Add((at, new Dictionary<string, object?>
            {
                ["id"] = Path.GetRelativePath(SavedRoot, cp.SourcePath).Replace('\\', '/'), ["name"] = cp.Name,
                ["track"] = cp.TrackName, ["car"] = cp.VehicleName, ["speed_kmh"] = cp.SpeedKmh,
                ["saved"] = at.ToUnixTimeSeconds(), ["car_state"] = File.Exists(Path.ChangeExtension(cp.SourcePath, ".carstate")),
                ["exact"] = File.Exists(Path.ChangeExtension(cp.SourcePath, ".sector")),
                ["this_track"] = track, ["usable"] = sameCar,
            }));
        }
        return list.OrderByDescending(x => x.At).Select(x => x.Row).ToList();
    }

    private static string SavedPath(string id)
    {
        var root = Path.GetFullPath(SavedRoot);
        var path = Path.GetFullPath(Path.Combine(root, id.Replace('/', Path.DirectorySeparatorChar)));
        if (!path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ||
            !path.EndsWith(".json", StringComparison.OrdinalIgnoreCase) || !File.Exists(path))
            throw new UserError("That saved checkpoint no longer exists.");
        return path;
    }

    /// <summary>Makes a saved checkpoint the current one (this track and car only). Message for the user, or a refusal.</summary>
    public Result UseSaved(string id)
    {
        var path = SavedPath(id);
        Checkpoint cp;
        try { cp = Checkpoint.Load(path); }
        catch (Exception e) when (e is IOException or System.Text.Json.JsonException or CheckpointException or KeyNotFoundException or InvalidOperationException)
        { return new(false, "This saved checkpoint can't be read: " + Clean(e.Message)); }
        if (CurrentCar() is not { } now) return new(false, "Drive on track first - a saved checkpoint is loaded for the car you are driving.");
        // v0.19.6: never a checkpoint from another LMU version (its car state would not come back - tyre pressures, rims)
        if (ResetRuntime.CurrentExeHash is not { } exeNow || !string.Equals(SavedVersion(cp), exeNow, StringComparison.OrdinalIgnoreCase))
            return new(false, "This checkpoint was saved on another LMU version, so its tyre pressures, rims and fuel can't be restored. Save a new checkpoint.");
        if (!string.Equals(now.Track, cp.TrackName, StringComparison.OrdinalIgnoreCase))
            return new(false, $"This checkpoint is for {cp.TrackName}; you are on {now.Track}.");
        if (!string.Equals(now.Vehicle, cp.VehicleName, StringComparison.OrdinalIgnoreCase))
            return new(false, $"This checkpoint was made with {cp.VehicleName}; you are driving {now.Vehicle}.");
        CarStateSnapshot? car = null;
        string carText = " Without car state (none was kept).";
        var carFile = Path.ChangeExtension(path, ".carstate");
        CarStateService? service;
        lock (_lock) service = _car;
        if (File.Exists(carFile) && CarStateEnabled)
        {
            if (service == null) carText = " Without car state (the app is still connecting to the car - load it again in a moment).";
            else
            {
                car = CarStateSnapshot.FromJson(File.ReadAllText(carFile), service.ExecutableSha256, cp.VehicleName, out var why);
                carText = car != null ? " With its car state (" + Brief(car.Included) + ")." : " Without car state (" + why + ").";
            }
        }
        string? issue = RollingMotion.CaptureIssue(cp.LocalVelocityMetresPerSecond, cp.Gear);
        lock (_lock)
        {
            _checkpoint = cp;
            _rollingIssue = issue;
            _carSnapshot = car;
            _candidate = null;
            _savedName = cp.Name;
            _lapMark = null;
            _historyMark = null;
            NewCheckpoint(null);
            LastUsedPath = path;
        }
        return new(true, $"“{cp.Name}” loaded.{carText}", cp.SpeedKmh, issue == null);
    }

    /// <summary>v0.19.6: the LMU version (executable SHA-256) a saved checkpoint was kept on: from the checkpoint itself,
    /// else its car state, else its exact copy; null when none of them says (kept before 0.19.6 without either).</summary>
    private static string? SavedVersion(Checkpoint cp)
    {
        if (!string.IsNullOrEmpty(cp.ExecutableSha256)) return cp.ExecutableSha256;
        if (cp.SourcePath == null) return null;
        var carFile = Path.ChangeExtension(cp.SourcePath, ".carstate");
        if (File.Exists(carFile))
            try
            {
                if (System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(carFile))?["exe_sha256"]?.GetValue<string>() is { Length: > 0 } h) return h;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidOperationException) { }
        var sectorFile = Path.ChangeExtension(cp.SourcePath, ".sector");
        return File.Exists(sectorFile) ? SectorSaved.ExeOf(sectorFile) : null;
    }

    /// <summary>v0.19.6: deletes every saved checkpoint that was not kept on this LMU version (and those that don't say
    /// which version they were kept on): after a game update their car state - tyre pressures, rims, fuel - would not be
    /// restored, and a driver might not notice. Returns how many were deleted.</summary>
    public static int DeleteSavedFromOtherVersions(string exeSha256)
    {
        if (string.IsNullOrEmpty(exeSha256) || !Directory.Exists(SavedRoot)) return 0;
        int deleted = 0;
        foreach (var cp in Checkpoint.LoadAll(SavedRoot))
        {
            if (cp.SourcePath == null) continue;
            if (string.Equals(SavedVersion(cp), exeSha256, StringComparison.OrdinalIgnoreCase)) continue;
            try
            {
                DeleteFiles(cp.SourcePath);
                deleted++;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            { AppInfo.Log($"Saved checkpoint from another LMU version not deleted ({Path.GetFileName(cp.SourcePath)}): {e.Message}"); }
        }
        if (deleted > 0) AppInfo.Log($"Deleted {deleted} saved checkpoint(s) kept on another LMU version (LMU {exeSha256[..Math.Min(8, exeSha256.Length)]} now).");
        return deleted;
    }

    public void DeleteSaved(string id) => DeleteFiles(SavedPath(id));

    private static void DeleteFiles(string path)
    {
        File.Delete(path);
        var carFile = Path.ChangeExtension(path, ".carstate");
        if (File.Exists(carFile)) File.Delete(carFile);
        var sectorFile = Path.ChangeExtension(path, ".sector");
        if (File.Exists(sectorFile)) File.Delete(sectorFile);
        var dir = Path.GetDirectoryName(path);
        if (dir != null && Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir);
    }

    // ------------------------------------------------------------------ after the restore (Active Reset patch 19, v0.10.1)
    private CancellationTokenSource? _guardStop;
    private Task? _guard;

    /// <summary>Messages for the activity list from work that ends after the save / restore result (the guard).</summary>
    public Action<string>? Notice { get; set; }

    /// <summary>Watches the restored car values for a few seconds after the restore (CarStateRestore.Guard): puts back a
    /// value LMU set again right after the restore, and lets the learner look again for a value whose places do not hold.</summary>
    private void StartGuard(GameSession session, SharedMemoryReader telemetry, CarStateRestore restore, string vehicle, bool afterPits)
    {
        var stop = new CancellationTokenSource();
        CarStateService? service;
        lock (_lock) service = _car;
        // v0.12.3: the tyre gas is watched on its own (LMU may set it again right after the pits)
        var gasTask = Task.Run(() =>
        {
            try
            {
                var lines = restore.GuardGas(TimeSpan.FromSeconds(4.5), stop.Token);
                File.AppendAllText(CarLogFile, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} restore{(afterPits ? " after the pits" : "")}: " + string.Join("\n", lines) + "\n");
            }
            catch (Exception e) when (e is not OutOfMemoryException) { AppInfo.Log("Basic reset tyre gas: " + e.Message); }
        });
        var task = Task.Run(() =>
        {
            try
            {
                var (putBack, notHolding) = restore.Guard(TimeSpan.FromSeconds(8), stop.Token);
                if (putBack.Count > 0)
                {
                    AppInfo.Log("Basic reset car state: put back after the restore" + (afterPits ? " (after the pits)" : "") + ": " + string.Join(", ", putBack));
                    Notice?.Invoke("Car state: " + Summarise(putBack) + " put back - LMU changed it again just after the restore.");
                }
                foreach (var (id, label, slots) in notHolding)
                {
                    AppInfo.Log($"Basic reset car state: {label} did not hold at {string.Join(", ", slots.Select(s => s.Describe()))}" + (afterPits ? " (after the pits)" : ""));
                    // only an on-track restore counts: right after the garage LMU may still be setting the car up
                    var learner = service?.Learner;
                    if (!afterPits && learner != null && learner.Vehicle == vehicle && learner.ReportNotHolding(id, slots))
                        Notice?.Invoke($"Car state: {label} did not stay at the restored value. The app now looks for the place where LMU really keeps it (see Controls).");
                }
            }
            catch (Exception e) { AppInfo.Log("Basic reset car state guard: " + Clean(e.Message)); }
            finally
            {
                try { gasTask.Wait(6000); } catch (AggregateException) { }      // it reads the same session
                telemetry.Dispose();
                session.Dispose();
                stop.Dispose();
            }
        });
        lock (_lock) { _guardStop = stop; _guard = task; }
    }

    /// <summary>Ends the guard of the last restore before anything else touches the car (a new save or restore).</summary>
    private void StopGuard()
    {
        Task? task;
        lock (_lock)
        {
            try { _guardStop?.Cancel(); } catch (ObjectDisposedException) { }
            task = _guard;
            _guardStop = null;
            _guard = null;
        }
        try { task?.Wait(TimeSpan.FromSeconds(2)); } catch (AggregateException) { }
    }

    /// <summary>The engine's messages, slightly shortened for the app.</summary>
    private static string Clean(string message)
    {
        string m = message.Trim();
        if (m.StartsWith("LMU API discovery:", StringComparison.Ordinal)) m = "LMU's menu interface was not recognised - " + m[18..].Trim();
        m = m.Replace("retry the teleport", "try again", StringComparison.OrdinalIgnoreCase)
             .Replace("practice tools", "Active Reset", StringComparison.OrdinalIgnoreCase);
        return m.Length > 900 ? m[..900] + "…" : m;
    }
}
