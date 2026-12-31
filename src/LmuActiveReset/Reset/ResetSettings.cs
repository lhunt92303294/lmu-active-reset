// LMU Active Reset - (c) 2026 anonymous developer.
using System.Text.Json;
using System.Text.Json.Nodes;

namespace LmuActiveReset.Reset;

/// <summary>Active Reset settings (%APPDATA%\LMU Active Reset\reset.json), plus the key file the reset listener reads.</summary>
public sealed class ResetSettings
{
    public bool Enabled = true;            // Active Reset is always on (waits for LMU); kept for older reset.json files
    public string LmuFolder = "";
    public string SaveKey = "F6", RestoreKey = "F7";
    public bool Sound = true;
    public bool AllSessions = true;
    // AllSessions: also offline Qualifying, Warm-up and Race (not only Practice)
    public bool FormationLap;              // v0.24.2 (test): save and restore during a race's formation lap too; off by default
    public bool TrayOnMinimize = true;     // minimize to the notification area while Active Reset is on
    // status overlay (a small window on top of LMU)
    public bool Overlay;                   // status overlay switched on (off until the user switches it on)
    public bool OverlayAutoHide = true;    // only while LMU is running
    public bool OverlayLock;               // locked = clicks go through to the game
    public bool OverlayHideOffTrack = true; // hide while the driver is in the pits or in the menus
    public bool BasicCarState = true;      // Basic reset: save and restore fuel, energy, temperatures and tyre wear
    public bool BasicRestoreSpeed = true;  // Basic reset: restore speed and gear when the checkpoint allows it
    public bool ThroughPits = true;
    public bool PitTest = false;           // v0.12.0-test: the read-only pit test (Sector's exact restore off meanwhile)
    public bool ExactAfterPits = true;     // v0.14.0 (test): Sector's exact restore after the pits (Active Reset build of the module); on by default since v0.16.0
    public bool FastRestore;               // v0.22.8 (test): the fast mode of the exact restore; off by default
    public int PauseSeconds;               // v0.24.0: LMU waits this long after a restore (0 = off, at most 10)
    public bool PauseSound;                // ... with countdown sounds (off until the user switches them on, like the overlay)
    public string PauseSoundStyle = CountdownSounds.Default;    // ... which one (CountdownSounds.Styles)
    public bool LapFix = true;             // after a restore, put LMU's lap count back to the checkpoint's lap
    public bool BasicRequireReleased;      // Basic reset: only restore with released pedals and a centred wheel (off by default)        // full reset: keep a copy of the checkpoint that survives a garage visit (setup change)
    public double OverlayScale = 1.0;      // 0.8 - 1.6
    public double OverlayOpacity = 0.72;   // background opacity 0.3 - 1
    public double? OverlayX, OverlayY;     // top-left in WPF units; null = top centre of the main screen
    public double FinishM = 400;           // attempt timer: finish distance after the checkpoint (m)
    public ButtonBinding? SaveButton, RestoreButton;

    public static string FilePath => Path.Combine(AppInfo.ConfigDir, "reset.json");

    /// <summary>Key file in the format of Sector's settings (save_key, restore_key, sound); the listener re-reads it live.</summary>
    public static string ListenerFile => Path.Combine(AppInfo.ConfigDir, "reset-listener-keys.json");

    private static ButtonBinding? ReadButton(JsonNode? n)
    {
        if (n is not JsonObject o) return null;
        try
        {
            return new ButtonBinding((string?)o["device"] ?? "", (int?)o["mid"] ?? 0, (int?)o["pid"] ?? 0, (int?)o["button"] ?? 0);
        }
        catch (Exception e) when (e is FormatException or InvalidOperationException) { return null; }
    }

    private static JsonObject? WriteButton(ButtonBinding? b) =>
        b == null ? null : new JsonObject { ["device"] = b.Device, ["mid"] = b.Mid, ["pid"] = b.Pid, ["button"] = b.Button };

