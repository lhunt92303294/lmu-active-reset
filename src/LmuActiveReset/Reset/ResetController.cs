// LMU Active Reset - (c) 2026 anonymous developer.
// The session protocol (heartbeat / status.json / command.json / stop) and the admission rules follow Sector's desktop
// runtime (MIT, illandiii), so the unchanged Sector reset listener can be used. The listener itself repeats every safety
// check (game build, offline Practice, EAC, module hash) before it touches the game.
using System.Diagnostics;
using System.Net.Http;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace LmuActiveReset.Reset;

public sealed class ResetController : IDisposable
{
    public const string EacMessage =
        "Easy Anti-Cheat detected. Save / Restore and their buttons are disabled. Close LMU, then use Open LMU without EAC " +
        "and start an offline session. The report tools keep working.";

    private static readonly HttpClient Http = new(new HttpClientHandler { UseProxy = false }) { Timeout = TimeSpan.FromMilliseconds(800) };

    private readonly object _lock = new();
    private readonly ResetSettings _settings;
    private readonly WheelButtons _wheel;
    private readonly AttemptTracker _attempts;
    private string? _lastReportId;
    private bool _hadCheckpoint;
    private readonly Timer? _timer;
    private int _ticking;

    private JsonObject _state = new();
    private readonly List<Dictionary<string, object?>> _events = new();
    private Process? _child;
    private string? _session;
    private StreamWriter? _log;
    private long _sequence = -1;
    private DateTime _nextSoundSync = DateTime.MinValue;
    private bool _eacBlocked, _stopping;
    private string? _blockedIdentity;
    private DateTime _nextDiscovery = DateTime.MinValue, _nextHeartbeat = DateTime.MinValue;
    private PendingRequest? _request;
    private string? _lastCaptureNote;

    // Basic reset (Inactive Reset's engine) on LMU builds that Sector's module does not support
    private readonly BasicReset _basic = new();
    private SetupCheck? _setupCheck;                           // v0.20.4 (test): setup values after the pits (read-only)
    private SetupCheck Setup => _setupCheck ??= new SetupCheck(n => _basic.ReadPhysicsBlock(n));
    // v0.16.0: no restore of a car that lost a wheel or part, or with damage the restore can't undo
    private readonly DamageGuard _damage = new(() => BasicReset.SharedMemoryLayout,
                                               () => ResetRuntime.SelectedPack is not { } p || p.Bodywork);
    private readonly ResumeHold _hold;                    // v0.24.0: the pause after a restore
    private readonly PitProbe _pitProbe = new();          // v0.12.0-test: the read-only pit test

    /// <summary>Read-only scan of an LMU build Basic reset could not recognise (for Copy log), or null.</summary>
    public string? BasicBuildScan => _basic.BuildScanText;
    /// <summary>v0.21.0: for the Launch page - LMU's menu interface and whether LMU runs.</summary>
    public InactiveReset.Core.LmuSessionClient LaunchMenu() => _basic.LaunchClient();
    public bool LmuRunning { get { lock (_lock) return _gameRunning; } }
    /// <summary>v0.22.8: LMU runs with Easy Anti-Cheat (the reset can't work then).</summary>
    public bool LmuWithEac { get { lock (_lock) return _gameRunning && _gameEac; } }
    /// <summary>v0.22.8: why Open LMU failed, or null while it is still trying or when it worked.</summary>
    public string? LaunchProblem { get { lock (_lock) return !_launching && !_gameRunning && _launchError.Length > 0 ? _launchError : null; } }
    public string? LmuFolder => _settings.LmuFolder;
    private string? _engine;                 // "sector", "basic" or null (no LMU yet)
    private int _enginePid;
    private Timer? _keyTimer;
    private bool _saveDown, _restoreDown;

    // "through the pits" (full reset): a Basic-reset copy of each checkpoint, taken at the same moment as the full
    // reset's save. LMU rebuilds the car when you leave the garage (setup change), which ends the full reset's
    // checkpoint; the copy then puts the car back with Basic reset (position, direction, speed, gear, car state).
    private bool _pitCopy;                   // a confirmed copy for the current full-reset checkpoint exists
    // v0.13.3: Sector refused a save (e.g. 93008) while it had no checkpoint: the copy taken at that press is kept as a
    // position-restore checkpoint instead. _pitFallback = waiting for that copy, _pitFallbackActive = the copy in use is one.
    private bool _pitFallback, _pitFallbackActive;
    // v0.14.0: the carry section's sequence that belongs to the current checkpoint (-1 = none: Sector's original module,
    // a position-restore-only save or a loaded checkpoint)
    private long _carrySeq = -1;
    private bool _pitBusy;                   // a restore from the copy is running (the full reset is stopped meanwhile)
    private int _pitSaveId, _pitConfirmedId = -1;
    private bool _pitInFlight;
    private DateTime _pitSaveAt = DateTime.MinValue;
    private long _seqKnown = -1;             // v0.20.3: the newest carry sequence the app paired (a new save's copy is newer)
    private bool _pitFlagOn;
    private string? _pitLastNote;
    private static readonly TimeSpan PitPairing = TimeSpan.FromSeconds(5);
    private bool _savedInUse;                // a saved checkpoint was loaded: Restore uses the copy, whatever the setting
    private bool _savedExact;                // v0.15.6: ... with Sector's exact copy loaded into the carry section
    private long _keptExactSeq = -1;         // v0.15.8: the current checkpoint was kept with Sector's exact copy (carry sequence)

    // launcher
    private bool _gameRunning, _gameEac, _launching;
    private string _launchError = "";
    private string? _launchStage;            // what Open LMU without EAC is doing right now (shown on the button card)
    private DateTime _launchDeadline;
    private int _gameCount;

    private sealed class PendingRequest
    {
        public string Id = "";
        public string File = "";
        public readonly TaskCompletionSource<Dictionary<string, object?>> Done = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public DateTime Deadline;
    }

    public ResetController()
    {
        _settings = ResetSettings.Load();
        _basic.CarStateEnabled = _settings.BasicCarState;
        _basic.RequireReleasedControls = _settings.BasicRequireReleased;
        _basic.LapFixEnabled = _settings.LapFix;
        _basic.AllSessions = _settings.AllSessions;
        _damage.SessionRestarted = _basic.NoteSessionRestart;
        Sounds.UseCountdown(_settings.PauseSoundStyle);
        _hold = new ResumeHold(() => !_eacBlocked, PauseMenuOpen, name => { if (_settings.PauseSound) Sounds.Play(name); }, HoldChanged)
        { Seconds = _settings.PauseSeconds };
        _basic.BeforeResume = _hold.InsideRestore;
        ResetRuntime.PreferOwnModule = _settings.ExactAfterPits;
        PackImport.InstallBundled();   // v0.15.1: the build packs that come with this version
        _basic.Notice = m => Note(m, "info");
        try { _settings.Save(); } catch (Exception e) { AppInfo.Log("reset settings: " + e.Message); }
        ResetState();
        _attempts = new AttemptTracker(_settings.FinishM);
        _wheel = new WheelButtons
        {
            SaveBinding = () => _settings.SaveButton,
            RestoreBinding = () => _settings.RestoreButton,
        };
        _wheel.Pressed = action => Task.Run(async () =>
        {
            var r = await RequestReset(action);
            if (r.TryGetValue("ok", out var ok) && ok is false) Note("Wheel button: " + (r.GetValueOrDefault("error") ?? "rejected"), "rejected");
        });
        _wheel.Captured = (action, binding) =>
        {
            lock (_lock)
            {
                if (binding == null) { _lastCaptureNote = "No button was pressed within 10 seconds."; return; }
                var other = action == "save" ? _settings.RestoreButton : _settings.SaveButton;
                if (other != null && other.Device == binding.Device && other.Button == binding.Button)
                {
                    _lastCaptureNote = "That button is already used for the other action.";
                    return;
                }
                if (action == "save") _settings.SaveButton = binding; else _settings.RestoreButton = binding;
                _lastCaptureNote = null;
                SaveSettings();
            }
        };
        _timer = new Timer(_ => Tick(), null, 250, 250);
        _ = Task.Run(WatchControl);
    }

    // ================================================================ state
    private void ResetState()
    {
        _state = new JsonObject
        {
            ["phase"] = "idle", ["message"] = "", ["checkpoint"] = false, ["saved_speed_kmh"] = null, ["saved_at"] = null,
            ["restore_count"] = 0, ["reset_action"] = 0,
        };
    }

    private static bool IsTrue(JsonNode? n) => n is JsonValue v && v.TryGetValue(out bool b) && b;

    private static string? Str(JsonNode? n) => n is JsonValue v && v.TryGetValue(out string? s) ? s : null;

    /// <summary>Merge a status change (Sector's publish rules: EAC wins, no checkpoint = no checkpoint details).</summary>
    /// <summary>The listener refuses to connect when LMU still holds a reset module that was not shut down (Sector connected
    /// at the same time, a second listener, or a connection that was cut off). Only an LMU restart clears it.</summary>
    public const string DirtyModuleMessage = "Restart LMU - an old reset connection is still open.";
    public const string DirtyModuleDetail =
        "LMU still holds a reset connection that was not closed properly: from the Sector app, a second copy of the app or a " +
        "connection that was cut off (app force-closed, crash, PC asleep). Only an LMU restart clears it.";

    private static string? Friendly(string? msg) =>
        msg != null && (msg.Contains("not cleanly stopped", StringComparison.OrdinalIgnoreCase) || msg.StartsWith("Module not cleanly", StringComparison.Ordinal))
            ? DirtyModuleMessage : msg;

    private void Publish(JsonObject patch)
    {
        if (patch["message"] is JsonValue mv && mv.TryGetValue(out string? raw) && Friendly(raw) is string nice && nice != raw)
        {
            patch["message"] = nice;
            patch["readiness"] = DirtyModuleDetail;
            patch["restart_lmu"] = true;
        }
        lock (_lock)
        {
            string? oldMsg = Str(_state["message"]);
            if (Str(patch["blocked_reason"]) == "eac") _eacBlocked = true;
            foreach (var (k, v) in patch) _state[k] = v?.DeepClone();
            if (_eacBlocked)
            {
                _state["phase"] = "blocked";
                _state["blocked_reason"] = "eac";
                _state["reset_action"] = 0;
                _state["checkpoint"] = false;
                _state["message"] = EacMessage;
            }
            if (!IsTrue(_state["checkpoint"]))
            {
                _state["checkpoint"] = false;
                _state["saved_speed_kmh"] = null;
                _state["saved_at"] = null;
                _state["restore_count"] = 0;
            }
            string? msg = Str(_state["message"]);
            if (msg != oldMsg && !patch.ContainsKey("detail")) _state["detail"] = null;      // details belong to their message
            if (!string.IsNullOrEmpty(msg) && msg != oldMsg)
                AddEvent(msg, Str(_state["last_event"]) is string ev && patch.ContainsKey("last_event") ? ev : Str(_state["phase"]) ?? "",
                    Str(_state["detail"]));
        }
    }

    private void Publish(string phase, string message, bool clearCheckpoint = false)
    {
        var p = new JsonObject { ["phase"] = phase, ["message"] = message };
        if (clearCheckpoint) p["checkpoint"] = false;
        Publish(p);
    }

    private void AddEvent(string message, string kind, string? detail = null)
    {
        _events.Insert(0, new Dictionary<string, object?>
        {
            ["t"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), ["message"] = message, ["kind"] = kind, ["detail"] = detail,
        });
        if (_events.Count > 40) _events.RemoveAt(_events.Count - 1);
    }

    private void Note(string message, string kind)
    {
        lock (_lock) AddEvent(message, kind);
        if (kind == "rejected") Flash("rejected");
    }

    // ================================================================ status overlay
    private string? _flashKind;
    private DateTime _flashAt;
    private bool _overlayMove;             // "Move overlay" toggle: shown (also without LMU) and draggable, even when locked

    /// <summary>Short highlight on the overlay after a save, a restore or a rejected press.</summary>
    private void Flash(string kind)
    {
        lock (_lock)
        {
            _flashKind = kind;
            _flashAt = DateTime.UtcNow;
        }
    }

    /// <summary>What the overlay window shows (read several times a second).</summary>
    public sealed class OverlaySnapshot
    {
        public bool Visible, Locked, Checkpoint, GameRunning, Preview, Basic;
        public string Phase = "off";
        public int Restores;
        public double? SavedKmh;
        public string? Flash;
        public double FlashAgeMs = double.MaxValue;
        public double Scale = 1, Opacity = 0.72;
        public double? X, Y;
        public double? Countdown;              // v0.24.0: seconds until LMU goes on after a restore
        public bool MenuOpen;                  // ... which waits for LMU's pause menu to close
        public bool JustResumed;
    }

