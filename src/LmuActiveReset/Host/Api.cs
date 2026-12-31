// LMU Active Reset - (c) 2026 anonymous developer.
using System.Text.Json.Nodes;
using LmuActiveReset.Reset;

namespace LmuActiveReset.Host;

/// <summary>JSON endpoints of the front end.</summary>
public sealed class Api
{
    private readonly AppState _st;
    private readonly ResetController _reset;
    private readonly Updater _updates;
    private readonly Logger.TelemetryLogger _logger;
    private readonly BopService _bop = new();      // v0.20.0: the BoP page
    private readonly LaunchService _launch;        // v0.21.0: the Launch page

    public Api(AppState state, ResetController reset, Updater updates, Logger.TelemetryLogger logger)
    {
        _st = state;
        _reset = reset;
        _launch = new LaunchService(reset);
        _updates = updates;
        _logger = logger;
    }

    private static Dictionary<string, object?> Empty() => new();

    private static string Req(JsonObject body, string key) =>
        J.Has(body, key) ? J.Str(J.Get(body, key)) : throw new KeyNotFoundException(key);

    public object? Call(string name, JsonObject b)
    {
        switch (name)
        {
            case "state": return _st.View();
            case "ping": return new Dictionary<string, object?> { ["ok"] = true };
            case "update/state": return _updates.View();
            case "update/check": _updates.CheckSoon(true); return _updates.View();
            case "update/install": _updates.Install(); return _updates.View();
            case "update/releases": return _updates.Releases(J.Bool(J.Get(b, "force")));          // v0.18.0: the version history
            case "update/install-version": _updates.InstallVersion(Req(b, "version")); return _updates.View();
            case "fs": return _st.ListDir(J.Str(J.Get(b, "path")), J.Bool(J.Get(b, "show_all")), J.Str(J.Get(b, "kind")), _reset.LmuFolder, _logger.LogFolder);
            case "settings": _st.UpdateSettings(b); return Empty();
            case "log": return AppState.OpenLogFolder();
            case "licences": return AppState.LicenceText();
            case "support/log": return SupportLog.Copy(_reset);
            case "support/reveal": SupportLog.Reveal(); return Empty();
            case "motec/fix":   // v0.16.4: rebuild the lap beacons of a MoTeC log recorded with restores
            {
                var r = MotecLapFix.Fix(Req(b, "path"));
                _st.RememberFolder("motec", Req(b, "path"));
                return new Dictionary<string, object?>
                {
                    ["output"] = r.Output, ["restores"] = r.Restores, ["exact"] = r.Exact, ["estimated"] = r.Estimated, ["splits"] = r.Splits, ["notes"] = r.Notes,
                    ["laps"] = r.Laps.Select(l => new Dictionary<string, object?>
                        { ["n"] = l.Number, ["lmu_lap"] = l.LmuLap, ["start"] = l.Start, ["length"] = l.Length, ["full"] = l.Full, ["source"] = l.Source }).ToList(),
                };
            }
            case "motec/convert":   // v0.17.0: an LMU telemetry recording (.duckdb) to a MoTeC log (.ld)
            {
                var r = MotecConvert.Convert(Req(b, "path"), J.Bool(J.Get(b, "all_channels")));
                _st.RememberFolder("duckdb", Req(b, "path"));
                return new Dictionary<string, object?>
                {
                    ["output"] = r.Output, ["channels"] = r.Channels, ["duration"] = r.Duration, ["restores"] = r.Restores,
                    ["splits"] = r.Splits, ["exact"] = r.Exact, ["estimated"] = r.Estimated, ["lap_record"] = r.LapRecord, ["fastest"] = r.Fastest,
                    // v0.23.0: the car setup LMU stored in the recording
                    ["setup"] = r.Setup == null ? null : new Dictionary<string, object?>
                    {
                        ["car"] = r.Setup.Car,
                        ["sections"] = r.Setup.Sections.Select(s => new Dictionary<string, object?>
                            { ["name"] = s.Name, ["items"] = s.Items.Where(i => i.Text.Length > 0).Select(i => new object[] { i.Name, i.Text }).ToList() }).ToList(),
                    },
                    ["laps"] = r.Laps.Select(l => new Dictionary<string, object?>
                        { ["n"] = l.Number, ["lmu_lap"] = l.LmuLap, ["start"] = l.Start, ["length"] = l.Length, ["full"] = l.Full, ["source"] = l.Source }).ToList(),
                };
            }
            case "motec/setup":   // v0.23.0: the car setup of a recording as a setup file (.svm)
            {
                var (output, carFound) = MotecConvert.SaveSetup(Req(b, "path"), _reset.LmuFolder);
                return new Dictionary<string, object?> { ["output"] = output, ["car_found"] = carFound };
            }
            case "telemetry/reveal":   // v0.17.3: show a fixed or converted MoTeC file in Explorer
            {
                string f = Req(b, "path");
                if (!File.Exists(f)) throw new UserError("That file is no longer there.");
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", "/select,\"" + Path.GetFullPath(f) + "\"") { UseShellExecute = true });
                return Empty();
            }
            // ---------------------------------------------------------------- telemetry logger (v0.19.0)
            case "logger/state": return _logger.View();
            case "logger/settings": _logger.Update(b); return _logger.View();
            case "logger/folder": _logger.OpenFolder(); return Empty();
            case "logger/channels": return _logger.Channels();     // v0.20.0: the rate of every channel (Advanced)
            case "bop": return _bop.View(J.Bool(J.Get(b, "check")));   // v0.20.0: Balance of Performance
            // ---------------------------------------------------------------- v0.21.0: Launch
            case "launch": return _launch.View(J.Bool(J.Get(b, "refresh")));
            case "launch/draft": return _launch.SetDraft(J.Obj(J.Get(b, "draft")) ?? throw new KeyNotFoundException("draft"));
            case "launch/copy": return _launch.CopyFromLmu();
            case "launch/start": return _launch.Start();
            case "launch/preset/save": return _launch.SavePreset(Req(b, "name"), J.Str(J.Get(b, "summary")));
            case "launch/preset/load": return _launch.LoadPreset(Req(b, "name"));
            case "launch/preset/delete": return _launch.DeletePreset(Req(b, "name"));
            case "launch/preset/folder": _launch.OpenPresetFolder(); return Empty();
            case "launch/livery/name": return _launch.NameLivery(Req(b, "livery_id"), J.Str(J.Get(b, "name")));
            case "launch/livery/forget": return _launch.ForgetLivery(Req(b, "livery_id"));
            // ---------------------------------------------------------------- Active Reset
            case "reset/state": return _reset.View(J.Bool(J.Get(b, "log"), true));
            case "reset/enable": _reset.SetEnabled(J.Bool(J.Get(b, "on"))); return _reset.View();
            case "reset/folder": _reset.SetFolder(J.Str(J.Get(b, "path"))); return _reset.View();
            case "reset/detect": _reset.DetectFolder(); return _reset.View();
            case "reset/keys": _reset.SetKeys(Req(b, "save"), Req(b, "restore")); return _reset.View();
            case "reset/sound": _reset.SetSound(J.Bool(J.Get(b, "on"))); return _reset.View();
            case "reset/countdown-test": Sounds.PlayCountdownPreview(); return Empty();
            case "reset/sound-test": Sounds.Play(J.Str(J.Get(b, "name"), "save")); return Empty();
            case "reset/sound-import": _reset.SetCustomSound(Req(b, "name"), Req(b, "path")); return _reset.View();
            case "reset/sound-clear": _reset.SetCustomSound(Req(b, "name"), null); return _reset.View();
            case "reset/sound-volume": _reset.SetSoundVolume(Req(b, "name"), (int)Math.Round(J.Num(J.Get(b, "volume")))); return _reset.View();
            case "reset/capture": _reset.CaptureButton(Req(b, "action")); return _reset.View();
            case "reset/capture-cancel": _reset.CancelCapture(); return _reset.View();
            case "reset/clear-button": _reset.ClearButton(Req(b, "action")); return _reset.View();
            case "reset/launch": _reset.LaunchGame(); return _reset.View();
            case "reset/reconnect": _reset.Reconnect(); return _reset.View();
            case "reset/logs": _reset.OpenLogs(); return Empty();
            case "reset/tray": _reset.SetTray(J.Bool(J.Get(b, "on"))); return _reset.View();
            case "reset/overlay": _reset.SetOverlay(b); return _reset.View();
            case "reset/basic-speed": _reset.SetBasicSpeed(J.Bool(J.Get(b, "on"))); return _reset.View();
            case "reset/basic-car": _reset.SetBasicCarState(J.Bool(J.Get(b, "on"))); return _reset.View();
            case "reset/basic-released": _reset.SetBasicReleased(J.Bool(J.Get(b, "on"))); return _reset.View();
            case "reset/lap-fix": _reset.SetLapFix(J.Bool(J.Get(b, "on"))); return _reset.View();
            case "reset/pit-test": _reset.SetPitTest(J.Bool(J.Get(b, "on"))); return _reset.View();
            case "reset/exact-after-pits": _reset.SetExactAfterPits(J.Bool(J.Get(b, "on"))); return _reset.View();
            case "reset/fast-restore": _reset.SetFastRestore(J.Bool(J.Get(b, "on"))); return _reset.View();
            case "reset/pause":
                _reset.SetPause(J.Has(b, "seconds") ? (int)Math.Round(J.Num(J.Get(b, "seconds"))) : null, J.Has(b, "sound") ? J.Bool(J.Get(b, "sound")) : null,
                    J.Has(b, "style") ? J.Str(J.Get(b, "style"), "") : null);
                if (J.Has(b, "volume")) _reset.SetPauseVolume((int)Math.Round(J.Num(J.Get(b, "volume"))));
                return _reset.View();
            case "reset/through-pits": _reset.SetThroughPits(J.Bool(J.Get(b, "on"))); return _reset.View();
            case "reset/formation-lap": _reset.SetFormationLap(J.Bool(J.Get(b, "on"))); return _reset.View();
            case "reset/all-sessions": _reset.SetAllSessions(J.Bool(J.Get(b, "on"))); return _reset.View();
            case "reset/finish":
                _reset.SetFinish(J.Has(b, "m") ? (double?)J.Num(J.Get(b, "m")) : null, J.Bool(J.Get(b, "here")));
                return _reset.View();
            case "reset/log-clear": _reset.ClearLog(); return _reset.View();
            case "reset/log-export": return new Dictionary<string, object?> { ["path"] = _reset.ExportLog() };
            case "reset/action":
            {
                var task = _reset.RequestReset(Req(b, "action"));
                // a restore from the copy (after the garage, or a saved checkpoint) stops and restarts the exact restore: longer
                return task.Wait(TimeSpan.FromSeconds(25)) ? task.Result : new Dictionary<string, object?> { ["ok"] = false, ["error"] = "No answer from the reset listener." };
            }
            case "reset/saved": return _reset.SavedView();
            case "reset/saved-keep": return _reset.KeepCheckpoint(J.Str(J.Get(b, "name")));
            case "reset/saved-delete": _reset.DeleteSaved(Req(b, "id")); return _reset.SavedView();
            case "reset/saved-folder": _reset.OpenSavedFolder(); return Empty();
            case "reset/saved-use":
            {
                var task = _reset.UseSaved(Req(b, "id"));
                return task.Wait(TimeSpan.FromSeconds(25)) ? task.Result : new Dictionary<string, object?> { ["ok"] = false, ["error"] = "The restore is taking long - see Activity." };
            }
            default: throw new UnknownEndpoint();
        }
    }
}