    public static ResetSettings Load()
    {
        var s = new ResetSettings();
        try
        {
            if (File.Exists(FilePath) && JsonNode.Parse(File.ReadAllText(FilePath)) is JsonObject o)
            {
                s.Enabled = true;                  // v0.5: no on/off switch any more
                s.LmuFolder = (string?)o["lmu_folder"] ?? "";
                string sk = (string?)o["save_key"] ?? "F6", rk = (string?)o["restore_key"] ?? "F7";
                var a = ResetRuntime.FindKey(sk);
                var b = ResetRuntime.FindKey(rk);
                if (a != null && b != null && a.VirtualKey != b.VirtualKey) { s.SaveKey = a.Name; s.RestoreKey = b.Name; }
                s.Sound = (bool?)o["sound"] ?? true;
                s.AllSessions = (bool?)o["all_sessions"] ?? true;
                s.FormationLap = (bool?)o["formation_lap"] ?? false;
                s.TrayOnMinimize = (bool?)o["tray"] ?? true;
                s.FinishM = AttemptTracker.Clamp((double?)o["finish_m"] ?? 400);
                s.BasicRestoreSpeed = (bool?)o["basic_restore_speed"] ?? true;
                s.BasicCarState = (bool?)o["basic_car_state"] ?? true;
                s.ThroughPits = (bool?)o["through_pits"] ?? true;
                s.BasicRequireReleased = (bool?)o["basic_require_released"] ?? false;
                s.LapFix = (bool?)o["lap_fix"] ?? true;
                s.FastRestore = (bool?)o["fast_restore"] ?? false;
                s.PauseSeconds = ResumeHold.Clamp((int?)o["pause_seconds"] ?? 0);
                s.PauseSound = (bool?)o["pause_sound"] ?? false;
                s.PauseSoundStyle = (string?)o["pause_sound_style"] is { } style && CountdownSounds.Known(style) ? style : CountdownSounds.Default;
                s.PitTest = (bool?)o["pit_test"] ?? false;
                // v0.16.0: on by default - switched on once for settings written before (they always held "false")
                s.ExactAfterPits = o["exact_after_pits_default_on"] is null || ((bool?)o["exact_after_pits"] ?? true);
                if (o["overlay"] is JsonObject ov)
                {
                    s.Overlay = (bool?)ov["show"] ?? false;
                    s.OverlayAutoHide = (bool?)ov["auto_hide"] ?? true;
                    s.OverlayLock = (bool?)ov["lock"] ?? false;
                    s.OverlayHideOffTrack = (bool?)ov["hide_off_track"] ?? true;
                    s.OverlayScale = ClampScale((double?)ov["scale"] ?? 1.0);
                    s.OverlayOpacity = ClampOpacity((double?)ov["opacity"] ?? 0.72);
                    s.OverlayX = (double?)ov["x"];
                    s.OverlayY = (double?)ov["y"];
                }
                s.SaveButton = ReadButton(o["save_button"]);
                s.RestoreButton = ReadButton(o["restore_button"]);
            }
        }
        catch (Exception e) when (e is IOException or JsonException or InvalidOperationException or FormatException)
        {
            AppInfo.Log("reset.json: " + e.Message);
        }
        if (!GameProcesses.ValidFolder(s.LmuFolder)) s.LmuFolder = GameProcesses.FindInstallation() ?? s.LmuFolder;
        return s;
    }

    public void Save()
    {
        var o = new JsonObject
        {
            ["enabled"] = Enabled, ["lmu_folder"] = LmuFolder, ["save_key"] = SaveKey, ["restore_key"] = RestoreKey, ["sound"] = Sound,
            ["save_button"] = WriteButton(SaveButton), ["restore_button"] = WriteButton(RestoreButton),
            ["finish_m"] = FinishM, ["all_sessions"] = AllSessions, ["formation_lap"] = FormationLap, ["tray"] = TrayOnMinimize, ["basic_restore_speed"] = BasicRestoreSpeed, ["basic_car_state"] = BasicCarState,
            ["through_pits"] = ThroughPits, ["basic_require_released"] = BasicRequireReleased, ["lap_fix"] = LapFix, ["pit_test"] = PitTest, ["pause_seconds"] = PauseSeconds, ["pause_sound"] = PauseSound, ["pause_sound_style"] = PauseSoundStyle, ["fast_restore"] = FastRestore, ["exact_after_pits"] = ExactAfterPits, ["exact_after_pits_default_on"] = true,
            ["overlay"] = new JsonObject
            {
                ["show"] = Overlay, ["auto_hide"] = OverlayAutoHide, ["lock"] = OverlayLock, ["hide_off_track"] = OverlayHideOffTrack,
                ["scale"] = OverlayScale,
                ["opacity"] = OverlayOpacity, ["x"] = OverlayX, ["y"] = OverlayY,
            },
        };
        WriteAtomic(FilePath, o.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        var listener = new JsonObject { ["save_key"] = SaveKey, ["restore_key"] = RestoreKey, ["sound"] = Sound, ["reduce_motion"] = false };
        WriteAtomic(ListenerFile, listener.ToJsonString());
    }

    public static double ClampScale(double v) => double.IsFinite(v) ? Math.Clamp(v, 0.8, 1.6) : 1.0;

    public static double ClampOpacity(double v) => double.IsFinite(v) ? Math.Clamp(v, 0.3, 1.0) : 0.72;

    public static void WriteAtomic(string path, string text)
    {
        string tmp = path + "." + Guid.NewGuid().ToString("N")[..8] + ".tmp";
        try
        {
            File.WriteAllText(tmp, text);
            File.Move(tmp, path, true);
        }
        finally
        {
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch { /* ignore */ }
        }
    }

    public static Dictionary<string, object?>? ButtonJson(ButtonBinding? b) =>
        b == null ? null : new Dictionary<string, object?> { ["device"] = b.Device, ["button"] = b.Button, ["label"] = $"Button {b.Button} · {b.Device}" };
}