    public OverlaySnapshot Overlay()
    {
        lock (_lock)
        {
            var now = DateTime.UtcNow;
            bool preview = _overlayMove;
            // v0.24.0: LMU reports the pause after a restore as a pause: that is not a menu
            double? countdown = _hold.Remaining;
            bool resumed = countdown == null && (now - _hold.EndedAt).TotalMilliseconds < 700;
            bool afterHold = countdown != null || (now - _hold.EndedAt).TotalSeconds < 5;
            string? offTrack = _settings.OverlayHideOffTrack && !afterHold ? _telemetry.OffTrack() : null;     // in the pits / menus
            var o = new OverlaySnapshot
            {
                Preview = preview,
                Countdown = countdown, MenuOpen = _hold.MenuOpen, JustResumed = resumed,
                Visible = preview || (_settings.Overlay && (countdown != null || resumed)) || (_settings.Enabled && _settings.Overlay && (!_settings.OverlayAutoHide || _gameRunning) && offTrack == null),
                Locked = (_settings.OverlayLock || countdown != null) && !preview,
                Phase = _settings.Enabled ? Str(_state["phase"]) ?? "idle" : "off",
                Checkpoint = IsTrue(_state["checkpoint"]) || IsTrue(_state["pit_checkpoint"]),
                GameRunning = _gameRunning,
                Basic = _engine == "basic" || (IsTrue(_state["pit_checkpoint"]) && !IsTrue(_state["checkpoint"])),
                Restores = _state["restore_count"] is JsonValue rc && rc.TryGetValue(out int n) ? n : 0,
                SavedKmh = _state["saved_speed_kmh"] is JsonValue sv && sv.TryGetValue(out double kmh) ? kmh : null,
                Flash = _flashKind,
                FlashAgeMs = _flashKind == null ? double.MaxValue : (now - _flashAt).TotalMilliseconds,
                Scale = _settings.OverlayScale, Opacity = _settings.OverlayOpacity,
                X = _settings.OverlayX, Y = _settings.OverlayY,
            };
            if (o.Phase == "active" && _eacBlocked) o.Phase = "blocked";
            return o;
        }
    }

    /// <summary>Overlay settings from the app (only the keys that are sent change).</summary>
    public void SetOverlay(System.Text.Json.Nodes.JsonObject b)
    {
        lock (_lock)
        {
            if (b["show"] is JsonValue a && a.TryGetValue(out bool show)) _settings.Overlay = show;
            if (b["auto_hide"] is JsonValue h && h.TryGetValue(out bool ah)) _settings.OverlayAutoHide = ah;
            if (b["lock"] is JsonValue l && l.TryGetValue(out bool lk)) _settings.OverlayLock = lk;
            if (b["hide_off_track"] is JsonValue ho && ho.TryGetValue(out bool hideOff)) _settings.OverlayHideOffTrack = hideOff;
            if (b["scale"] is JsonValue sc && sc.TryGetValue(out double scale)) _settings.OverlayScale = ResetSettings.ClampScale(scale);
            if (b["opacity"] is JsonValue op && op.TryGetValue(out double opac)) _settings.OverlayOpacity = ResetSettings.ClampOpacity(opac);
            if (b["reset_position"] is JsonValue rp && rp.TryGetValue(out bool reset) && reset) { _settings.OverlayX = null; _settings.OverlayY = null; }
            // "Move overlay" toggle (not saved: always off after a restart)
            if (b["preview"] is JsonValue pv && pv.TryGetValue(out bool p)) _overlayMove = p;
            if (!_settings.Overlay) _overlayMove = false;     // moving needs the overlay switched on
            SaveSettings();
        }
    }

    /// <summary>The user dragged the overlay to a new place.</summary>
    public void SetOverlayPosition(double x, double y)
    {
        if (!double.IsFinite(x) || !double.IsFinite(y)) return;
        lock (_lock)
        {
            _settings.OverlayX = Math.Round(x, 1);
            _settings.OverlayY = Math.Round(y, 1);
            SaveSettings();
        }
    }

    /// <summary>Plain-text summary of Active Reset for the support log.</summary>
    public string SupportSummary()
    {
        lock (_lock)
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine($"Phase: {Str(_state["phase"])}   Checkpoint: {IsTrue(_state["checkpoint"])}   Listener: {_child != null}");
            sb.AppendLine($"Message: {Str(_state["message"])}");
            if (Str(_state["readiness"]) is string rd) sb.AppendLine($"Readiness: {rd}");
            sb.AppendLine($"LMU running: {_gameRunning} (processes {_gameCount}, EAC {_gameEac}, launching {_launching}) {_launchError}");
            sb.AppendLine($"LMU folder: {_settings.LmuFolder} (valid {GameProcesses.ValidFolder(_settings.LmuFolder)})");
            sb.AppendLine($"Keys: save {_settings.SaveKey}, restore {_settings.RestoreKey}; wheel save {_settings.SaveButton?.Device ?? "-"} / restore {_settings.RestoreButton?.Device ?? "-"}");
            sb.AppendLine($"All sessions: {_settings.AllSessions}   Formation lap (test): {_settings.FormationLap}   Tray: {_settings.TrayOnMinimize}   Overlay: {_settings.Overlay} (auto-hide {_settings.OverlayAutoHide}, lock {_settings.OverlayLock})");
            sb.AppendLine($"Runtime: {ResetRuntime.Problem(ResetRuntime.BundledDir) ?? "complete"}, module v{ResetRuntime.ModuleRevision}, {ResetRuntime.SupportedBuild}");
            sb.AppendLine($"Build packs: {(ResetRuntime.Packs() is { Count: > 0 } packs ? string.Join(", ", packs.Select(p => $"{p.Id} ({p.Name}, exe {(p.ExeSha256.Length >= 8 ? p.ExeSha256[..8] : "?")}, appBuild {p.AppBuild}, {(p.Ready ? "ready" : "not ready")}{(p.Imported ? ", imported" : "")}{(p.Note.Length > 0 ? ", " + p.Note : "")})")) : "none")}   in use: {ResetRuntime.SelectedPack?.Id ?? "-"}");
            sb.AppendLine($"Engine: {_engine ?? "-"} (full reset = Sector on exe {ResetRuntime.SupportedExeSha256[..8]} or a ready build pack, other builds = Basic reset)   Basic speed/gear: {_settings.BasicRestoreSpeed}   Basic standard routes: {_basic.StandardRoutes}");
            sb.AppendLine($"Basic car state: {_settings.BasicCarState} - " + string.Join("; ", _basic.CarStatusView().Select(r => $"{r["label"]}: {r["status"]}")));
            sb.AppendLine($"Through the pits: {_settings.ThroughPits}   copy ready for this LMU: {_basic.ReadyFor(_enginePid)}   copy kept: {_pitCopy}   in use: {IsTrue(_state["pit_checkpoint"])}");
            sb.AppendLine($"Pause after a restore: {_settings.PauseSeconds} s, sound {_settings.PauseSound} ({_settings.PauseSoundStyle}), ready {_hold.Ready}, exact restores seen {_hold.Seen}, last pause: {_hold.LastResult}{(_hold.Problem is { } hp ? " - " + hp : "")}");
            sb.AppendLine($"Fast restore: {_settings.FastRestore}   last restores (preparation + restore, ms): "
                          + (_restoreTimes.Count == 0 ? "-" : string.Join(", ", _restoreTimes.Select(x => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{x.Prepare:0}+{x.Restore:0}{(x.Fast ? " fast" : "")}")))));
            var carry = SectorCarry.Read(_enginePid);
            sb.AppendLine("Damage check: " + (_damage.Current ?? "nothing blocks the restore"));
            sb.AppendLine($"Exact restore after the pits: {_settings.ExactAfterPits}   module: {(ResetRuntime.SelectedPack is { } sp ? $"Active Reset build ({sp.Id})" : "Sector's original")}   "
                          + $"carried: {(carry == null ? "no section" : $"#{carry.Sequence}{(carry.Ready ? "" : " not ready")}, paired #{_carrySeq}{(MissedSave() is long ms ? $" (last save #{ms} not paired)" : "")}, adoptions {carry.Adoptions}, last {SectorCarry.Describe(carry.Result, carry.Detail)}")}   last restore: {_carryLast ?? "-"}");
            if (SectorCarry.ReadDiag(_enginePid) is { } dg && carry is { Result: > 0 })
            {
                static string F(double[] a, string fmt) => string.Join(" / ", a.Select(x => x.ToString(fmt, System.Globalization.CultureInfo.InvariantCulture)));
                sb.AppendLine($"  last restore after the pits compared: configuration differs: {SectorCarry.ConfigText(dg.ConfigDiff)}; aero setup changed: {dg.AeroChanged}");
                sb.AppendLine($"  brake disc term (+0x5D8) saved {F(dg.DiscSaved, "0.######")}, rebuilt car {F(dg.DiscNow, "0.######")}; +0x4B8 saved {F(dg.Term4b8Saved, "0.######")}, rebuilt {F(dg.Term4b8Now, "0.######")}");
                sb.AppendLine($"  rim (K) saved {F(dg.RimSaved, "0.0")}, rebuilt {F(dg.RimNow, "0.0")}; wheel +0x3B8 saved {F(dg.PressureSaved, "0.###")}, rebuilt {F(dg.PressureNow, "0.###")}");
            }
            sb.AppendLine("Basic car state locations:\n" + (_engine is "basic" or "sector" ? _basic.CarLocations() : BasicReset.CarFiles()));
            sb.AppendLine("Recent activity:");
            foreach (var e in _events.Take(25))
            {
                long t = e.TryGetValue("t", out var tv) && tv is long l ? l : 0;
                sb.AppendLine($"  {DateTimeOffset.FromUnixTimeMilliseconds(t).ToLocalTime():HH:mm:ss}  [{e.GetValueOrDefault("kind")}] {e.GetValueOrDefault("message")}" +
                              (e.GetValueOrDefault("detail") is string d ? "  -  " + d : ""));
            }
            return sb.ToString();
        }
    }

    // ================================================================ main loop
    private void Tick()
    {
        if (Interlocked.Exchange(ref _ticking, 1) == 1) return;
        try { TickInner(); }
        catch (Exception e)
        {
            AppInfo.Log("Active Reset: " + e);
            Publish("error", e.Message);
        }
        finally { Interlocked.Exchange(ref _ticking, 0); }
    }

    private void TickInner()
    {
        var now = DateTime.UtcNow;
        Process? child;
        lock (_lock) child = _child;

        // pending desktop request timed out (never retried: a reset must not run twice)
        PendingRequest? req;
        lock (_lock) req = _request;
        UpdateHold();
        if (req != null && now > req.Deadline && !HoldRecent) FinishRequest(Fail("Reset acknowledgement timed out."));

        bool live;
        lock (_lock) live = (child != null || _engine == "basic") && !_eacBlocked && Str(_state["phase"]) == "active";
        _attempts.Live = live;
        if (child != null)
        {
            if (now >= _nextHeartbeat && _session != null)
            {
                TouchFile(Path.Combine(_session, "heartbeat"));
                _nextHeartbeat = now.AddSeconds(1);
            }
            ReadStatus();
            PitTick();
            if (now >= _nextSoundSync)
            {
                _nextSoundSync = now.AddSeconds(1);
                try { Sounds.SyncListener(ResetRuntime.Workspace()); }
                catch (Exception e) { AppInfo.Log("Sound sync: " + e.Message); }
            }
            if (!_stopping && now >= _nextDiscovery)
            {
                _nextDiscovery = now.AddSeconds(1.5);
                var seen = GameProcesses.Discover(_settings.LmuFolder, all: true);
                ObserveGames(seen);
                if (seen.Any(g => g.Eac)) BlockEac();
                if (!_settings.Enabled) StopListener("Active Reset switched off.");
            }
            return;
        }

        if (_stopping || now < _nextDiscovery) return;
        _nextDiscovery = now.AddSeconds(1.5);
        var all = GameProcesses.Discover(_settings.LmuFolder, all: true);
        ObserveGames(all);
        if (!_settings.Enabled)
        {
            if (Str(_state["phase"]) != "off") Publish("off", "Active Reset is switched off.", true);
            return;
        }
        if (all.Any(g => g.Eac)) { SetEngine(null, 0); BlockEac(); return; }
        _eacBlocked = false;
        lock (_lock) _state["blocked_reason"] = null;
        if (!GameProcesses.ValidFolder(_settings.LmuFolder))
        {
            Publish("setup", "Choose your Le Mans Ultimate folder under Setup.", true);
            return;
        }
        var games = GameProcesses.InFolder(all, _settings.LmuFolder);     // v0.19.15: no second process listing
        if (games.Count != 1)
        {
            _blockedIdentity = null;
            string msg = games.Count > 1 ? "Keep only one LMU instance open."
                : all.Count > 0 ? "LMU is running from another folder than the one chosen under Setup."
                : "Start LMU with Open LMU without EAC.";
            SetEngine(null, 0);
            _pitProbe.Stop();
            Publish("idle", msg, true);
            return;
        }
        var game = games[0];
        // the exact build Sector's module was made for gets the full reset; every other build gets Basic reset
        // the pit test (read-only) needs Sector's build and its hook spot: Sector's own exact restore is off meanwhile
        bool sectorBuild = ResetRuntime.IsSectorBuild(game.Executable);
        // v0.15.2: the pit test's observer exists for Sector's own LMU build only; on a build pack's LMU version the switch
        // is ignored (it used to turn the full reset off there, and the observer failed to start every 30 s)
        bool pitTest = _settings.PitTest && sectorBuild && ResetRuntime.SelectedPack is null or { OptIn: true };
        string engine = sectorBuild && !pitTest ? "sector" : "basic";
        if (engine == "sector") _pitProbe.Stop();               // its hook off before Sector's own goes on
        SetEngine(engine, game.Pid);
        if (engine == "basic")
        {
            if (pitTest && !_eacBlocked) _pitProbe.Ensure(game.Pid); else _pitProbe.Stop();
            TickBasic(game);
            return;
        }
        PitTick();
        lock (_lock) if (_pitBusy) return;                   // restoring from the copy: the full reset reconnects afterwards
        string? reason = Admission();
        if (reason != null)
        {
            Publish("waiting", reason, true);
            return;
        }
        if (game.Identity == null || game.Pid <= 0) throw new InvalidOperationException("Invalid LMU process identity.");
        if (game.Identity == _blockedIdentity) return;      // the listener stopped for this LMU process: wait for Reconnect
        if (GameProcesses.OtherResetTool(null) is string other)
        {
            Publish("idle", other, true);                    // checked again every 1.5 s; connects as soon as it is gone
            return;
        }
        _blockedIdentity = game.Identity;
        lock (_lock) _state["restart_lmu"] = false;
        Launch(game.Pid);
    }

    // ================================================================ v0.24.0: the pause after a restore
    /// <summary>A pause runs or has just ended: the listener may report its restore only now.</summary>
    private bool HoldRecent => _hold.Active || DateTime.UtcNow - _hold.EndedAt < TimeSpan.FromSeconds(3);

    private void UpdateHold()
    {
        int pid;
        bool on, connected;
        lock (_lock)
        {
            pid = _enginePid;
            on = _settings.PauseSeconds > 0 && _engine != null && pid > 0 && !_eacBlocked && !_stopping;
            connected = Str(_state["phase"]) == "active";
        }
        if (!on) _hold.Disarm();
        else if (connected) _hold.Arm(pid);
    }

    private static bool? PauseMenuOpen()
    {
        try
        {
            using var cts = new CancellationTokenSource(500);
            string body = Http.GetStringAsync("http://127.0.0.1:6397/rest/sessions/GetGameState", cts.Token).GetAwaiter().GetResult();
            return JsonNode.Parse(body) is JsonObject o ? Str(o["MultiStintState"]) == "PAUSED" : null;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or OperationCanceledException or System.Text.Json.JsonException
                                      or InvalidOperationException) { return null; }
    }

    /// <summary>The pause began or ended: the listener leaves the keys alone meanwhile, the attempt is timed from its end.</summary>
    private void HoldChanged(bool on)
    {
        string? session;
        lock (_lock) session = _child != null ? _session : null;
        string? flag = session == null ? null : Path.Combine(session, "ar-hold");
        if (on)
        {
            if (flag != null) TouchFile(flag);
            return;
        }
        _attempts.Held(_hold.StartedAt, _hold.EndedAt);
        if (flag != null) Task.Run(async () =>
        {
            await Task.Delay(300);                         // the key press that ended the pause is not a new restore
            try { if (!_hold.Active) File.Delete(flag); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        });
    }

    public void SetPause(int? seconds, bool? sound, string? style)
    {
        lock (_lock)
        {
            if (seconds is int s) _settings.PauseSeconds = _hold.Seconds = ResumeHold.Clamp(s);
            if (sound is bool b) _settings.PauseSound = b;
            if (style != null)
            {
                if (!CountdownSounds.Known(style)) throw new UserError("Unknown countdown sound.");
                _settings.PauseSoundStyle = style;
                Sounds.UseCountdown(style);
            }
            SaveSettings();
        }
    }

    /// <summary>One volume for both sounds of the countdown.</summary>
    public void SetPauseVolume(int percent)
    {
        Sounds.SetVolume("countdown", percent);
        Sounds.SetVolume("go", percent);
    }

    private readonly GameTelemetry _telemetry = new();

    private void ObserveGames(List<GameProcesses.Game> games)
    {
        // pits / menus for the status overlay: only needed when the overlay is on and should hide off track,
        // and never next to a game that runs with Easy Anti-Cheat
        int? pid = games.Count > 0 && !games.Any(g => g.Eac) ? games[0].Pid : null;
        bool wanted;
        lock (_lock) wanted = _settings.Overlay && _settings.OverlayHideOffTrack;
        try { _telemetry.Watch(pid, wanted); }
        catch (Exception e) { AppInfo.Log("Telemetry: " + e.Message); }
        lock (_lock)
        {
            _gameCount = games.Count;
            _gameRunning = games.Count > 0;
            _gameEac = games.Any(g => g.Eac);
            if (_gameRunning) _launching = false;
            if (_gameRunning && !_gameEac) _launchError = "";          // started fine after all (e.g. from Steam's own button)
            if (_launching && DateTime.UtcNow > _launchDeadline)
            {
                _launching = false;
                _launchError = "LMU has not opened. Check Steam, then try again.";
            }
        }
    }

    /// <summary>Sessions Active Reset may run in: offline Practice, and (setting) Qualifying, Warm-up and Race.</summary>
    private bool AllSessions { get { lock (_lock) return _settings.AllSessions; } }

    private string DriveText => AllSessions ? "Drive in an offline session (Practice, Qualifying, Warm-up or Race)." : "Drive in offline Practice.";

    /// <summary>Offline session check through LMU's local web interface (port 6397). null = allowed.</summary>
    private string? Admission()
    {
        string pattern = AllSessions ? "^(PRACTICE[1-4]|QUALIFY[1-4]|WARMUP|RACE[1-4])$" : "^PRACTICE[1-4]$";
        try
        {
            using var cts = new CancellationTokenSource(800);
            string body = Http.GetStringAsync("http://127.0.0.1:6397/navigation/state", cts.Token).GetAwaiter().GetResult();
            var st = (JsonNode.Parse(body) as JsonObject)?["state"] as JsonObject;
            string? mode = Str(st?["settingMode"]), session = Str(st?["gameSession"]);
            if (mode == "SETTING_GRANDPRIX" && session != null && Regex.IsMatch(session, pattern)) return null;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or OperationCanceledException or System.Text.Json.JsonException
                                      or InvalidOperationException) { }
        return AllSessions ? "LMU found. Choose Offline, start a session (Practice, Qualifying or Race) and drive."
                           : "LMU found. Choose Offline, start a Practice session and drive.";
    }

    private void BlockEac()
    {
        _eacBlocked = true;
        FinishRequest(Fail(EacMessage));
        Publish(new JsonObject());
        if (_session != null && _child != null) TouchFile(Path.Combine(_session, "stop"));
    }

    // ================================================================ Basic reset (LMU builds Sector does not support)
    /// <summary>Which reset engine the running LMU gets. A new LMU process or another engine drops the checkpoint.</summary>
    private void SetEngine(string? engine, int pid)
    {
        bool changed;
        lock (_lock)
        {
            changed = _engine != engine || _enginePid != pid;
            if (!changed) return;
            if (_enginePid != pid) _seqKnown = -1;          // the carry section belongs to one LMU process
            _engine = engine;
            _enginePid = pid;
            _state["engine"] = engine;
        }
        _basic.DropCheckpoint();
        // v0.19.6: saved checkpoints from another LMU version are deleted (their car state would not come back)
        if (engine != null && ResetRuntime.CurrentExeHash is { } exe)
        {
            int gone = BasicReset.DeleteSavedFromOtherVersions(exe);
            if (gone > 0)
                Note($"Deleted {gone} saved checkpoint{(gone == 1 ? "" : "s")} from another LMU version - their tyre pressures, rims and fuel would not come back. Save new ones.", "waiting");
        }
        lock (_lock) { _pitCopy = false; _pitConfirmedId = -1; _savedInUse = false; _savedExact = false; _keptExactSeq = -1; _pitFallbackActive = false; }
        // places proven on Sector's build, moved to this build with its layout (only for builds with Sector support)
        _basic.SeedFile = engine == "sector"
            ? Path.Combine(ResetRuntime.SelectedPack?.Dir ?? ResetRuntime.BundledDir, "car-seeds.json") : null;
        _basic.ForgetProbe();
        if (engine == "basic")
        {
            _keyTimer ??= new Timer(_ => PollKeys(), null, 30, 30);
            Note("This LMU version gets the position restore (the exact restore isn't available for it yet).", "waiting");
        }
        else if (engine == "sector")
            _keyTimer ??= new Timer(_ => PollKeys(), null, 30, 30);      // the keys for the copy (the listener reads them too)
        else
        {
            _keyTimer?.Dispose();
            _keyTimer = null;
        }
        Publish(new JsonObject { ["checkpoint"] = false });
    }

    /// <summary>Basic reset works in offline Practice only (the engine refuses everything else as well).</summary>
    private static string? BasicAdmission()
    {
        try
        {
            using var cts = new CancellationTokenSource(800);
            string body = Http.GetStringAsync("http://127.0.0.1:6397/navigation/state", cts.Token).GetAwaiter().GetResult();
            var st = (JsonNode.Parse(body) as JsonObject)?["state"] as JsonObject;
            string? mode = Str(st?["settingMode"]), session = Str(st?["gameSession"]), game = Str(st?["gameState"]);
            if (mode == "SETTING_GRANDPRIX" && session != null && session.StartsWith("PRACTICE", StringComparison.Ordinal) && game == "GSTATE_DYN")
                return null;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or OperationCanceledException or System.Text.Json.JsonException
                                      or InvalidOperationException) { }
        return "Choose Offline, start a Practice session and drive (on this LMU version Active Reset works in Practice only).";
    }

    private void TickBasic(GameProcesses.Game game)
    {
        if (GameProcesses.OtherResetTool(null) is string other)
        {
            Publish("idle", other, true);
            return;
        }
        string? probe = _basic.ProbeState(game.Pid);
        if (probe == null)
        {
            Publish("starting", "Checking this LMU version…", true);
            return;
        }
        if (probe.Length > 0)
        {
            Publish(new JsonObject
            {
                ["phase"] = "error", ["checkpoint"] = false,
                ["message"] = "Active Reset can't be used on this LMU build: " + probe,
                ["readiness"] = "Active Reset doesn't support this LMU version yet: neither the exact nor the position restore recognises it. " +
                                "Switch LMU back to the normal build in Steam (Properties → Betas → None), or wait for an app update.",
            });
            return;
        }
        string? reason = BasicAdmission();
        if (reason != null)
        {
            if (_basic.HasCheckpoint) _basic.DropCheckpoint();       // left the session: the checkpoint belongs to it
            Publish("waiting", reason, true);
            return;
        }
        if (Str(_state["phase"]) != "active")
            Publish(new JsonObject
            {
                ["phase"] = "active", ["readiness"] = null,
                ["message"] = "Ready (position restore). Restores position, direction, speed and gear, and the car state it has learned - not damage.",
            });
    }

    /// <summary>Save / restore with Basic reset (app buttons, wheel buttons and keys).</summary>
    private async Task<Dictionary<string, object?>> BasicRequest(string action)
    {
        bool sound, speed;
        lock (_lock)
        {
            if (_eacBlocked) return Fail(EacMessage);
            if (Str(_state["phase"]) != "active") return Fail("Drive in offline Practice before saving or restoring.");
            if (action == "restore" && !IsTrue(_state["checkpoint"])) return Fail("Save a checkpoint before restoring.");
            sound = _settings.Sound;
            speed = _settings.BasicRestoreSpeed;
        }
        if (_basic.Busy) return Fail("A reset is already in progress.");
        if (action == "restore" && _damage.Check(exact: false) is { } damaged) return Rejected(damaged, sound);
        if (action == "restore") await WaitForCountdown();
        bool pitTest = _settings.PitTest;
        if (action == "restore") Publish(new JsonObject { ["readiness"] = ReleasedHint("Restoring") });
        var r = action == "save"
            ? await _basic.SaveAsync()
            : await _basic.RestoreAsync(speed, m => { lock (_lock) _state["readiness"] = m; });
        var now = DateTime.UtcNow;
        if (r.Ok && pitTest) _pitProbe.Send(action);        // the pit test compares the car's full state now
        if (!r.Ok)
        {
            lock (_lock) _state["readiness"] = null;
            if (sound) Sounds.Play("rejected");
            Flash("rejected");
            return Fail(r.Message);
        }
        if (action == "save")
        {
            _damage.MarkSave();
            _attempts.Saved(now, r.SpeedKmh);
            Publish(new JsonObject
            {
                ["checkpoint"] = true, ["saved_speed_kmh"] = r.SpeedKmh, ["saved_at"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0,
                ["restore_count"] = 0, ["readiness"] = null, ["last_event"] = "save",
                ["message"] = r.SpeedKmh is double k ? $"{r.Message} ({Math.Round(k)} km/h, {DateTime.Now:HH:mm:ss})" : r.Message,
                ["detail"] = r.Detail,
            });
            Flash("save");
            if (sound) Sounds.Play("save");
        }
        else
        {
            _attempts.Restored(now);
            int count;
            lock (_lock) count = (_state["restore_count"] is JsonValue rc && rc.TryGetValue(out int n) ? n : 0) + 1;
            Publish(new JsonObject
            {
                ["restore_count"] = count, ["readiness"] = null, ["last_event"] = "restore",
                ["message"] = r.Message.TrimEnd('.') + (count > 1 ? $" ({count}×)." : "."), ["detail"] = r.Detail,
            });
            Flash("restore");
            if (sound) Sounds.Play("restore");
        }
        return new Dictionary<string, object?> { ["ok"] = true, ["message"] = r.Message };
    }

    // keys: with Sector the listener reads them; with Basic reset the app does (only while LMU is the active window)
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int key);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);

    private static readonly int[] Modifiers = { 0x10, 0x11, 0x12, 0x5B, 0x5C };     // Shift, Ctrl, Alt, both Windows keys

    private void PollKeys()
    {
        int pid;
        bool sector;
        ResetRuntime.Key? save, restore;
        lock (_lock)
        {
            sector = _engine == "sector";
            bool wanted = sector ? !_eacBlocked : _engine == "basic" && Str(_state["phase"]) == "active";
            if (!wanted) { _saveDown = _restoreDown = false; return; }
            pid = _enginePid;
            save = ResetRuntime.FindKey(_settings.SaveKey);
            restore = ResetRuntime.FindKey(_settings.RestoreKey);
        }
        GetWindowThreadProcessId(GetForegroundWindow(), out uint fg);
        bool focus = fg == (uint)pid;
        // like the listener: no key action while Shift, Ctrl, Alt or Windows is held
        bool modifier = sector && Modifiers.Any(vk => (GetAsyncKeyState(vk) & 0x8000) != 0);
        bool s = focus && !modifier && save != null && (GetAsyncKeyState(save.VirtualKey) & 0x8000) != 0;
        bool r = focus && !modifier && restore != null && (GetAsyncKeyState(restore.VirtualKey) & 0x8000) != 0;
        if (_hold.Active)                                  // v0.24.0: the restore key ends the countdown
        {
            if (r && !_restoreDown) _hold.Skip();
            _saveDown = s;
            _restoreDown = r;
            return;
        }
        if (sector)
        {
            // the listener does the full reset's save and restore itself; the app takes the copy, and restores from it
            // only when the full reset has no checkpoint (the listener then ignores the key, see ar_pit.py)
            if (s && !_saveDown) StartPitCopy();
            if (r && !_restoreDown && PitUsable()) Task.Run(async () =>
            {
                var res = await PitRestore();
                if (res.TryGetValue("ok", out var ok) && ok is false) Note("Key: " + (res.GetValueOrDefault("error") ?? "rejected"), "rejected");
            });
        }
        else
        {
            if (s && !_saveDown) KeyAction("save");
            if (r && !_restoreDown) KeyAction("restore");
        }
        _saveDown = s;
        _restoreDown = r;
    }

    // ================================================================ through the pits (full reset + Basic-reset copy)
    /// <summary>Copy of the checkpoint can be restored: the full reset has none (the car was rebuilt), the copy does.</summary>
    private bool PitUsable() => PitAvailable(guard: true);

    /// <param name="guard">For a restore: not within 3 s of a save press (the full reset may still confirm that save).</param>
    private bool PitAvailable(bool guard)
    {
        lock (_lock)
            return _engine == "sector" && (_settings.ThroughPits || _savedInUse) && _pitCopy && !_eacBlocked && !IsTrue(_state["checkpoint"]) &&
                   (!guard || DateTime.UtcNow - _pitSaveAt > TimeSpan.FromSeconds(3));
    }

    /// <summary>Every tick with the full reset: the build check for the copy, the flag the listener reads, the status.</summary>
    private void PitTick()
    {
        int pid;
        bool on;
        string? session;
        lock (_lock) { pid = _enginePid; on = _engine == "sector" && !_eacBlocked; session = _session; }
        if (on && pid > 0) _basic.ProbeState(pid);         // read-only; also starts learning the car state
        bool usable = PitAvailable(guard: false) || _pitBusy;
        bool changed;
        lock (_lock)
        {
            changed = IsTrue(_state["pit_checkpoint"]) != usable;
            if (changed) _state["pit_checkpoint"] = usable;
            _state["pit_saved_speed_kmh"] = usable ? _basic.CheckpointSpeedKmh : null;
            _state["pit_ready"] = on && pid > 0 && _basic.ReadyFor(pid);
        }
        // the listener ignores the restore key without a checkpoint of its own while this file exists
        if (session != null && usable != _pitFlagOn)
        {
            string flag = Path.Combine(session, "ar-pit-restore");
            try
            {
                if (usable) File.WriteAllText(flag, "");
                else if (File.Exists(flag)) File.Delete(flag);
                _pitFlagOn = usable;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>Save pressed (key, wheel or app) with the full reset: take the copy now, keep it if the full reset confirms.</summary>
    private void StartPitCopy()
    {
        int id, pid;
        string? skipped = null;
        lock (_lock)
        {
            if (_engine != "sector") return;
            pid = _enginePid;
            if (_pitBusy) skipped = "a restore was running";
            else if (_pitInFlight) skipped = "the copy of the previous press was still being taken";
            else if (!_basic.ReadyFor(pid)) skipped = "the position restore was not ready for this LMU yet";
        }
        if (skipped != null)
        {
            AppInfo.Log("Through the pits: no copy taken at this save press - " + skipped + ".");
            return;
        }
        lock (_lock)
        {
            if (_pitBusy || _pitInFlight) return;
            id = ++_pitSaveId;
            _pitInFlight = true;
            _pitSaveAt = DateTime.UtcNow;
        }
        Task.Run(async () =>
        {
            var r = await _basic.SaveAsync(candidate: true);
            bool confirmed;
            lock (_lock)
            {
                _pitInFlight = false;
                confirmed = _pitConfirmedId == id;
            }
            if (!r.Ok)
            {
                _basic.DiscardCandidate();
                AppInfo.Log("Through the pits: no copy of this checkpoint - " + r.Message);
                if (confirmed) PitLost("the copy could not be taken (" + r.Message.TrimEnd('.') + ")");
                return;
            }
            if (confirmed) PitCommit();
        });
    }

    /// <summary>The full reset reported a successful save.</summary>
    private void PitSectorSaved()
    {
        bool recent, inFlight;
        lock (_lock)
        {
            if (_engine != "sector") return;
            recent = DateTime.UtcNow - _pitSaveAt < PitPairing;
            inFlight = _pitInFlight;
            _pitConfirmedId = recent ? _pitSaveId : -1;
        }
        if (!recent)                                       // saved without a copy (e.g. before the build check finished)
        {
            AppInfo.Log("Through the pits: Sector saved, but no copy was taken at that press - the copy of the earlier checkpoint was dropped.");
            PitLost(null);
            return;
        }
        if (!inFlight) PitCommit();                       // otherwise the copy is committed when it is ready
    }

    private void PitCommit()
    {
        bool fallback;
        lock (_lock) { fallback = _pitFallback; _pitFallback = false; }
        // v0.24.2: outside Practice there is no position restore to keep a copy of a refused save for
        if (fallback && !_basic.CandidateInPractice) { _basic.DiscardCandidate(); return; }
        if (_basic.CommitCandidate(PitPairing + TimeSpan.FromSeconds(5), refused: fallback))
        {
            int pid;
            long before;
            lock (_lock) { pid = _enginePid; before = _seqKnown; }
            // v0.20.3: pair with the exact copy written by this save - newer than any copy paired before (wait briefly)
            SectorCarry.State? carry = null;
            if (!fallback)
            {
                var until = DateTime.UtcNow.AddMilliseconds(1000);
                while (true)
                {
                    carry = SectorCarry.Read(pid);
                    if (carry == null || (carry.Ready && carry.Sequence > before) || DateTime.UtcNow >= until) break;
                    Thread.Sleep(50);
                }
            }
            long seq = carry is { Ready: true } && carry.Sequence > before ? carry.Sequence : -1;
            lock (_lock)
            {
                _pitCopy = true; _pitLastNote = null; _state["pit_restores"] = 0; _savedInUse = false; _savedExact = false; _keptExactSeq = -1; _pitFallbackActive = fallback;
                _carrySeq = seq;
                if (seq > 0) _seqKnown = seq;
            }
            AppInfo.Log(fallback ? "Through the pits: Sector refused the save - the copy is kept for the position restore only."
                        : seq > 0 ? $"Through the pits: copy kept for this save (exact copy #{seq})."
                        : $"Through the pits: copy kept for this save, without an exact copy (section {(carry == null ? "none" : $"#{carry.Sequence}{(carry.Ready ? "" : " not ready")}")}, last paired #{before}).");
            if (fallback)
            {
                const string text = "Saved for the position restore only - the exact restore refused this car state.";
                Publish(new JsonObject { ["message"] = text, ["detail"] = "Restore takes you back here as a position restore. Saving again later may give the exact restore." });
                Note(text, "active");
                Flash("save");
            }
        }
        else
        {
            if (!fallback) AppInfo.Log("Through the pits: Sector saved, but the copy taken at that press was too old or already used - the copy of the earlier checkpoint was dropped.");
            PitLost(fallback ? "the exact restore refused the save and the position copy could not be kept" : null);
        }
    }

    /// <summary>v0.20.3: Sector saved after the checkpoint the app's copy belongs to, without the app pairing that save
    /// (the carry section moved on past the paired copy). Then the copy is older than Sector's checkpoint. Null = not so.</summary>
    private long? MissedSave()
    {
        int pid;
        long seq;
        lock (_lock)
        {
            if (!_pitCopy || _savedInUse || _pitFallbackActive || _carrySeq <= 0) return null;
            pid = _enginePid;
            seq = _carrySeq;
        }
        return SectorCarry.Read(pid) is { Ready: true } st && st.Sequence > seq ? st.Sequence : null;
    }

    /// <summary>The full reset's checkpoint has no matching copy: drop the old copy (it belongs to an earlier checkpoint).</summary>
    private void PitLost(string? why)
    {
        _basic.DropCheckpoint();
        bool had;
        lock (_lock) { had = _pitCopy; _pitCopy = false; _pitFallbackActive = false; }
        string? note = why == null ? null : "Checkpoint for after the pits: " + why + ".";
        bool show;
        lock (_lock) { show = note != null && note != _pitLastNote; if (note != null) _pitLastNote = note; }
        if (show) Note(note!, "waiting");
        else if (had) AppInfo.Log("Through the pits: the copy belonged to an earlier checkpoint and was dropped.");
    }

    /// <summary>Restore from the copy: stop the full reset (never two reset engines at once), put the car back with Basic
    /// reset (saved fuel, energy, temperatures and tyre wear included), then let the full reset reconnect.</summary>
    /// <summary>v0.14.0 (test): Sector's exact restore of the checkpoint from before the pits - everything except the
    /// suspension joints - through the Active Reset build of the module. Null = not possible or refused: the caller
    /// goes on with the position restore.</summary>
    private async Task<Dictionary<string, object?>?> CarryRestore(bool sound)
    {
        int pid;
        long seq;
        string? session;
        bool saved;
        lock (_lock)
        {
            // every build pack is the Active Reset build of the module (built from source, with the carry section); only
            // Sector's original module (no pack) has none. v0.14.10: also packs for other LMU builds (update day).
            // v0.15.6: a saved checkpoint with Sector's exact copy (loaded into the carry section) - whatever the switch
            // v0.15.8: a checkpoint kept on disk with Sector's exact copy is a saved checkpoint too: after a rejoin (a new
            // session) its exact copy - still in the carry section - restores it, as when it is loaded from the list
            saved = (_savedInUse && _savedExact) || (_keptExactSeq > 0 && _keptExactSeq == _carrySeq);
            if (ResetRuntime.SelectedPack is null || _pitFallbackActive) return null;
            if (!saved && (!_settings.ExactAfterPits || _savedInUse)) return null;
            pid = _enginePid;
            seq = _carrySeq;
            session = _session;
        }
        if (_basic.CopyMismatch(otherSessionAllowed: saved) is string mismatch)
        {
            // the carried checkpoint has no track or session of its own: never restore it elsewhere
            AppInfo.Log($"Exact restore {(saved ? "of the saved checkpoint" : "after the pits")}: not tried - {mismatch}.");
            _carryProblem = mismatch;
            return null;
        }
        var st = SectorCarry.Read(pid);
        bool ownSave = true;
        // v0.20.3: the section holds a newer save than the paired one: Sector saved without the app pairing it. That newest
        // exact copy is Sector's own checkpoint (the one an on-track restore goes to), so it is the one to restore.
        if (!saved && seq > 0 && st is { Ready: true } && st.Sequence > seq)
        {
            AppInfo.Log($"Exact restore after the pits: the app had not paired your last save (paired {seq}, section {st.Sequence}) - restoring that last save, Sector's own checkpoint.");
            seq = st.Sequence;
            ownSave = false;
        }
        if (seq <= 0 || st == null || !st.Ready || st.Sequence != seq)
        {
            AppInfo.Log($"Exact restore after the pits: no carried checkpoint for this one (paired {seq}, section {(st == null ? "none" : $"{st.Sequence}{(st.Ready ? "" : " not ready")}")}).");
            return null;
        }
        if (RaceNotGreen() is { } early) { _carryProblem = early; return null; }
        // the listener restarts with a fresh module copy after LMU rebuilt the car: wait for it
        Publish(new JsonObject { ["readiness"] = saved ? "Restoring your saved checkpoint (exact)…" : "Restoring your checkpoint from before the pits (exact)…" });
        var until = DateTime.UtcNow.AddSeconds(15);
        bool connected = false;
        while (DateTime.UtcNow < until && !connected)
        {
            lock (_lock)
            {
                if (_child != null && !_stopping && Str(_state["phase"]) == "active" && _session != null) { session = _session; connected = true; }
                // v0.24.2: it ended or failed, and nothing starts a new one during this restore: don't wait for it
                else if (_child == null || Str(_state["phase"]) == "error")
                {
                    _carryProblem = Str(_state["phase"]) == "error" && Str(_state["message"]) is { Length: > 0 } m ? m : "the reset is not connected to LMU";
                    break;
                }
            }
            if (!connected && RaceNotGreen() is { } phase) { _carryProblem = phase; break; }
            if (!connected) await Task.Delay(100);
        }
        if (!connected)
        {
            _carryProblem ??= "the reset did not connect to LMU in time";
            lock (_lock) _state["readiness"] = null;
            AppInfo.Log("Exact restore after the pits: not tried - " + _carryProblem);
            return null;
        }
        // v0.23.1: LMU's "in the pits" state ends with this restore (otherwise: a pit speeding penalty on track)
        var pit = _basic.PitStatePlace(ownSave, out string pitWhy);
        if (session == null || !SectorCarry.Arm(pid, seq, pit?.CountAddress ?? 0, pit?.StateAddress ?? 0))
        {
            lock (_lock) _state["readiness"] = null;
            AppInfo.Log("Exact restore after the pits: the listener was not ready or the carried checkpoint changed.");
            return null;
        }
        try { Setup.BeforeCarried(); }
        catch (Exception e) when (e is not OutOfMemoryException) { AppInfo.Log("Setup check: " + e.Message); }
        string flag = Path.Combine(session, "ar-carry-restore");
        int restoresBefore;
        lock (_lock) restoresBefore = _state["restore_count"] is JsonValue rb && rb.TryGetValue(out int nb) ? nb : 0;
        Dictionary<string, object?> r;
        try
        {
            File.WriteAllText(flag, "");
            r = await ListenerRequest("restore", carried: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { r = Fail(e.Message); }
        finally
        {
            SectorCarry.Disarm(pid);
            try { File.Delete(flag); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        var after = SectorCarry.Read(pid);
        string why = after == null ? "no section" : SectorCarry.Describe(after.Result, after.Detail);
        bool ok = r.TryGetValue("ok", out var okv) && okv is true;
        if (!ok)
        {
            // v0.14.6: the request can end as "canceled" while the restore itself still completes (the game data pause
            // during a restore); the listener's restore count is the truth - never restore a second time on top
            var settle = DateTime.UtcNow.AddSeconds(3);
            while ((DateTime.UtcNow < settle || HoldRecent) && !ok)
            {
                lock (_lock) ok = (_state["restore_count"] is JsonValue ra && ra.TryGetValue(out int na) ? na : 0) > restoresBefore;
                if (!ok) await Task.Delay(100);
            }
            if (ok) AppInfo.Log($"Exact restore after the pits: the request ended with \"{r.GetValueOrDefault("error")}\", but the restore completed.");
        }
        AppInfo.Log($"Exact restore after the pits: {(ok ? "done" : "refused")} - {why}" + (ok ? "" : $" ({r.GetValueOrDefault("error")})"));
        AppInfo.Log("Exact restore after the pits: LMU's pit state " + (pit == null ? $"left alone ({pitWhy})" : ok ? SectorCarry.PitText(pid) : "not changed (the restore was refused)") + ".");
        lock (_lock) { _state["readiness"] = null; _carryLast = (ok ? "done: " : "refused: ") + why; }
        if (!ok) { _carryProblem = why; return null; }
        _ = Task.Run(async () =>
        {
            await Task.Delay(1200);
            try { Setup.AfterCarried(); }
            catch (Exception e) when (e is not OutOfMemoryException) { AppInfo.Log("Setup check: " + e.Message); }
        });
        int count;
        lock (_lock) count = (_state["pit_restores"] is JsonValue pr && pr.TryGetValue(out int n) ? n : 0) + 1;
        string text = (saved ? $"Back at “{_basic.SavedName}” - exact restore" : "Back at your checkpoint from before the pits - exact restore")
                      + (count > 1 ? $" ({count}×)." : ".");
        Publish(new JsonObject { ["message"] = text, ["detail"] = "Sector restored the car except the suspension.", ["pit_restores"] = count });
        return new Dictionary<string, object?> { ["ok"] = true, ["message"] = text };
    }

    private string? _carryLast;
    private string? _carryProblem;          // v0.24.2: why the last exact restore after the pits did not happen (for the message)

    /// <summary>v0.24.2: LMU's race is not green, so the listener waits (its message for a press), or null.</summary>
    private string? RaceNotGreen()
    {
        int phase;
        lock (_lock)
        {
            if (Str(_state["phase"]) != "paused" || _state["race_phase"] is not JsonValue v || !v.TryGetValue(out phase)) return null;
        }
        return phase switch
        {
            < 5 => "Wait for the green flag - saving and restoring work after the formation lap.",
            6 => "Wait until the full-course yellow is over.",
            _ => "The session is not running - saving and restoring work while it is green.",
        };
    }

    private async Task<Dictionary<string, object?>> PitRestore()
    {
        bool speed, sound;
        lock (_lock)
        {
            if (_pitBusy || _basic.Busy) return Fail("A reset is already in progress.");
            _pitBusy = true;
            speed = _settings.BasicRestoreSpeed;
            sound = _settings.Sound;
        }
        try
        {
            // not in the garage / pit menu: otherwise the full reset would be stopped for nothing
            if (!await DrivingOnTrack()) return Rejected("Drive out of the garage first - then Restore puts you back at the checkpoint.", sound);
            if (_damage.Check(exact: true) is { } damaged) return Rejected(damaged, sound);
            await WaitForCountdown();
            _carryProblem = null;
            if (await CarryRestore(sound) is { } exact) return exact;
            // v0.24.2: where the position restore can't take over, refuse here: the connection and the checkpoint stay
            if (RaceNotGreen() is { } notGreen) return Rejected(notGreen, sound);
            if (await Task.Run(_basic.PositionRestoreIssue) is { } issue)
            {
                AppInfo.Log($"Restore after the pits: refused - {issue} (exact restore: {_carryProblem ?? "not possible"}).");
                return Rejected($"Restore refused: {issue}. The exact restore did not run: {(_carryProblem ?? "not possible for this checkpoint").TrimEnd('.')}.", sound);
            }
            // v0.20.3: never put the car back at an older checkpoint than your last save
            if (MissedSave() is long missed)
            {
                AppInfo.Log($"Restore after the pits: refused - the copy for the position restore belongs to an older save than your last one (paired {_carrySeq}, last save {missed}).");
                return Rejected("Restore refused: the copy for after the pits is from an older checkpoint than your last save, and your last save could not be restored exactly. Save again on track.", sound);
            }
            if (_damage.Check(exact: false) is { } damagedNow) return Rejected(damagedNow, sound);
            Publish(new JsonObject { ["readiness"] = ReleasedHint("Restoring your checkpoint from before the pits") });
            Process? child;
            lock (_lock) child = _child;
            if (child != null)
            {
                StopListener("Restoring the checkpoint from before the pits.");
                var until = DateTime.UtcNow.AddSeconds(10);
                while (DateTime.UtcNow < until)
                {
                    lock (_lock) if (_child == null) break;
                    await Task.Delay(50);
                }
                lock (_lock) child = _child;
                if (child != null)
                {
                    lock (_lock) _state["readiness"] = null;
                    return Rejected("The exact restore did not stop in time - try again in a moment.", sound);
                }
            }
            var r = await _basic.RestoreAsync(speed, m => { lock (_lock) _state["readiness"] = m; }, afterPits: true);
            if (!r.Ok)
            {
                lock (_lock) { _state["readiness"] = null; if (!_basic.HasCheckpoint) _pitCopy = false; }
                if (sound) Sounds.Play("rejected");
                Flash("rejected");
                return Fail(r.Message);
            }
            _attempts.Restored(DateTime.UtcNow);
            int count;
            lock (_lock) count = (_state["pit_restores"] is JsonValue pr && pr.TryGetValue(out int n) ? n : 0) + 1;
            bool fb;
            lock (_lock) fb = _pitFallbackActive;
            string text = (_basic.SavedName is { } saved ? $"Back at \u201c{saved}\u201d, " :
                           fb ? "Back at your checkpoint (position restore), " : "Back at your checkpoint from before the pits, ") +
                          (r.Rolling ? "with speed and gear" : "standing still") +
                          (count > 1 ? $" ({count}×)." : ".");
            string detail = (r.Detail is { } d ? d + " " : "") + "Save on track again for the exact restore.";
            Publish(new JsonObject { ["readiness"] = null, ["last_event"] = "restore", ["message"] = text, ["detail"] = detail, ["pit_restores"] = count });
            Flash("restore");
            if (sound) Sounds.Play("restore");
            return new Dictionary<string, object?> { ["ok"] = true, ["message"] = text };
        }
        finally
        {
            lock (_lock)
            {
                _pitBusy = false;
                _blockedIdentity = null;           // the full reset reconnects by itself
                _nextDiscovery = DateTime.MinValue;
            }
        }
    }

    // ---------------------------------------------------------------- LMU's countdown after leaving the garage
    // When you leave the garage LMU counts down about 3 seconds and holds the car's brakes until it hands over control. A
    // position restore in that time takes the held brakes along (wheels lock for a moment). So a restore pressed then
    // waits until the countdown is over.
    private DateTime? _controlSince;           // since when the player has had the car (not in the monitor), null = not
    private static readonly TimeSpan Countdown = TimeSpan.FromSeconds(3.5);

    private async Task WatchControl()
    {
        int unknown = 0;
        bool last = false;
        while (true)
        {
            bool running;
            lock (_lock) running = _gameRunning && !_gameEac && _engine != null;
            // v0.22.8: one slow or missing answer of LMU doesn't count as "not driving" (it made the next restore wait for a
            // countdown that wasn't there); three in a row do
            bool? answer = running ? await Driving() : false;
            unknown = answer == null ? unknown + 1 : 0;
            bool control = answer ?? (last && unknown < 3);
            last = control;
            bool sector, busy;
            lock (_lock)
            {
                if (!control) _controlSince = null;
                else _controlSince ??= DateTime.UtcNow;
                sector = _engine == "sector";
                busy = _pitBusy;
            }
            // v0.20.4 (test, read-only): the setup check's readings
            try
            {
                Setup.Tick(control && sector && !busy);
            }
            catch (Exception e) when (e is not OutOfMemoryException) { AppInfo.Log("Setup check: " + e.Message); }
            await Task.Delay(running ? 250 : 1000);
        }
    }

    /// <summary>Waits (at most a few seconds) until LMU's countdown after leaving the garage is over.</summary>
    private async Task WaitForCountdown()
    {
        var until = DateTime.UtcNow.AddSeconds(6);
        bool told = false;
        while (DateTime.UtcNow < until)
        {
            DateTime? since;
            lock (_lock) since = _controlSince;
            if (since == null) break;                             // not driving: the restore refuses with its own message
            if (DateTime.UtcNow - since.Value >= Countdown) break;
            if (!told)
            {
                Publish(new JsonObject { ["readiness"] = "Waiting for LMU's countdown - the restore follows as soon as you have the car." });
                told = true;
            }
            await Task.Delay(100);
        }
        if (told) lock (_lock) _state["readiness"] = null;
    }

    /// <summary>The player drives the car (LMU's local web interface); unknown counts as yes - the engine checks again.</summary>
    private static async Task<bool> DrivingOnTrack(bool unknown = true) => await Driving() ?? unknown;

    /// <summary>The player drives the car; null when LMU doesn't answer (in time).</summary>
    private static async Task<bool?> Driving()
    {
        try
        {
            using var cts = new CancellationTokenSource(800);
            string body = await Http.GetStringAsync("http://127.0.0.1:6397/rest/sessions/GetGameState", cts.Token);
            if (JsonNode.Parse(body) is not JsonObject o) return null;
            bool control = o["inControlOfVehicle"] is JsonValue c && c.TryGetValue(out bool cv) && cv;
            bool monitor = o["inMonitor"] is JsonValue m && m.TryGetValue(out bool mv) && mv;
            return control && !monitor;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or OperationCanceledException or System.Text.Json.JsonException
                                      or InvalidOperationException) { return null; }
    }

    private string ReleasedHint(string text)
    {
        lock (_lock) return _settings.BasicRequireReleased ? text + " - keep the pedals released and the wheel centred." : text + "…";
    }

    /// <summary>The read-only pit test (Sector's exact restore is off while it is on).</summary>
    public void SetPitTest(bool on)
    {
        lock (_lock)
        {
            _settings.PitTest = on;
            SaveSettings();
        }
        if (!on) _pitProbe.Stop();
    }

    /// <summary>v0.14.0 (test): Sector's exact restore after the pits. Switches Sector's build to the Active Reset build
    /// of its module (opt-in pack sector-ar); the listener reconnects with it, so the current checkpoint ends.</summary>
    public void SetExactAfterPits(bool on)
    {
        bool restart;
        lock (_lock)
        {
            if (_settings.ExactAfterPits == on) return;
            _settings.ExactAfterPits = on;
            ResetRuntime.PreferOwnModule = on;
            SaveSettings();
            restart = _child != null;
            _blockedIdentity = null;
            _nextDiscovery = DateTime.MinValue;
            _carrySeq = -1;
            _keptExactSeq = -1;
        }
        Note(on ? "Exact restore after the pits (test) on: the reset reconnects with the Active Reset module. Save a new checkpoint."
                : "Exact restore after the pits off: the reset reconnects with Sector's original module. Save a new checkpoint.", "info");
        if (restart) StopListener("Reconnecting with the other reset module…");
    }

    /// <summary>v0.22.8 (test): the fast mode of the exact restore. The module is told when it is loaded, so the listener
    /// reconnects and the current checkpoint ends.</summary>
    public void SetFastRestore(bool on)
    {
        bool restart;
        lock (_lock)
        {
            if (_settings.FastRestore == on) return;
            _settings.FastRestore = on;
            SaveSettings();
            restart = _child != null;
            _blockedIdentity = null;
            _nextDiscovery = DateTime.MinValue;
        }
        Note((on ? "Fast restore (test) on." : "Fast restore off.") + (restart ? " The reset reconnects - save a new checkpoint." : ""), "info");
        if (restart) StopListener("Reconnecting with the fast restore " + (on ? "on…" : "off…"));
    }

    /// <summary>After a restore, put LMU's lap count back to the checkpoint's lap.</summary>
    public void SetLapFix(bool on)
    {
        bool switchedOn;
        lock (_lock)
        {
            switchedOn = on && !_settings.LapFix;
            _settings.LapFix = on;
            _basic.LapFixEnabled = on;
            SaveSettings();
        }
        // v0.19.10: keep the laps LMU counted while it was off (the checkpoint's lap follows LMU's count now)
        if (switchedOn)
            try { _basic.RebaseLapMark(); }
            catch (Exception e) when (e is not OutOfMemoryException) { AppInfo.Log("Lap counter switched on: " + e.Message); }
    }

    /// <summary>Basic reset: only restore with released pedals and a centred wheel, or with any input (default).</summary>
    public void SetBasicReleased(bool on)
    {
        lock (_lock)
        {
            _settings.BasicRequireReleased = on;
            _basic.RequireReleasedControls = on;
            SaveSettings();
        }
    }

    public void SetThroughPits(bool on)
    {
        lock (_lock)
        {
            _settings.ThroughPits = on;
            SaveSettings();
        }
    }

    // ================================================================ saved checkpoints (v0.10.1)
    /// <summary>The saved checkpoints, and the track / car driven now (the page asks for this when it opens).</summary>
    public Dictionary<string, object?> SavedView()
    {
        var current = _basic.CurrentCar();
        bool canKeep;
        lock (_lock) canKeep = (_engine == "basic" && IsTrue(_state["checkpoint"])) || (_engine == "sector" && _pitCopy);
        return new Dictionary<string, object?>
        {
            ["list"] = _basic.SavedList(), ["in_use"] = _basic.SavedName, ["can_keep"] = canKeep && _basic.HasCheckpoint,
            ["track"] = current?.Track, ["car"] = current?.Vehicle,
        };
    }

    /// <summary>Keeps the current checkpoint on disk (the position-restore copy of an exact checkpoint).</summary>
    public Dictionary<string, object?> KeepCheckpoint(string name)
    {
        string? engine;
        bool copy;
        lock (_lock) { engine = _engine; copy = _pitCopy; }
        if (engine == "sector" && !copy)
            return Fail("The app has no copy of this checkpoint yet (it was saved while the app was still getting ready). Save it again on track, then keep it.");
        if (engine is not ("basic" or "sector") || !_basic.HasCheckpoint) return Fail("Save a checkpoint on track first, then keep it.");
        var r = _basic.Keep(name);
        if (!r.Ok) return Fail(r.Message);
        string message = r.Message + (engine == "sector" ? " " + KeepExact() : "");
        Note(message, "save");
        return new Dictionary<string, object?> { ["ok"] = true, ["message"] = message };
    }

    /// <summary>v0.15.6: keeps Sector's exact checkpoint next to the kept file (the carried copy of the current checkpoint).</summary>
    private string KeepExact()
    {
        int pid;
        long seq;
        lock (_lock) { pid = _enginePid; seq = _carrySeq; }
        string? path = _basic.LastKeptPath;
        if (path == null) return "";
        if (ResetRuntime.SelectedPack is null)
            return "Without Sector's exact copy (that needs \"Exact restore after the pits\" switched on when you save).";
        if (seq <= 0 || SectorCarry.ReadData(pid) is not { } d || d.Sequence != seq)
            return "Without Sector's exact copy (none for this checkpoint - save a new one on track, then keep it).";
        if (ResetRuntime.CurrentExeHash is not { } exe || _basic.CurrentCar() is not { } car)
            return "Without Sector's exact copy (LMU's version or the car is not known right now).";
        try
        {
            SectorSaved.Write(Path.ChangeExtension(path, ".sector"), d.Data, exe, car.Track, car.Vehicle);
            lock (_lock) if (_carrySeq == seq) _keptExactSeq = seq;
            return "With Sector's exact copy.";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return "Without Sector's exact copy (" + e.Message + ").";
        }
    }

    /// <summary>Loads a saved checkpoint and drives there at once (position restore). Same track and car only.</summary>
    public async Task<Dictionary<string, object?>> UseSaved(string id)
    {
        string? engine;
        bool sound;
        lock (_lock)
        {
            if (_eacBlocked) return Fail(EacMessage);
            engine = _engine;
            sound = _settings.Sound;
            if (_pitBusy || _hold.Active) return Fail("A reset is already in progress.");
        }
        if (engine is not ("basic" or "sector")) return Fail("Start LMU and drive on track first.");
        if (engine == "basic" && Str(_state["phase"]) != "active") return Fail("Drive in offline Practice first.");
        if (_basic.Busy) return Fail("A reset is already in progress.");
        // v0.22.8: what refuses the restore is checked before the saved checkpoint replaces the current one
        if (engine == "sector")
        {
            if (!await DrivingOnTrack()) return Rejected("Drive out of the garage first - then load the saved checkpoint again.", sound);
            if (_damage.Check(exact: true, undamaged: true) is { } damaged) return Rejected(damaged, sound);
        }
        var r = _basic.UseSaved(id);
        if (!r.Ok) return Rejected(r.Message, sound);
        _attempts.Saved(DateTime.UtcNow, r.SpeedKmh);
        if (engine == "basic")
        {
            Publish(new JsonObject
            {
                ["checkpoint"] = true, ["saved_speed_kmh"] = r.SpeedKmh, ["saved_at"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0,
                ["restore_count"] = 0, ["last_event"] = "save", ["message"] = r.Message,
            });
            return await BasicRequest("restore");
        }
        // v0.15.6: with Sector's exact copy kept next to it, the checkpoint goes into LMU's carry section and the restore
        // adopts it like a checkpoint from before the pits; otherwise it is restored from the position-restore copy
        long seq = -1;
        string exactNote = "";
        string? used = _basic.LastUsedPath;
        string sectorFile = used == null ? "" : Path.ChangeExtension(used, ".sector");
        if (File.Exists(sectorFile))
        {
            int pid;
            lock (_lock) pid = _enginePid;
            if (ResetRuntime.SelectedPack is null)
                exactNote = " Position restore: Sector's exact copy needs \"Exact restore after the pits\" switched on.";
            else if (SectorSaved.Read(sectorFile, ResetRuntime.CurrentExeHash, out string why) is not { } data)
                exactNote = " Position restore: Sector's exact copy can't be used - " + why + ".";
            else if (SectorCarry.Load(pid, data, out string loadWhy) is long s)
                seq = s;
            else
                exactNote = " Position restore: " + loadWhy + ".";
        }
        lock (_lock) { _pitCopy = true; _savedInUse = true; _savedExact = seq > 0; _keptExactSeq = -1; _state["pit_restores"] = 0; _carrySeq = seq; if (seq > _seqKnown) _seqKnown = seq; }
        _damage.ResetBaseline();
        Note(r.Message + exactNote, "save");
        return await PitRestore();
    }

    public void DeleteSaved(string id) => _basic.DeleteSaved(id);

    public void OpenSavedFolder()
    {
        if (BasicReset.SavedRoot.Length == 0) return;
        Directory.CreateDirectory(BasicReset.SavedRoot);
        AppInfo.OpenPath(BasicReset.SavedRoot);
    }

    private void KeyAction(string action) => Task.Run(async () =>
    {
        var r = await RequestReset(action);
        if (r.TryGetValue("ok", out var ok) && ok is false) Note("Key: " + (r.GetValueOrDefault("error") ?? "rejected"), "rejected");
    });

    // ================================================================ listener process
    private void Launch(int pid)
    {
        string root = ResetRuntime.Workspace();
        string session = Path.Combine(root, "work", "gui", Guid.NewGuid().ToString());
        Directory.CreateDirectory(session);
        TouchFile(Path.Combine(session, "heartbeat"));
        string logs = Path.Combine(root, "logs");
        Directory.CreateDirectory(logs);
        _settings.Save();
        var psi = new ProcessStartInfo(Path.Combine(root, "python", "python.exe"))
        {
            WorkingDirectory = root,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            // the listener writes UTF-8 (PYTHONUTF8=1); without this "…" ended up as "â€¦" in the logs and messages
            StandardOutputEncoding = new System.Text.UTF8Encoding(false),
            StandardErrorEncoding = new System.Text.UTF8Encoding(false),
        };
        foreach (string a in new[]
                 {
                     Path.Combine(root, "scripts", "sector.py"), "runtime.start_reset_hotkeys", "--pid", pid.ToString(System.Globalization.CultureInfo.InvariantCulture),
                     "--save-key", _settings.SaveKey, "--restore-key", _settings.RestoreKey, "--gui-session", session,
                     "--settings-file", ResetSettings.ListenerFile, "--offline-launch-confirmed", "--allow-writes",
                 })
            psi.ArgumentList.Add(a);
        if (!_settings.Sound) psi.ArgumentList.Add("--mute");
        psi.Environment["PYTHONUTF8"] = "1";
        psi.Environment["PYTHONDONTWRITEBYTECODE"] = "1";
        psi.Environment["AR_RESET_ALL_SESSIONS"] = _settings.AllSessions ? "1" : "0";     // read by sector\ar_sessions.py
        psi.Environment["AR_FORMATION_LAP"] = _settings.AllSessions && _settings.FormationLap ? "1" : "0";     // v0.24.2 (test), read by sector\ar_sessions.py
        psi.Environment["AR_FAST_RESTORE"] = _settings.FastRestore ? "1" : "0";            // v0.22.8, read by sector\ar_fast.py
        psi.Environment["AR_PIT_FLAG"] = Path.Combine(session, "ar-pit-restore");           // read by sector\ar_pit.py
        psi.Environment["AR_HOLD_FLAG"] = Path.Combine(session, "ar-hold");                  // v0.24.0, read by sector\ar_pit.py
        psi.Environment["AR_CARRY_FLAG"] = Path.Combine(session, "ar-carry-restore");       // v0.14.0, read by sector\ar_pit.py
        psi.Environment["AR_DAMAGE_FLAG"] = DamageGuard.FlagPath(session);                  // v0.16.0, read by sector\ar_pit.py

        var log = new StreamWriter(Path.Combine(logs, $"gui-{Path.GetFileName(session)}.log"), true) { AutoFlush = true };
        var p = new Process { StartInfo = psi, EnableRaisingEvents = true };
        // v0.22.8: the last lines can still arrive after the listener ended and its log was closed
        void Line(string text)
        {
            try { lock (log) log.WriteLine(text); }
            catch (Exception e) when (e is ObjectDisposedException or IOException) { }
        }
        p.OutputDataReceived += (_, e) => { if (e.Data != null) Line(e.Data); };
        p.ErrorDataReceived += (_, e) => { if (e.Data != null) Line("ERR " + e.Data); };
        p.Exited += (_, _) => OnExited(p);
        lock (_lock)
        {
            _session = session;
            _log = log;
            _sequence = -1;
            _lastReportId = null;
            _hadCheckpoint = false;
            _pitFlagOn = false;
            _child = p;          // set before Start, so an instant exit is still seen by OnExited
        }
        try
        {
            p.Start();
        }
        catch (Exception e)
        {
            lock (_lock) _child = null;
            log.Dispose();
            p.Dispose();
            Publish("error", "Cannot start the reset listener: " + e.Message, true);
            return;
        }
        p.BeginOutputReadLine();
        p.BeginErrorReadLine();
        _damage.Start(session);
        Publish("waiting", "LMU detected. " + DriveText, true);
    }

    private void OnExited(Process p)
    {
        lock (_lock)
            if (_child != p) return;
        ReadStatus();
        _damage.Stop();
        FinishRequest(Fail("Reset listener disconnected."));
        int code;
        try { code = p.ExitCode; } catch { code = -1; }
        bool wasError;
        lock (_lock)
        {
            _child = null;
            wasError = Str(_state["phase"]) == "error";
            var log = _log;
            _log = null;
            if (log != null)
                try { lock (log) log.Dispose(); } catch { /* ignore */ }
        }
        if (_stopping || code == 0)
            Publish(new JsonObject { ["phase"] = wasError ? "error" : "stopped", ["checkpoint"] = false,
                ["message"] = wasError ? Str(_state["message"]) : "Disconnected." });
        else
        {
            // keep a trace in error.log, so "Copy log" shows it even when the listener logs are gone
            AppInfo.Log($"Reset listener stopped unexpectedly (exit code {code}, 0x{code:X8}). Last message: {Str(_state["message"])}");
            Publish(new JsonObject
            {
                ["phase"] = "error", ["checkpoint"] = false,
                ["message"] = wasError ? Str(_state["message"]) : $"The reset listener stopped (code {code}). Use Reconnect, or restart LMU.",
            });
        }
        p.Dispose();
    }

    private void ReadStatus()
    {
        string? session;
        lock (_lock) session = _session;
        if (session == null) return;
        JsonObject? value;
        try { value = JsonNode.Parse(File.ReadAllText(Path.Combine(session, "status.json"))) as JsonObject; }
        catch { return; }      // atomic replacement can briefly race a reader on Windows
        if (value == null || (int?)value["schema_version"] != 1) return;
        DateTime written;
        try { written = File.GetLastWriteTimeUtc(Path.Combine(session, "status.json")); }
        catch { written = DateTime.UtcNow; }
        long seq;
        try { seq = (long?)value["sequence"] ?? -1; } catch { return; }
        lock (_lock)
        {
            if (seq == _sequence) return;
            _sequence = seq;
        }
        Publish(value);
        TrackAttempts(value, written);
        if (value["desktop_request"] is JsonObject dr)
        {
            PendingRequest? req;
            lock (_lock) req = _request;
            if (req != null && Str(dr["id"]) == req.Id)
            {
                var r = new Dictionary<string, object?> { ["ok"] = IsTrue(dr["ok"]) };
                if (Str(dr["error"]) is string err) r["error"] = err;
                FinishRequest(r);
            }
        }
    }

    /// <summary>Feeds saves / restores to the attempt timer. Every native report has its own id, so each event is seen once;
    /// its time is the moment the listener wrote the status file (right after the game acknowledged it).</summary>
    private void TrackAttempts(JsonObject value, DateTime written)
    {
        string? rid = value["report_id"] is JsonValue rv ? rv.ToJsonString() : null;
        string? ev = Str(value["last_event"]);
        bool cp = IsTrue(value["checkpoint"]);
        bool fresh;
        lock (_lock)
        {
            fresh = rid != null && rid != _lastReportId;
            if (fresh) _lastReportId = rid;
        }
        if (fresh && ev == "save" && cp)
        {
            double? speed = value["saved_speed_kmh"] is JsonValue sv && sv.TryGetValue(out double kmh) ? kmh : null;
            _attempts.Saved(written, speed);
            Flash("save");
            _damage.MarkSave();
            _basic.LapEvent("save (exact restore)");
            _basic.MarkLap();
            PitSectorSaved();
            _ = Task.Run(() =>
            {
                try { Setup.Saved(); }
                catch (Exception e) when (e is not OutOfMemoryException) { AppInfo.Log("Setup check: " + e.Message); }
            });
        }
        else if (fresh && ev == "restore")
        {
            _attempts.Restored(written);
            Flash("restore");
            _basic.LapEvent("restore done (exact restore)");
            _basic.FixLapsAfterExact();
            NoteTiming();
        }
        else if (fresh && ev != null && (ev.Contains("reject", StringComparison.OrdinalIgnoreCase) || ev.Contains("refus", StringComparison.OrdinalIgnoreCase)))
        {
            Flash("rejected");
            bool fallback, inFlight;
            lock (_lock)
            {
                // a refused save without any exact checkpoint: keep this press's copy for the position restore
                fallback = _engine == "sector" && !cp && _settings.ThroughPits && !_eacBlocked &&
                           DateTime.UtcNow - _pitSaveAt < PitPairing;
                inFlight = _pitInFlight;
                if (fallback) { _pitConfirmedId = _pitSaveId; _pitFallback = true; }
            }
            if (!fallback) _basic.DiscardCandidate();     // the full reset kept its earlier checkpoint (and the copy of that one)
            else if (!inFlight) PitCommit();                 // otherwise committed when the copy is ready
        }
        bool lost;
        lock (_lock)
        {
            lost = _hadCheckpoint && !cp;
            _hadCheckpoint = cp;
        }
        if (lost) _attempts.CheckpointLost();
        bool savedInUse;
        lock (_lock) savedInUse = _savedInUse;            // loading a saved checkpoint ends the exact checkpoint on purpose
        if (lost && !savedInUse && PitAvailable(guard: false))
            Note(_settings.ExactAfterPits && _carrySeq > 0
                ? "LMU rebuilt the car (garage / setup change). Restore still takes you back to your checkpoint - exact if the car allows it, otherwise (in Practice) as a position restore."
                : "LMU rebuilt the car (garage / setup change). Restore still takes you back to your checkpoint - as a position restore.", "waiting");
        // v0.20.3: a save the app did not pair - say so at once (the restore after the pits uses that save's exact copy, or refuses)
        bool pairing;
        lock (_lock) pairing = _pitInFlight || DateTime.UtcNow - _pitSaveAt < PitPairing + TimeSpan.FromSeconds(5);
        if (!pairing && MissedSave() is long missed)
        {
            bool first;
            lock (_lock) { first = missed != _missedNoted; _missedNoted = missed; }
            if (first)
                AppInfo.Log($"Through the pits: Sector saved without the app pairing that save (paired {_carrySeq}, section {missed}; last report {ev ?? "-"}, fresh {fresh}, checkpoint {cp}).");
        }
    }

    private long _missedNoted = -1;
    private readonly List<(bool Fast, double Prepare, double Restore)> _restoreTimes = new();   // the last 20, for the Copy log

    /// <summary>v0.22.8: how long the restore held LMU's physics (app log and Copy log).</summary>
    private void NoteTiming()
    {
        int pid;
        lock (_lock) pid = _enginePid;
        if (SectorTiming.Read(pid) is not { RestoreMs: > 0 } t) return;
        lock (_lock)
        {
            _restoreTimes.Add((t.Fast, t.PrepareMs, t.RestoreMs));
            if (_restoreTimes.Count > 20) _restoreTimes.RemoveAt(0);
        }
        static string F(double ms) => ms.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);
        AppInfo.Log($"Exact restore: LMU's physics stood still for {F(t.RestoreMs)} ms (writing {F(t.RestoreWriteMs)} ms, {t.Fields} values), the preparation before it {F(t.PrepareMs)} ms; last save {F(t.SaveMs)} ms; fast restore {(t.Fast ? "on" : "off")}.");
    }

    private static Dictionary<string, object?> Fail(string msg) => new() { ["ok"] = false, ["error"] = msg };

    /// <summary>A refused press: the rejected sound and the red flash on the overlay, like the listener does.</summary>
    private Dictionary<string, object?> Rejected(string msg, bool sound)
    {
        if (sound) Sounds.Play("rejected");
        Flash("rejected");
        return Fail(msg);
    }

    private void FinishRequest(Dictionary<string, object?> result)
    {
        PendingRequest? pending;
        lock (_lock)
        {
            pending = _request;
            _request = null;
        }
        if (pending == null) return;
        // delete only our own unconsumed request; never retry a timed-out reset
        try
        {
            if (File.Exists(pending.File) && Str(JsonNode.Parse(File.ReadAllText(pending.File))?["id"]) == pending.Id) File.Delete(pending.File);
        }
        catch { /* the listener may already have consumed it */ }
        pending.Done.TrySetResult(result);
    }

    /// <summary>Save or restore through the listener's request file (used by the buttons in the app and by wheel buttons).</summary>
    public Task<Dictionary<string, object?>> RequestReset(string action)
    {
        if (action is not ("save" or "restore")) return Task.FromResult(Fail("Unknown reset action."));
        if (_hold.Active)                                  // v0.24.0: Restore ends the countdown
        {
            if (action == "save") return Task.FromResult(Fail("Wait until the countdown is over, then save."));
            _hold.Skip();
            return Task.FromResult(new Dictionary<string, object?> { ["ok"] = true });
        }
        bool basic;
        lock (_lock) basic = _engine == "basic";
        if (basic) return BasicRequest(action);
        if (action == "restore" && PitUsable()) return PitRestore();
        lock (_lock) if (_pitBusy) return Task.FromResult(Fail("A reset is already in progress."));
        if (action == "save") StartPitCopy();
        if (action == "save") return ListenerRequest(action, carried: false);
        return RestoreThroughListener();
    }

    /// <summary>v0.14.10: a restore through the listener (app button, wheel button). The restore pauses LMU's data for a
    /// moment, and the listener can then end the request as "Reset canceled…" although the restore itself completes:
    /// the listener's restore count is the truth, so a completed restore is never reported as rejected.</summary>
    private async Task<Dictionary<string, object?>> RestoreThroughListener()
    {
        int before = RestoreCount();
        var r = await ListenerRequest("restore", carried: false);
        return await SettleCanceled(r, before) ? new Dictionary<string, object?> { ["ok"] = true } : r;
    }

    private int RestoreCount()
    {
        lock (_lock) return _state["restore_count"] is JsonValue v && v.TryGetValue(out int n) ? n : 0;
    }

    /// <summary>True when a request that ended as canceled still restored the car (the restore count went up within 3 s).
    /// Only the listener's "Reset canceled…" endings are checked; real refusals keep their message at once.</summary>
    private async Task<bool> SettleCanceled(Dictionary<string, object?> r, int before)
    {
        if (r.TryGetValue("ok", out var ok) && ok is true) return false;
        if (r.GetValueOrDefault("error") is not string error || !error.StartsWith("Reset canceled", StringComparison.Ordinal)) return false;
        var until = DateTime.UtcNow.AddSeconds(3);
        while (DateTime.UtcNow < until || HoldRecent)
        {
            if (RestoreCount() > before)
            {
                AppInfo.Log($"Restore: the request ended with \"{error}\", but the restore completed.");
                return true;
            }
            await Task.Delay(100);
        }
        return false;
    }

    /// <summary>Sends a save / restore to the full reset's listener. carried: a restore of the checkpoint carried across
    /// a car rebuild (the listener has no checkpoint of its own yet).</summary>
    private Task<Dictionary<string, object?>> ListenerRequest(string action, bool carried)
    {
        PendingRequest req;
        lock (_lock)
        {
            if (_eacBlocked) return Task.FromResult(Fail(EacMessage));
            if (_stopping || _child == null || Str(_state["phase"]) != "active" || Str(_state["log_prefix"]) is not string host || _session == null)
                return Task.FromResult(Fail(RaceNotGreen() ?? DriveText.TrimEnd('.') + " before saving or restoring."));
            if (_request != null) return Task.FromResult(Fail("A reset is already in progress."));
            if (action == "restore" && !carried && !IsTrue(_state["checkpoint"])) return Task.FromResult(Fail("Save a checkpoint before restoring."));
            req = new PendingRequest
            {
                Id = Guid.NewGuid().ToString(), File = Path.Combine(_session, "command.json"), Deadline = DateTime.UtcNow.AddSeconds(7),
            };
            var body = new JsonObject
            {
                ["schema_version"] = 1, ["id"] = req.Id, ["action"] = action, ["host"] = host,
                ["created_at_ms"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            };
            _request = req;
            try { ResetSettings.WriteAtomic(req.File, body.ToJsonString()); }
            catch (Exception e)
            {
                _request = null;
                return Task.FromResult(Fail(e.Message));
            }
        }
        return req.Done.Task;
    }

    private void StopListener(string message)
    {
        string? session;
        lock (_lock) session = _session;
        if (session == null) return;
        FinishRequest(Fail(message));
        Publish("stopping", "Finishing the current operation…");
        TouchFile(Path.Combine(session, "stop"));
    }

    /// <summary>Cooperative shutdown: ask the listener to detach and wait for it (never kill it in the middle of a restore).</summary>
    public async Task StopAsync(TimeSpan timeout)
    {
        Process? child;
        lock (_lock)
        {
            _stopping = true;
            child = _child;
        }
        if (child == null) return;
        StopListener(AppInfo.ShortName + " is closing.");
        var until = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < until)
        {
            lock (_lock) if (_child == null) return;
            await Task.Delay(100);
        }
        AppInfo.Log("Active Reset: the listener did not stop in time; it stops on its own when its heartbeat ends.");
    }

    public bool HasListener { get { lock (_lock) return _child != null; } }

    /// <summary>Wheel / button box input; the window attaches it and forwards WM_INPUT.</summary>
    public WheelButtons Wheel => _wheel;

    private static void TouchFile(string path)
    {
        try
        {
            if (File.Exists(path)) File.SetLastWriteTimeUtc(path, DateTime.UtcNow);
            else File.WriteAllText(path, "");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    public void Dispose()
    {
        _hold.Dispose();
        try { _pitProbe.Stop(); } catch (Exception e) when (e is not OutOfMemoryException) { }
        _timer?.Dispose();
        _damage.Dispose();
        _keyTimer?.Dispose();
        _telemetry.Dispose();
        _wheel.Dispose();
        _attempts.Dispose();
    }

    // ================================================================ attempts / practice log
    public Dictionary<string, object?> AttemptsView() => _attempts.View();

    /// <summary>Finish distance in metres, or (here = true) the distance the car has driven past the checkpoint right now.</summary>
    public void SetFinish(double? metres, bool here)
    {
        double m;
        if (here)
            m = _attempts.CurrentProgress() ?? throw new UserError("Drive past your checkpoint first: the finish is set at the car's position (needs a saved checkpoint and LMU's position data).");
        else m = metres ?? throw new UserError("Enter the finish distance in metres.");
        m = AttemptTracker.Clamp(Math.Round(m));
        _attempts.FinishM = m;
        lock (_lock)
        {
            _settings.FinishM = m;
            SaveSettings();
        }
        Note($"Attempt finish set to {m:0} m after the checkpoint.", "info");
    }

    public void ClearLog() => _attempts.Clear();

    public string ExportLog()
    {
        string path = _attempts.ExportCsv();
        AppInfo.OpenPath(path, reveal: true);
        return path;
    }

    // ================================================================ actions from the app
    private void SaveSettings()
    {
        try { _settings.Save(); }
        catch (Exception e) { throw new UserError("The Active Reset settings could not be saved: " + e.Message); }
    }

    /// <summary>Active Reset is always on since v0.5; the old endpoint only restarts the search for LMU.</summary>
    public void SetEnabled(bool on)
    {
        lock (_lock)
        {
            _settings.Enabled = true;
            _blockedIdentity = null;
            _nextDiscovery = DateTime.MinValue;
        }
    }

    public void SetFolder(string dir)
    {
        if (!GameProcesses.ValidFolder(dir))
            throw new UserError($"That folder does not contain {GameProcesses.ExeName}. Choose the folder in which LMU is installed.");
        lock (_lock)
        {
            _settings.LmuFolder = Path.GetFullPath(dir);
            _blockedIdentity = null;
            SaveSettings();
        }
    }

    public void DetectFolder()
    {
        string? dir = GameProcesses.FindInstallation() ?? throw new UserError("LMU was not found in your Steam libraries. Choose the folder yourself.");
        SetFolder(dir);
    }

    public void SetKeys(string save, string restore)
    {
        var a = ResetRuntime.FindKey(save) ?? throw new UserError("Choose a single key without Ctrl, Alt or Shift.");
        var b = ResetRuntime.FindKey(restore) ?? throw new UserError("Choose a single key without Ctrl, Alt or Shift.");
        if (a.VirtualKey == b.VirtualKey) throw new UserError("Use a different key for save and restore.");
        lock (_lock)
        {
            _settings.SaveKey = a.Name;
            _settings.RestoreKey = b.Name;
            SaveSettings();          // the running listener picks this up live
        }
    }

    /// <summary>Use an own sound file for save / restore / rejected (null path = back to the default tone).</summary>
    public void SetCustomSound(string name, string? path)
    {
        if (string.IsNullOrEmpty(path)) Sounds.Clear(name); else Sounds.Import(name, path);
        Sounds.Invalidate();
        lock (_lock) _nextSoundSync = DateTime.MinValue;      // a running listener gets the new sound straight away
        Note(string.IsNullOrEmpty(path) ? $"Default {name} sound restored." : $"Custom {name} sound: {Path.GetFileName(path)}", "sound");
    }

    /// <summary>Volume of one sound (0 - 150 %); a running listener gets it straight away.</summary>
    public void SetSoundVolume(string name, int percent)
    {
        Sounds.SetVolume(name, percent);
        Sounds.Invalidate();
        lock (_lock) _nextSoundSync = DateTime.MinValue;
    }

    /// <summary>Basic reset: save and restore the car state (fuel, energy, temperatures, tyre wear) with the checkpoint.</summary>
    public void SetBasicCarState(bool on)
    {
        lock (_lock)
        {
            _settings.BasicCarState = on;
            _basic.CarStateEnabled = on;
            SaveSettings();
        }
    }

    /// <summary>Basic reset: restore speed and gear (on a suitable straight), or always restore standing still.</summary>
    public void SetBasicSpeed(bool on)
    {
        lock (_lock)
        {
            _settings.BasicRestoreSpeed = on;
            SaveSettings();
        }
    }

    /// <summary>Practice only, or all offline sessions. A running listener reconnects with the new setting.</summary>
    public void SetAllSessions(bool on)
    {
        bool restart;
        lock (_lock)
        {
            if (_settings.AllSessions == on) return;
            _settings.AllSessions = on;
            _basic.AllSessions = on;
            SaveSettings();
            restart = _child != null;
            _blockedIdentity = null;
            _nextDiscovery = DateTime.MinValue;
        }
        Note(on ? "Active Reset now also works in offline Qualifying, Warm-up and Race." : "Active Reset now only works in offline Practice.", "info");
        if (restart) StopListener("Reconnecting with the new session setting…");
    }

    /// <summary>v0.24.2 (test): save and restore during a race's formation lap too. A running listener reconnects.</summary>
    public void SetFormationLap(bool on)
    {
        bool restart;
        lock (_lock)
        {
            if (_settings.FormationLap == on) return;
            _settings.FormationLap = on;
            SaveSettings();
            restart = _child != null;
            _blockedIdentity = null;
            _nextDiscovery = DateTime.MinValue;
        }
        Note((on ? "Formation lap (test) on." : "Formation lap off.") + (restart ? " The reset reconnects - save a new checkpoint." : ""), "info");
        if (restart) StopListener("Reconnecting with the formation lap " + (on ? "on…" : "off…"));
    }

    public void SetTray(bool on)
    {
        lock (_lock)
        {
            _settings.TrayOnMinimize = on;
            SaveSettings();
        }
    }

    /// <summary>Minimizing hides the window to the notification area: Active Reset switched on + setting.</summary>
    public bool TrayWanted { get { lock (_lock) return _settings.TrayOnMinimize; } }

    /// <summary>One line for the tray tooltip.</summary>
    public string ShortStatus()
    {
        lock (_lock)
        {
            string phase = Str(_state["phase"]) ?? "";
            string word = phase switch
            {
                "active" => IsTrue(_state["checkpoint"]) ? "ready, checkpoint saved" : "ready", "paused" => "paused",
                "waiting" or "idle" => "waiting for LMU", "starting" => "connecting", "blocked" => "blocked (Easy Anti-Cheat)",
                "error" => "error - open the app", "off" => "off", _ => phase,
            };
            return word;
        }
    }

    public void SetSound(bool on)
    {
        lock (_lock)
        {
            _settings.Sound = on;
            SaveSettings();
        }
    }

    public void CaptureButton(string action)
    {
        if (action is not ("save" or "restore")) throw new UserError("Unknown action.");
        lock (_lock) _lastCaptureNote = null;
        _wheel.StartCapture(action);
    }

    public void CancelCapture() => _wheel.CancelCapture();

    public void ClearButton(string action)
    {
        lock (_lock)
        {
            if (action == "save") _settings.SaveButton = null;
            else if (action == "restore") _settings.RestoreButton = null;
            else throw new UserError("Unknown action.");
            SaveSettings();
        }
    }

    public void Reconnect()
    {
        lock (_lock)
        {
            if (_child != null) return;
            _blockedIdentity = null;
            _eacBlocked = false;
            _basic.ForgetProbe();
            _state["blocked_reason"] = null;
            _nextDiscovery = DateTime.MinValue;
        }
        Publish("idle", "Reconnecting…", true);
    }

    /// <summary>Open the game executable directly (not Steam's EAC launcher); discovery confirms that it started without EAC.
    /// v0.10.1: LMU is only started once Steam is logged in and no Easy Anti-Cheat from an earlier session is left - in
    /// either case Steam would restart the game the normal way, with Easy Anti-Cheat.</summary>
    public void LaunchGame()
    {
        if (!GameProcesses.ValidFolder(_settings.LmuFolder))
            throw new UserError("Choose your Le Mans Ultimate folder under Setup first.");
        if (GameProcesses.Discover(null, all: true).Count > 0)
        {
            lock (_lock) _gameRunning = true;
            return;
        }
        lock (_lock)
        {
            if (_launching || _gameRunning) return;
            _launching = true;
            _launchError = "";
            _launchStage = "Getting ready…";
            _launchDeadline = DateTime.UtcNow.AddMinutes(3);       // the steps below set their own, shorter deadline
        }
        _ = Task.Run(LaunchSteps);
    }

    public const string SteamRestartedMessage =
        "Steam restarted LMU with Easy Anti-Cheat. Close LMU, wait until it has closed completely, then press Open LMU without EAC again.";

    private void LaunchStage(string? stage) { lock (_lock) _launchStage = stage; }

    private void LaunchFailed(string message)
    {
        lock (_lock) { _launching = false; _launchStage = null; _launchError = message; }
        Note(message, "launch");
    }

    private async Task LaunchSteps()
    {
        try
        {
            // 1. Easy Anti-Cheat of an earlier LMU session closes a few seconds after the game
            if (GameProcesses.EacRunning())
            {
                LaunchStage("Waiting for Easy Anti-Cheat of the last LMU session to close…");
                var until = DateTime.UtcNow.AddSeconds(60);
                while (GameProcesses.EacRunning() && DateTime.UtcNow < until) await Task.Delay(500);
                if (GameProcesses.Discover(null, all: true).Count > 0) { LaunchStage(null); lock (_lock) _launching = false; return; }
                if (GameProcesses.EacRunning())
                {
                    LaunchFailed("Easy Anti-Cheat is still running from an earlier LMU session. Close LMU completely (or restart the PC), then try again.");
                    return;
                }
            }
            // 2. Steam logged in: a game started before that is restarted by Steam - with Easy Anti-Cheat
            if (!GameProcesses.SteamReady())
            {
                if (!GameProcesses.SteamRunning())
                {
                    LaunchStage("Starting Steam…");
                    if (!GameProcesses.StartSteam()) { LaunchFailed("Steam could not be started. Start Steam, wait until it has logged in, then try again."); return; }
                }
                else LaunchStage("Waiting for Steam to log in…");
                var until = DateTime.UtcNow.AddSeconds(120);
                while (!GameProcesses.SteamReady() && DateTime.UtcNow < until) await Task.Delay(1000);
                if (!GameProcesses.SteamReady())
                {
                    LaunchFailed("Steam is not logged in. Log in to Steam, then press Open LMU without EAC again.");
                    return;
                }
                LaunchStage("Steam is ready - starting LMU…");
                await Task.Delay(5000);                   // Steam keeps starting up for a moment after the login
            }
            // 3. the game itself
            Process? p;
            try
            {
                p = Process.Start(new ProcessStartInfo(Path.Combine(_settings.LmuFolder, GameProcesses.ExeName))
                {
                    WorkingDirectory = _settings.LmuFolder, UseShellExecute = false,
                });
            }
            catch (Exception e)
            {
                LaunchFailed("Could not start LMU: " + e.Message);
                return;
            }
            lock (_lock)
            {
                _launchStage = "Starting Le Mans Ultimate…";
                _launchDeadline = DateTime.UtcNow.AddSeconds(45);
            }
            Note("Starting LMU without Easy Anti-Cheat…", "launch");
            if (p == null) return;
            // 4. LMU that closes again at once and comes back with Easy Anti-Cheat was restarted by Steam
            using (p)
            {
                using var quick = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                try { await p.WaitForExitAsync(quick.Token); }
                catch (OperationCanceledException) { return; }        // still running after 30 s: a normal start
            }
            var watch = DateTime.UtcNow.AddSeconds(30);
            while (DateTime.UtcNow < watch)
            {
                if (GameProcesses.EacRunning()) { LaunchFailed(SteamRestartedMessage); return; }
                if (GameProcesses.Discover(_settings.LmuFolder).Count > 0)
                {
                    await Task.Delay(3000);                 // Easy Anti-Cheat may come up a moment after the game
                    if (GameProcesses.EacRunning()) LaunchFailed(SteamRestartedMessage);
                    return;
                }
                await Task.Delay(500);
            }
        }
        catch (Exception e) { AppInfo.Log("Open LMU without EAC: " + e.Message); }
        finally { lock (_lock) _launchStage = null; }
    }

    public void OpenLogs()
    {
        string dir = Path.Combine(ResetRuntime.Workspace(), "logs");
        Directory.CreateDirectory(dir);
        AppInfo.OpenPath(dir);
    }

    /// <param name="log">v0.22.8: false = only the newest checkpoint of the practice log (all other pages show no more).</param>
    public Dictionary<string, object?> View(bool log = true)
    {
        lock (_lock)
        {
            string? problem = ResetRuntime.Problem(ResetRuntime.BundledDir);
            return new Dictionary<string, object?>
            {
                ["status"] = _state.DeepClone(),
                ["saved_name"] = _basic.SavedName,
                ["events"] = _events.Select(e => new Dictionary<string, object?>(e)).ToList(),
                ["listener"] = _child != null,
                ["request_pending"] = _request != null,
                ["game"] = new Dictionary<string, object?>
                {
                    ["running"] = _gameRunning, ["count"] = _gameCount, ["eac"] = _gameEac, ["launching"] = _launching, ["error"] = _launchError,
                    ["stage"] = _launchStage,
                },
                ["settings"] = new Dictionary<string, object?>
                {
                    ["enabled"] = _settings.Enabled, ["lmu_folder"] = _settings.LmuFolder,
                    ["lmu_folder_ok"] = GameProcesses.ValidFolder(_settings.LmuFolder),
                    ["save_key"] = _settings.SaveKey, ["restore_key"] = _settings.RestoreKey, ["sound"] = _settings.Sound,
                    ["custom_sounds"] = Sounds.View(), ["sound_volume"] = Sounds.Volumes(),
                    ["basic_restore_speed"] = _settings.BasicRestoreSpeed, ["basic_car_state"] = _settings.BasicCarState,
                    ["basic_car"] = _basic.CarStatusView(), ["through_pits"] = _settings.ThroughPits, ["basic_require_released"] = _settings.BasicRequireReleased, ["lap_fix"] = _settings.LapFix, ["pit_test"] = _settings.PitTest, ["pit_test_running"] = _pitProbe.Running, ["fast_restore"] = _settings.FastRestore,
                    ["pause"] = new Dictionary<string, object?>
                    {
                        ["seconds"] = _settings.PauseSeconds, ["max"] = ResumeHold.MaxSeconds, ["sound"] = _settings.PauseSound,
                        ["style"] = _settings.PauseSoundStyle, ["styles"] = CountdownSounds.Styles.Select(s => new Dictionary<string, object?> { ["id"] = s.Id, ["name"] = s.Name }).ToList(),
                        ["volume"] = Sounds.Volume("countdown"), ["ready"] = _hold.Ready, ["problem"] = _hold.Problem,
                        ["exact"] = _engine != "sector" || ResetRuntime.SelectedPack is not null,
                    },
                    ["fast_restore_module"] = _engine != "sector" ? null : ResetRuntime.SelectedPack is not null, ["exact_after_pits"] = _settings.ExactAfterPits, ["all_sessions"] = _settings.AllSessions, ["formation_lap"] = _settings.FormationLap, ["tray"] = _settings.TrayOnMinimize,
                    ["overlay"] = new Dictionary<string, object?>
                    {
                        ["show"] = _settings.Overlay, ["auto_hide"] = _settings.OverlayAutoHide, ["lock"] = _settings.OverlayLock,
                        ["scale"] = _settings.OverlayScale, ["opacity"] = _settings.OverlayOpacity,
                        ["moved"] = _settings.OverlayX != null, ["preview"] = _overlayMove,
                        ["hide_off_track"] = _settings.OverlayHideOffTrack,
                        ["off_track"] = _settings.OverlayHideOffTrack ? _telemetry.OffTrack() : null,
                    },
                    ["save_button"] = ResetSettings.ButtonJson(_settings.SaveButton),
                    ["restore_button"] = ResetSettings.ButtonJson(_settings.RestoreButton),
                },
                ["attempts"] = _attempts.View(log),
                ["capture"] = _wheel.CaptureAction, ["capture_note"] = _lastCaptureNote,
                ["devices"] = _wheel.DeviceNames(),
                ["devices_problem"] = _wheel.Problem,
                ["keys"] = ResetRuntime.Keys().Select(k => k.Name).ToList(),
                ["runtime"] = new Dictionary<string, object?>
                {
                    ["ok"] = problem == null, ["problem"] = problem, ["revision"] = ResetRuntime.ModuleRevision,
                    ["build"] = ResetRuntime.SelectedPack?.Name ?? ResetRuntime.SupportedBuild, ["source"] = "Sector 1.0.0 by illandiii (MIT licence), energy-restore build",
                    // v0.20.0: the LMU version the exact restore knows the installed game as (without the exe's hash) and Steam's build number
                    ["lmu_version"] = ResetRuntime.SelectedPack is { } pk ? System.Text.RegularExpressions.Regex.Replace(pk.Name, @"\s*\(build [^)]*\)", "").Trim() : null,
                    ["steam_build"] = GameProcesses.SteamBuild(_settings.LmuFolder),
                },
            };
        }
    }
}
