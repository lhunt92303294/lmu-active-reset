using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Nodes;
using InactiveReset.Core;
using LmuActiveReset.Reset;

namespace LmuActiveReset.Host;

/// <summary>The Launch page (v0.21.0; v0.22.0: set up with LMU closed). The page edits the app's own session setup (the
/// "draft", kept in launch-draft.json): track, car and livery, sessions, track state, weather, opponents and rules. Start
/// opens LMU if needed (without Easy Anti-Cheat), waits for its main menu, puts the draft into LMU's menu through LMU's own
/// menu interface (track, car, sessions, settings, grid), writes the track state, RealRoad time scale, race length and
/// weather into LMU's session preset and loads the session - all on this PC (nothing online).
/// Team liveries: LMU's menu stores your last chosen team livery (car, livery id, number) in its own storage file; the
/// app only reads those two entries. When that livery is on LMU's selected car, LMU's session preset tells its paint
/// (the same three values LMU's own car picker sends), which the app remembers so it can select that livery itself.</summary>
public sealed class LaunchService
{
    private static readonly HttpClient Http = new(new HttpClientHandler { UseProxy = false }) { BaseAddress = new Uri("http://127.0.0.1:6397/"), Timeout = TimeSpan.FromSeconds(10) };
    private static readonly JsonSerializerOptions Pretty = new() { WriteIndented = true };
    // settings that are a number LMU takes directly (minutes, %, counts); start times are minutes of the day
    private static readonly HashSet<string> Numeric = ["SESSSET_AI_Strength", "SESSSET_Damage_Multi", "SESSSET_Num_Opponents", "SESSSET_Practice_Length",
        "SESSSET_Qualify_Length", "SESSSET_cuts_allowed", "SESSSET_tires_available_in_garage", "SESSSET_race_time"];
    private static readonly HashSet<string> Clock = ["SESSSET_practice1_starting_time", "SESSSET_qualify_starting_time", "SESSSET_race_starting_time"];
    // the menu settings the page sets (the track state and RealRoad time scale go into LMU's preset instead: their lists differ per session)
    private static readonly HashSet<string> DraftKeys = ["SESSSET_Practice_Length", "SESSSET_Qualify_Length", "SESSSET_practice1_starting_time",
        "SESSSET_qualify_starting_time", "SESSSET_race_starting_time", "SESSSET_private_prac", "SESSSET_private_qual", "SESSSET_formation", "SESSSET_Grid_Position",
        "SESSSET_Num_Opponents", "SESSSET_AI_Strength", "SESSSET_Damage_Multi", "SESSSET_Tire_Wear", "SESSSET_tire_warmers", "SESSSET_tires_available_in_garage",
        "SESSSET_Fuel_Usage", "SESSSET_race_timescale", "SESSSET_flag_rules", "SESSSET_cut_rules", "SESSSET_Mech_Failures", "SESSSET_AI_Aggression", "SESSSET_cuts_allowed"];
    private static readonly string[] Sessions = ["PRACTICE", "QUALIFY", "RACE"];
    // LMU's preset names per session: weather block, RealRoad time scale
    private static readonly Dictionary<string, (string Weather, string Scale)> PresetNames = new()
    {
        ["PRACTICE"] = ("Practice", "RealRoadTimeScalePractice"), ["QUALIFY"] = ("Qualifying", "RealRoadTimeScaleQualifying"), ["RACE"] = ("Race", "RealRoadTimeScaleRace"),
    };
    // starting track state (LMU's RealRoad files)
    private static readonly string[] Grips = ["preset:SATURATED.RRBIN", "preset:HEAVY.RRBIN", "preset:MEDIUM.RRBIN", "preset:LIGHT.RRBIN", "green", "natural"];

    private readonly ResetController _reset;
    private readonly object _lock = new();
    private JsonObject? _catalog;               // tracks + cars (read in the menu; kept on disk for when LMU is closed)
    private DateTime _catalogAt = DateTime.MinValue;
    private string? _busy, _progress, _error;
    private readonly Dictionary<string, string> _teamSeen = new();   // team livery: last seen choice per source in LMU's storage
    private string? _plainPick, _teamError, _teamLogged;           // a car the app put in LMU since its last pick there, last read error, last logged choices
    private DateTime _paintTry = DateTime.MinValue;
    private string? _appLivery, _readError, _navLogged;     // the team livery the app last put on LMU's car (with _plainPick)
    private JsonObject? _labels;                // LMU's labels seen per setting value; "__keys": the settings LMU's menu has

    public LaunchService(ResetController reset) => _reset = reset;

    private const int CatalogFormat = 3;
    private const string EacText = "LMU is running with Easy Anti-Cheat, so Active Reset can't work in it. Close LMU, then press Start session again (the app starts it without Easy Anti-Cheat).";
    private const double IntroKeySeconds = 19, IntroLoadSeconds = 26;   // after LMU's menu screen starts (its intro: 5 + 5 + 12.75 s)
    private static string CatalogFile => Path.Combine(AppInfo.ConfigDir, "launch-catalog.json");
    private static string NamesFile => Path.Combine(AppInfo.ConfigDir, "team-liveries.json");
    // v0.21.4: every team livery seen in LMU's storage (livery id -> car, number; v0.22.0: its paint when learned)
    private static string KnownFile => Path.Combine(AppInfo.ConfigDir, "team-liveries-seen.json");
    private static string DraftFile => Path.Combine(AppInfo.ConfigDir, "launch-draft.json");
    private static string LabelsFile => Path.Combine(AppInfo.ConfigDir, "launch-labels.json");
    public static string PresetDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "LMU Active Reset", "Launch presets");

    // ------------------------------------------------------------------ view
    public JsonObject View(bool refresh)
    {
        string state = State();
        if (state == "menu")
        {
            try
            {
                if (refresh || _catalog == null || DateTime.UtcNow - _catalogAt > TimeSpan.FromMinutes(10)) ReadCatalog();
                bool idle; lock (_lock) idle = _busy == null;
                if (idle)
                {
                    var menu = _reset.LaunchMenu();
                    var setup = menu.SetupAsync().GetAwaiter().GetResult();
                    Learn(menu, setup);
                }
            }
            catch (Exception e) when (e is GateException or HttpRequestException or TaskCanceledException or InvalidOperationException or JsonException)
            {
                // reading LMU's menu is only for the lists and labels: logged once, the page stays usable
                bool log; lock (_lock) { log = _readError != e.Message; _readError = e.Message; }
                if (log) AppInfo.Log("Launch: LMU's menu could not be read: " + e.Message);
            }
        }
        lock (_lock)
        {
            _catalog ??= LoadCatalog();
            _labels ??= J.LoadFile(LabelsFile);
            return new JsonObject
            {
                ["lmu"] = new JsonObject { ["state"] = state, ["running"] = _reset.LmuRunning },
                ["busy"] = _busy, ["progress"] = _progress, ["error"] = _error,
                ["tracks"] = _catalog?["tracks"]?.DeepClone() ?? new JsonArray(),
                ["cars"] = _catalog?["cars"]?.DeepClone() ?? new JsonArray(),
                ["draft"] = LoadDraft(),
                ["labels"] = _labels.DeepClone(),
                ["team_liveries"] = TeamLiveries(),
                ["presets"] = Presets(),
                ["preset_folder"] = PresetDir,
            };
        }
    }

    /// <summary>closed / starting / menu / other / loading / session.</summary>
    private string State()
    {
        if (!_reset.LmuRunning) return "closed";
        try
        {
            var nav = JsonNode.Parse(Http.GetStringAsync("navigation/state").GetAwaiter().GetResult()) as JsonObject;
            var s = nav?["state"] as JsonObject;
            bool loading = nav?["loadingStatus"]?["loading"] is JsonValue lv && lv.TryGetValue(out bool l) && l;
            string Str(string k) => s?[k] is JsonValue v && v.TryGetValue(out string? t) ? t ?? "" : "";
            string seen = $"{Str("navigationState")} / {Str("gameState")} / {Str("settingMode")}{(loading ? " / loading" : "")}";
            bool log; lock (_lock) { log = seen != _navLogged; _navLogged = seen; }
            if (log) AppInfo.Log("Launch: LMU's menu state: " + seen + ".");
            // v0.22.1: LMU's main menu counts also while its last session is still loaded there (LMU keeps it after you
            // leave a session to the main menu)
            if (Str("navigationState") == "NAV_MAIN_MENU" && !loading)
                return Str("settingMode") == "SETTING_GRANDPRIX" ? "menu" : "other";
            return loading ? "loading" : "session";
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException) { return "starting"; }
    }

    /// <summary>What LMU's menu shows (in its main menu): the labels of the current values (LMU only tells those, so the
    /// page's lists learn LMU's own words), the team livery paint, and the first draft.</summary>
    private void Learn(LmuSessionClient menu, JsonObject setup)
    {
        lock (_lock)
        {
            _labels ??= J.LoadFile(LabelsFile);
            bool changed = false;
            var keys = new JsonArray();
            if (setup["settings"] is JsonObject settings)
                foreach (var (key, v) in settings)
                {
                    keys.Add(key);
                    if (v?["currentValue"] is not JsonValue cv || !cv.TryGetValue(out double value) || v["stringValue"] is not JsonValue sv ||
                        !sv.TryGetValue(out string? label) || string.IsNullOrWhiteSpace(label) || label.Length > 60) continue;
                    if (_labels[key] is not JsonObject l) _labels[key] = l = new JsonObject();
                    string idx = value.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
                    if (J.Str(l[idx]) != label) { l[idx] = label; changed = true; }
                }
            // the sky's words (the page's weather uses LMU's sky values)
            if (setup["weather"] is JsonObject weather)
                foreach (var (_, nodes) in weather)
                    if (nodes is JsonObject n)
                        foreach (var (_, node) in n)
                            if (node?["WNV_SKY"] is JsonObject sky && sky["currentValue"] is JsonValue scv && scv.TryGetValue(out double sv2) &&
                                sky["stringValue"] is JsonValue ssv && ssv.TryGetValue(out string? sl) && !string.IsNullOrWhiteSpace(sl) && sl.Length <= 60)
                            {
                                if (_labels["WNV_SKY"] is not JsonObject l) _labels["WNV_SKY"] = l = new JsonObject();
                                string idx = sv2.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
                                if (J.Str(l[idx]) != sl) { l[idx] = sl; changed = true; }
                            }
            if (_labels["__keys"]?.ToJsonString() != keys.ToJsonString()) { _labels["__keys"] = keys; changed = true; }
            if (changed) J.SaveFile(LabelsFile, _labels);
        }
        LearnTeam(menu);
        if (!File.Exists(DraftFile))
        {
            // the first time LMU's menu is seen: start from LMU's setup, with the default track state
            var d = FromSetup(setup, null);
            SaveDraft(d);
            AppInfo.Log("Launch: the launch setup starts from LMU's current setup (saturated, static track).");
        }
    }

    /// <summary>v0.22.7: a team livery's paint is its livery id, as LMU's own start sends it (LMU stores the id of each pick).
    /// The team name that goes with it is taken from LMU's session preset only when the preset shows that same livery
    /// (Player.CUSTOMLIVERY.paintBlobID = the livery id): with several teams, a name never lands on another team's livery.</summary>
    private void LearnTeam(LmuSessionClient menu)
    {
        lock (_lock) { if (DateTime.UtcNow - _paintTry < TimeSpan.FromSeconds(20)) return; _paintTry = DateTime.UtcNow; }
        if (J.LoadFile(KnownFile).Count == 0) return;
        var preset = menu.RequestPresetAsync().GetAwaiter().GetResult();
        var cl = At(At(preset, "Player"), "CUSTOMLIVERY") as JsonObject;
        string paint = cl == null ? "" : S(cl, "paintBlobID"), team = cl == null ? "" : S(cl, "teamName").Trim();
        lock (_lock)
        {
            if (paint.Length == 0 || team.Length is 0 or > 80 || J.TryLoadFile(KnownFile) is not { } known || known[paint] is not JsonObject k || S(k, "team") == team) return;
            k["team"] = team;
            J.SaveFile(KnownFile, known);
            AppInfo.Log($"Launch: team livery {paint} (#{S(k, "number")}) is from team {team}.");
        }
    }

    /// <summary>The paint LMU's car picker sends for a team livery (paintBlobID = the livery id, team name, number), or null
    /// for a livery the app doesn't know.</summary>
    private static JsonObject? PaintFor(string livery)
    {
        var known = J.LoadFile(KnownFile);
        if (known[livery] is not JsonObject k || S(k, "vehicle").Length == 0) return null;
        return new JsonObject { ["paintBlobID"] = livery, ["teamName"] = TeamOf(known, livery), ["vehicleNumber"] = S(k, "number") };
    }

    /// <summary>The team name of a livery: learned for it, else (v0.22 files) the one learned with its own paint, else the
    /// team name most often learned (the team you drive for most), else empty.</summary>
    private static string TeamOf(JsonObject known, string livery)
    {
        if (known[livery] is JsonObject k)
        {
            if (S(k, "team").Length > 0) return S(k, "team");
            if (k["paint"] is JsonObject old && S(old, "paintBlobID") == livery && S(old, "teamName").Length > 0) return S(old, "teamName");
        }
        return known.Select(p => p.Value is JsonObject o ? S(o, "team") : "").Where(t => t.Length > 0)
                    .GroupBy(t => t).OrderByDescending(g => g.Count()).Select(g => g.Key).FirstOrDefault() ?? "";
    }

    /// <summary>The team name learned for this livery itself (null when not known).</summary>
    private static string? OwnTeam(JsonObject known, string livery) =>
        known[livery] is JsonObject k ? (S(k, "team").Length > 0 ? S(k, "team")
            : k["paint"] is JsonObject old && S(old, "paintBlobID") == livery && S(old, "teamName").Length > 0 ? S(old, "teamName") : null) : null;

    private void ReadCatalog()
    {
        var all = JsonNode.Parse(Http.GetStringAsync("rest/sessions/getAllVehicles").GetAwaiter().GetResult()) as JsonArray ?? [];
        var race = JsonNode.Parse(Http.GetStringAsync("rest/race/car").GetAwaiter().GetResult()) as JsonArray ?? [];
        var tracks = JsonNode.Parse(Http.GetStringAsync("rest/race/track").GetAwaiter().GetResult()) as JsonArray ?? [];
        var cars = new JsonArray();
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var c in all.OfType<JsonObject>())
        {
            if (!(c["isOwned"] is JsonValue ov && ov.TryGetValue(out bool owned) && owned)) continue;
            string id = S(c, "id");
            if (id.Length == 0 || !ids.Add(id)) continue;
            cars.Add(Car(id, S(c, "fullPathTree"), S(c, "desc"), S(c, "team"), S(c, "number"), S(c, "liveryName"),
                c["classes"]?.ToJsonString().Contains("Default_Custom_Livery") == true));
        }
        // the custom livery cars are only in LMU's car list; their id is the car file's name
        foreach (var c in race.OfType<JsonObject>())
        {
            if (!(c["owned"] is JsonValue ov && ov.TryGetValue(out bool owned) && owned)) continue;
            string file = S(c, "vehFile");
            if (file.Length == 0) continue;
            string id = Path.GetFileNameWithoutExtension(file);
            if (!ids.Add(id)) continue;
            string name = c["displayProperties"]?["displayName"] is JsonValue dn && dn.TryGetValue(out string? d) ? d ?? "" : S(c, "name");
            var m = System.Text.RegularExpressions.Regex.Match(name, @"#(\d+)");
            cars.Add(Car(id, S(c, "fullPathTree"), name, name.Contains("Custom Team") ? "Custom Team" : name, m.Success ? m.Groups[1].Value : "", "",
                name.Contains("Custom Team", StringComparison.OrdinalIgnoreCase)));
        }
        var tlist = new JsonArray();
        foreach (var t in tracks.OfType<JsonObject>())
        {
            if (!(t["owned"] is JsonValue ov && ov.TryGetValue(out bool owned) && owned)) continue;
            if (S(t, "type").Equals("Showroom", StringComparison.OrdinalIgnoreCase)) continue;      // LMU's livery showroom is not a track
            var dp = t["displayProperties"] as JsonObject;
            // venue: "Paul Ricard Circuit"; layout: "Paul Ricard - 1A-V2" (LMU's own names; the top-level shortName has a version)
            string venue = dp != null ? S(dp, "shortName") : "";
            if (venue.Length == 0) venue = System.Text.RegularExpressions.Regex.Replace(S(t, "shortName"), @"\s+\d+(\.\d+)+$", "");
            string layout = dp != null ? S(dp, "name") : "";
            if (layout.Length == 0) layout = S(t, "name");
            if (venue.Length == 0) venue = layout;
            string id = S(t, "id");
            if (id.Length == 0 || layout.Length == 0) continue;
            // LMU names its main version of a circuit after the event ("24 Heures du Mans", "6 Hours of Portimao"); its own
            // code (sceneDesc) ends in WEC or ELMS for those. Show the circuit with that series, like LMU's menu shows the circuit.
            string scene = S(t, "sceneDesc"), evt = layout;
            var series = System.Text.RegularExpressions.Regex.Match(scene, @"(WEC|ELMS)$");
            if (series.Success) layout = venue + " · " + series.Value;
            string length = double.TryParse(S(t, "length"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double km) && km > 0
                ? km.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture) : "";
            tlist.Add(new JsonObject { ["id"] = id, ["venue"] = venue, ["layout"] = layout, ["length_km"] = length, ["scene"] = scene, ["event"] = evt });
        }
        var cat = new JsonObject { ["format"] = CatalogFormat, ["tracks"] = tlist, ["cars"] = cars, ["read"] = DateTime.UtcNow.ToString("O") };
        lock (_lock) { _catalog = cat; _catalogAt = DateTime.UtcNow; }
        try { File.WriteAllText(CatalogFile, cat.ToJsonString()); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    private static JsonObject Car(string id, string path, string desc, string team, string number, string livery, bool custom)
    {
        var parts = path.Split(',').Select(p => p.Trim()).ToArray();
        string series = parts.ElementAtOrDefault(0) ?? "";
        string cls = parts.ElementAtOrDefault(1) ?? "";
        cls = cls.StartsWith("LMP2", StringComparison.Ordinal) ? "LMP2" : cls;
        var year = System.Text.RegularExpressions.Regex.Match(series, @"(20\d\d)");
        return new JsonObject
        {
            ["id"] = id, ["cls"] = cls, ["cls_raw"] = parts.ElementAtOrDefault(1) ?? "", ["model"] = parts.ElementAtOrDefault(2) ?? desc, ["series"] = series,
            ["season"] = year.Success ? int.Parse(year.Value) : 0, ["desc"] = desc, ["team"] = team, ["number"] = number,
            ["livery"] = livery, ["custom"] = custom,
        };
    }

    private static JsonObject? LoadCatalog()
    {
        try
        {
            // a list saved by an older version (0.21.0 had the tracks without names) is read again from LMU
            var c = File.Exists(CatalogFile) ? JsonNode.Parse(File.ReadAllText(CatalogFile)) as JsonObject : null;
            return c?["format"] is JsonValue f && f.TryGetValue(out int n) && n == CatalogFormat ? c : null;
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return null; }
    }

    private static string S(JsonObject o, string k) => o[k] is JsonValue v && v.TryGetValue(out string? s) ? s ?? "" : "";

    // ------------------------------------------------------------------ team livery (read-only from LMU's menu storage)
    private static readonly (string Key, string Source)[] LiveryKeys =
        [(".lmu.raceWeekend.customLivery", "race weekend"), (".lmu.online.customLivery", "online")];

    /// <summary>LMU's stored team livery choices (its single-player car picker, and its online screens), for the cars in
    /// LMU's car list. Only these entries of LMU's storage file are read (it also holds LMU's login tokens).</summary>
    private JsonArray TeamLiveries()
    {
        var list = new JsonArray();
        try
        {
            if (string.IsNullOrEmpty(_reset.LmuFolder)) return list;
            string file = Path.Combine(_reset.LmuFolder, "coherent_local_storage.json");
            if (!File.Exists(file)) return list;
            string json;
            // LMU keeps this file open while it runs: read it with sharing allowed
            using (var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var sr = new StreamReader(fs))
                json = sr.ReadToEnd();
            var store = JsonNode.Parse(json) as JsonObject;
            var names = J.LoadFile(NamesFile);
            JsonObject? known = null;
            var seenNow = new List<string>();
            foreach (var (suffix, source) in LiveryKeys)
            {
                if (StoredText(store, suffix.TrimStart('.')) is not string text) continue;
                var v = JsonNode.Parse(text) as JsonObject;
                string vehicle = v == null ? "" : S(v, "vehicleId"), livery = v == null ? "" : S(v, "liveryId");
                if (vehicle.Length == 0 || livery.Length == 0) continue;
                seenNow.Add(source + " " + vehicle);
                if (list.OfType<JsonObject>().Any(o => S(o, "livery_id") == livery && string.Equals(S(o, "vehicle"), vehicle, StringComparison.OrdinalIgnoreCase))) continue;
                var car = (_catalog?["cars"] as JsonArray)?.OfType<JsonObject>().FirstOrDefault(c => string.Equals(S(c, "id"), vehicle, StringComparison.OrdinalIgnoreCase));
                string seen = vehicle + "|" + livery;
                if (!_teamSeen.TryGetValue(source, out var before) || before != seen)
                {
                    _teamSeen[source] = seen;
                    if (_plainPick != null && string.Equals(_plainPick, vehicle, StringComparison.OrdinalIgnoreCase)) _plainPick = null;  // picked again in LMU
                }
                string number = v == null ? "" : S(v, "vehicleNumber");
                list.Add(new JsonObject
                {
                    ["source"] = source, ["vehicle"] = vehicle, ["livery_id"] = livery, ["number"] = number, ["current"] = true,
                    ["model"] = car == null ? null : S(car, "model"), ["name"] = names[livery]?.DeepClone(),
                    // the app picked this car itself since (without the paint): LMU now shows it plain
                    ["replaced"] = _plainPick != null && string.Equals(_plainPick, vehicle, StringComparison.OrdinalIgnoreCase),
                });
                Remember(livery, vehicle, number);
                known = null;
                ((JsonObject)list[^1]!)["pickable"] = true;
                ((JsonObject)list[^1]!)["team"] = OwnTeam(known ??= J.LoadFile(KnownFile), livery);
            }
            // the team liveries seen before (not LMU's current choice): still listed, to be picked in LMU's car picker
            known ??= J.LoadFile(KnownFile);
            foreach (var (livery, info) in known)
            {
                if (info is not JsonObject k || list.OfType<JsonObject>().Any(o => S(o, "livery_id") == livery)) continue;
                string vehicle = S(k, "vehicle");
                var car = (_catalog?["cars"] as JsonArray)?.OfType<JsonObject>().FirstOrDefault(c => string.Equals(S(c, "id"), vehicle, StringComparison.OrdinalIgnoreCase));
                list.Add(new JsonObject
                {
                    ["source"] = "seen", ["vehicle"] = vehicle, ["livery_id"] = livery, ["number"] = S(k, "number"), ["current"] = false,
                    ["model"] = car == null ? null : S(car, "model"), ["name"] = names[livery]?.DeepClone(), ["replaced"] = false,
                    ["pickable"] = vehicle.Length > 0, ["team"] = OwnTeam(known, livery),
                });
            }
            string summary = seenNow.Count == 0 ? "none" : string.Join(", ", seenNow);
            if (summary != _teamLogged) { _teamLogged = summary; AppInfo.Log("Launch: LMU's stored team livery choices: " + summary + "."); }
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException or InvalidOperationException)
        {
            if (_teamError != e.Message) { _teamError = e.Message; AppInfo.Log("Launch: LMU's team livery choice could not be read: " + e.Message); }
        }
        return list;
    }

    private static void Remember(string livery, string vehicle, string number)
    {
        if (J.TryLoadFile(KnownFile) is not { } known) return;      // not readable now: kept as it is, seen again next time
        if (known[livery] is JsonObject k && S(k, "vehicle") == vehicle && S(k, "number") == number) return;
        var entry = new JsonObject { ["vehicle"] = vehicle, ["number"] = number, ["seen"] = DateTime.UtcNow.ToString("O") };
        if (OwnTeam(known, livery) is string team) entry["team"] = team;   // same livery: same team
        known[livery] = entry;
        J.SaveFile(KnownFile, known);
    }

    /// <summary>Removes a remembered team livery (and its name) from the app's list.</summary>
    public JsonObject ForgetLivery(string liveryId)
    {
        lock (_lock)
        {
            if (J.TryLoadFile(KnownFile) is { } known && known.Remove(liveryId)) J.SaveFile(KnownFile, known);
            if (J.TryLoadFile(NamesFile) is { } names && names.Remove(liveryId)) J.SaveFile(NamesFile, names);
        }
        return View(false);
    }

    /// <summary>One entry of LMU's menu storage. The file groups entries under the menu's address
    /// ({"http://127.0.0.1:6397": {"lmu.raceWeekend.customLivery": "..."}}); a flat "address.entry" key is accepted too.</summary>
    private static string? StoredText(JsonObject? store, string name)
    {
        if (store == null) return null;
        foreach (var (key, value) in store)
        {
            if (value is JsonObject group && group[name] is JsonValue inner && inner.TryGetValue(out string? t1)) return t1;
            if (value is JsonObject group2 && group2[name] is JsonObject obj) return obj.ToJsonString();
            if ((key == name || key.EndsWith("." + name, StringComparison.Ordinal)) && value is JsonValue flat && flat.TryGetValue(out string? t2)) return t2;
        }
        return null;
    }

    /// <summary>The stored team livery that is on LMU's selected car now (null when the selected car has none).</summary>
    private JsonObject? TeamLiveryOn(string? carId)
    {
        if (carId == null) return null;
        lock (_lock)
            return TeamLiveries().OfType<JsonObject>().FirstOrDefault(o => o["current"] is JsonValue c && c.TryGetValue(out bool cur) && cur &&
                                                                          string.Equals(S(o, "vehicle"), carId, StringComparison.OrdinalIgnoreCase) &&
                                                                          !(o["replaced"] is JsonValue r && r.TryGetValue(out bool b) && b));
    }

    public JsonObject NameLivery(string liveryId, string name)
    {
        if (liveryId.Length is 0 or > 64) throw new ArgumentException("Unknown livery.");
        name = name.Trim();
        lock (_lock)
        {
            var names = J.TryLoadFile(NamesFile) ?? throw new InvalidOperationException("The list of livery names can't be read right now. Try again.");
            if (name.Length == 0) names.Remove(liveryId); else names[liveryId] = name.Length > 60 ? name[..60] : name;
            J.SaveFile(NamesFile, names);
        }
        return View(false);
    }

    // ------------------------------------------------------------------ draft (the app's own setup, editable with LMU closed)
    private static JsonObject LoadDraft()
    {
        var d = J.LoadFile(DraftFile);
        return d.Count == 0 ? Sanitize(new JsonObject()) : Sanitize(d);
    }

    private static void SaveDraft(JsonObject d) => J.SaveFile(DraftFile, Sanitize(d));

    public JsonObject SetDraft(JsonObject draft)
    {
        lock (_lock) if (_busy != null) throw new InvalidOperationException("Wait until the launch has finished.");
        SaveDraft(draft);
        lock (_lock) _error = null;
        return View(false);
    }

    private static JsonNode? At(JsonNode? n, string key) => n is JsonObject o ? o[key] : null;

    /// <summary>A number from JSON, whether read from a file or made by the app (an int value doesn't read as a double).</summary>
    private static double? Dbl(JsonNode? n) =>
        n is JsonValue v && (v.TryGetValue(out double x) || double.TryParse(v.ToJsonString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out x)) &&
        double.IsFinite(x) ? x : null;

    /// <summary>Only the known fields, each checked (the draft also comes from preset files shared by others).</summary>
    private static JsonObject Sanitize(JsonObject src)
    {
        static string? Id(JsonNode? n, int max, bool alnum = false) =>
            n is JsonValue v && v.TryGetValue(out string? s) && s is { Length: > 0 } && s.Length <= max && (!alnum || s.All(char.IsAsciiLetterOrDigit)) ? s : null;
        static double? Num(JsonNode? n, double min, double max) => Dbl(n) is double x ? Math.Clamp(x, min, max) : null;
        var d = new JsonObject { ["format"] = 2 };
        d["track"] = Id(src["track"], 200);
        d["car"] = Id(src["car"], 200);
        d["team_livery"] = Id(src["team_livery"], 64, alnum: true);
        var amounts = new JsonObject();
        foreach (var s in Sessions)
            if (Num(At(src["amounts"], s), 0, 1) is double a) amounts[s] = (int)Math.Round(a);
        if (amounts.Count == 0) { amounts["PRACTICE"] = 1; amounts["QUALIFY"] = 0; amounts["RACE"] = 0; }
        d["amounts"] = amounts;
        var settings = new JsonObject();
        if (src["settings"] is JsonObject ss)
            foreach (var (k, v) in ss)
                if (DraftKeys.Contains(k) && Num(v, -3, 100000) is double x) settings[k] = Math.Abs(x - Math.Round(x)) < 1e-9 ? (int)Math.Round(x) : x;
        d["settings"] = settings;
        if (Num(src["race_minutes"], 1, 1440) is double rm) d["race_minutes"] = (int)Math.Round(rm);
        var grip = new JsonObject();
        var scale = new JsonObject();
        var weather = new JsonObject();
        foreach (var s in Sessions)
        {
            string? g = At(src["grip"], s) is JsonValue gv && gv.TryGetValue(out string? gs) ? Grips.FirstOrDefault(x => x.Equals(gs, StringComparison.OrdinalIgnoreCase)) : null;
            // no grip / scale at all (a new setup): saturated and static; a session without one keeps LMU's
            grip[s] = g != null ? (JsonNode)JsonValue.Create(g)! : (src["grip"] is JsonObject) ? null : (JsonNode)JsonValue.Create(Grips[0])!;
            double? sc = Num(At(src["scale"], s), 0, 15);
            scale[s] = sc is double scv ? (JsonNode)JsonValue.Create(Math.Round(scv)) : (src["scale"] is JsonObject) ? null : (JsonNode)JsonValue.Create(0.0);
            if (At(src["weather"], s) is JsonObject w)
            {
                var o = new JsonObject();
                if (Num(w["sky"], 0, 10) is double sky) o["sky"] = (int)Math.Round(sky);
                if (Num(w["rain"], 0, 100) is double rain) o["rain"] = (int)Math.Round(rain);
                if (Num(w["temp"], -20, 60) is double temp) o["temp"] = (int)Math.Round(temp);
                // v0.22.2: one weather per part of the session (LMU's weather slots: start ... finish)
                if (w["slots"] is JsonArray slots && slots.Count > 0)
                {
                    var list = new JsonArray();
                    foreach (var slot in slots.Take(8))
                        list.Add(new JsonObject
                        {
                            ["sky"] = (int)Math.Round(Num(At(slot, "sky"), 0, 10) ?? Num(o["sky"], 0, 10) ?? 0),
                            ["rain"] = (int)Math.Round(Num(At(slot, "rain"), 0, 100) ?? Num(o["rain"], 0, 100) ?? 0),
                            ["temp"] = (int)Math.Round(Num(At(slot, "temp"), -20, 60) ?? Num(o["temp"], -20, 60) ?? 22),
                        });
                    o["slots"] = list;
                }
                if (o.Count > 0) weather[s] = o;
            }
        }
        d["grip"] = grip; d["scale"] = scale; d["weather"] = weather;
        if (src["classes"] is JsonArray cl)
            d["classes"] = new JsonArray(cl.Select(c => Id(c, 40)).Where(c => c != null).Distinct().Take(20).Select(c => (JsonNode)JsonValue.Create(c)!).ToArray());
        else d["classes"] = null;
        d["full_grid"] = src["full_grid"] is JsonValue fg && fg.TryGetValue(out bool f) && f;
        return d;
    }

    /// <summary>A draft from LMU's menu setup (and its session preset when given: track state, time scale, race length, weather).</summary>
    private JsonObject FromSetup(JsonObject setup, JsonObject? preset)
    {
        var sel = setup["selection"] as JsonObject;
        string? car = sel?["selectedCar"]?["id"] is JsonValue cv && cv.TryGetValue(out string? c) ? c : null;
        var team = TeamLiveryOn(car);
        string? livery = team != null ? S(team, "livery_id") : null;
        lock (_lock)
            if (team == null && _appLivery != null && string.Equals(_plainPick, car, StringComparison.OrdinalIgnoreCase)) livery = _appLivery;   // the app's start put it there
        var d = new JsonObject
        {
            ["track"] = sel?["trackInfo"]?["id"]?.DeepClone(), ["car"] = car, ["team_livery"] = livery,
            ["amounts"] = setup["amounts"]?.DeepClone(), ["classes"] = sel?["classesSelection"]?.DeepClone(), ["full_grid"] = sel?["fullGrid"]?.DeepClone(),
        };
        var settings = new JsonObject();
        if (setup["settings"] is JsonObject all)
            foreach (var (k, v) in all)
                if (DraftKeys.Contains(k) && v?["currentValue"] is JsonValue x) settings[k] = x.DeepClone();
        d["settings"] = settings;
        if (setup["settings"]?["SESSSET_race_time"]?["currentValue"] is JsonValue rt) d["race_minutes"] = rt.DeepClone();
        if (preset != null)
        {
            var rc = At(At(preset, "Player"), "Race Conditions") as JsonObject;
            if (d["race_minutes"] == null && At(At(At(preset, "Player"), "Game Options"), "Race Time") is JsonValue rtime) d["race_minutes"] = rtime.DeepClone();
            JsonObject grip = new(), scale = new(), weather = new();
            foreach (var s in Sessions)
            {
                var (wname, sname) = PresetNames[s];
                var block = At(At(preset, "Weather"), wname) as JsonObject;
                grip[s] = At(block?["Road"], "RealRoad")?.DeepClone();
                scale[s] = rc?[sname]?.DeepClone();
                if (block?["Weather"] is JsonArray slots && slots.FirstOrDefault() is JsonObject first)
                {
                    var w = new JsonObject { ["sky"] = first["Sky"]?.DeepClone(), ["rain"] = first["RainChance"]?.DeepClone(), ["temp"] = first["Temperature"]?.DeepClone() };
                    // weather that changes during the session: every slot
                    var each = slots.OfType<JsonObject>().Select(x => new JsonObject { ["sky"] = x["Sky"]?.DeepClone(), ["rain"] = x["RainChance"]?.DeepClone(), ["temp"] = x["Temperature"]?.DeepClone() }).ToList();
                    if (each.Any(x => x.ToJsonString() != each[0].ToJsonString())) w["slots"] = new JsonArray(each.Select(x => (JsonNode)x).ToArray());
                    weather[s] = w;
                }
            }
            d["grip"] = grip; d["scale"] = scale; d["weather"] = weather;
        }
        // without the preset (a new draft): no grip / scale, so Sanitize gives the defaults saturated and static
        return Sanitize(d);
    }

    /// <summary>Copies LMU's current setup into the draft (LMU in its main menu).</summary>
    public JsonObject CopyFromLmu()
    {
        lock (_lock) if (_busy != null) throw new InvalidOperationException("Wait until the launch has finished.");
        if (State() != "menu") throw new GateException("Open LMU's main menu to copy its setup.");
        var menu = _reset.LaunchMenu();
        var setup = menu.SetupAsync().GetAwaiter().GetResult();
        Learn(menu, setup);
        var preset = menu.RequestPresetAsync().GetAwaiter().GetResult();
        SaveDraft(FromSetup(setup, preset));
        AppInfo.Log("Launch: LMU's current setup was copied into the launch setup.");
        return View(false);
    }

    // ------------------------------------------------------------------ start
    public JsonObject Start()
    {
        lock (_lock)
        {
            if (_busy != null) return View(false);
            _busy = "Starting…"; _progress = null; _error = null;
        }
        var draft = LoadDraft();
        _ = Task.Run(async () =>
        {
            try
            {
                // v0.22.7: LMU's intro (logos, partners, boot video, then "Press any button") runs on fixed timers in LMU's
                // menu screen from the moment that screen starts, about 23 s; a session loaded before LMU's screen reaches
                // its main menu stays hidden behind it. The screen's start is seen live: it loads its files from LMU's menu
                // interface on this PC, so LMU's own connections to port 6397 appear. From there: Shift (no function in
                // LMU's menus) from 19 s, the session loaded at 26 s - on any PC, however long LMU takes to get there.
                if (_reset.LmuWithEac) throw new GateException(EacText);
                bool launched = !_reset.LmuRunning;
                if (launched)
                {
                    // the app's own start (without Easy Anti-Cheat, which the reset needs) - not Steam's
                    Progress("Starting Le Mans Ultimate…");
                    _reset.LaunchGame();
                }
                int firstSeen = launched ? 0 : LmuInput.MenuScreenConnections();
                DateTime? signal = null, menuAt = null;
                var until = DateTime.UtcNow.AddMinutes(6);
                while (true)
                {
                    if (signal == null && firstSeen == 0 && LmuInput.MenuScreenConnections() > 0) signal = DateTime.UtcNow;
                    string st = State();
                    if (st == "menu")
                    {
                        menuAt ??= DateTime.UtcNow;
                        // the screen's connections come within a second of LMU's menu answering
                        if (signal != null || firstSeen != 0 || DateTime.UtcNow - menuAt.Value > TimeSpan.FromSeconds(5)) break;
                    }
                    else
                    {
                        if (st == "starting" && firstSeen < 0) firstSeen = LmuInput.MenuScreenConnections();
                        // v0.22.8: why LMU didn't start (Steam not logged in, restarted with Easy Anti-Cheat...) - at once, not after 6 minutes
                        if (_reset.LmuWithEac) throw new GateException(EacText);
                        if (launched && _reset.LaunchProblem is { } problem) throw new GateException(problem);
                        if (DateTime.UtcNow > until) throw new GateException("LMU did not reach its main menu within 6 minutes.");
                        Progress(st is "session" or "loading" ? "LMU is in a session: go back to its main menu…" : st == "other" ? "Waiting for LMU's single-player menu…"
                            : _reset.LmuRunning ? "Waiting for LMU's main menu…" : "Waiting for LMU to start…");
                    }
                    await Task.Delay(250);
                }
                // LMU started by the app, or started less than 75 s ago (for example with Open LMU just before)
                var started = LmuInput.LmuStartedUtc();
                bool fresh = launched || (started != null && DateTime.UtcNow - started.Value < TimeSpan.FromSeconds(75));
                if (fresh)
                {
                    string how;
                    DateTime from;
                    if (signal != null) { from = signal.Value; how = "LMU's menu screen started"; }
                    else if (launched && menuAt != null) { from = menuAt.Value.AddSeconds(0.4); how = "LMU's menu answered (screen start not seen)"; }
                    else { from = (started ?? DateTime.UtcNow).AddSeconds(12); how = "LMU was started shortly before (estimated)"; }
                    var loadAt = from.AddSeconds(IntroLoadSeconds);
                    int pressed = 0, typed = 0;
                    while (DateTime.UtcNow < loadAt)
                    {
                        double left = (loadAt - DateTime.UtcNow).TotalSeconds;
                        Progress($"Getting past LMU's intro… {Math.Ceiling(left):0} s");
                        if ((DateTime.UtcNow - from).TotalSeconds >= IntroKeySeconds)
                            // the real key at most 4 times, in the last seconds (five Shift presses open Windows' Sticky Keys question)
                            try
                            {
                                bool type = typed < 4 && left <= 3.6 - typed * 0.9;
                                if (LmuInput.PressShift(type)) { pressed++; if (type) typed++; }
                            }
                            catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { }
                        await Task.Delay(300);
                    }
                    AppInfo.Log($"Launch: LMU's intro: timed from \"{how}\"{(menuAt != null && signal != null ? $" ({(signal.Value - menuAt.Value).TotalSeconds:0.0} s after its menu answered)" : "")}; Shift pressed {pressed} times from {IntroKeySeconds} s, loading at {IntroLoadSeconds} s.");
                }
                else await Task.Delay(1500);        // LMU's menu answers before it has finished setting itself up
                var menu = _reset.LaunchMenu();
                var paint = await ApplyDraft(menu, draft);
                var written = new List<string>();
                // v0.22.5: LMU's own start order: refresh setups, the car with its team livery paint, the session preset
                // (with the app's track state, weather...) applied to LMU's menu, then the session generated and loaded
                string? startCar = draft["team_livery"] is JsonValue tl && tl.TryGetValue(out string? tlId) && tlId != null
                    ? J.LoadFile(KnownFile)[tlId]?["vehicle"]?.GetValue<string>() : null;
                Func<Task>? sendPaint = paint != null && startCar != null
                    ? async () => { await SendCar(menu, startCar!, paint, draft["team_livery"]!.GetValue<string>()); } : null;
                await menu.StartAsync(Progress, applyPreset: true, beforeApply: sendPaint, onSave: save =>
                    {
                        LogSave(save, paint != null);
                    },
                    editPreset: p => EditPreset(p, draft, written, paint, PlainCustom(draft, paint)),
                    onDifference: diff => AppInfo.Log("Launch: LMU adjusted these values in the session: " + diff));
                lock (_lock) { _busy = null; _progress = "Session loaded. Switch to LMU and press Drive."; }
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                lock (_lock) { _busy = null; _progress = null; _error = e.Message; }
                AppInfo.Log("Launch: " + e.Message);
            }
        });
        return View(false);
    }

    /// <summary>Puts the draft into LMU's menu: track, car (with a team livery's paint), sessions, grid, settings - each
    /// through LMU's menu and read back. Returns the paint used (null for a car's own livery).</summary>
    private async Task<JsonObject?> ApplyDraft(LmuSessionClient menu, JsonObject d)
    {
        Progress("Putting your setup into LMU…");
        var setup = await menu.SetupAsync();
        string? Sel(string a, string b) => setup["selection"]?[a]?[b] is JsonValue v && v.TryGetValue(out string? t) ? t : null;
        string? track = d["track"]?.GetValue<string>();
        if (track != null && Sel("trackInfo", "id") != track)
            setup = await menu.ChangeAsync(new JsonObject { ["action"] = "track", ["id"] = track });
        // the car: a team livery is sent with its paint, like LMU's own car picker
        JsonObject? paint = null;
        string? car = d["car"]?.GetValue<string>();
        if (d["team_livery"] is JsonValue lv && lv.TryGetValue(out string? livery) && livery != null)
        {
            paint = PaintFor(livery) ?? throw new GateException("This team livery is not known to the app any more. Pick it in LMU's car picker once, with the app running.");
            car = J.LoadFile(KnownFile)[livery]?["vehicle"] is JsonValue kv && kv.TryGetValue(out string? v) ? v : car;
        }
        string? livId = paint != null ? d["team_livery"]!.GetValue<string>() : null;
        if (car != null) setup = await SendCar(menu, car, paint, livId);
        if (d["amounts"] is JsonObject amounts)
            foreach (var (session, v) in amounts)
                if (v is JsonValue av && av.TryGetValue(out int amount) && setup["amounts"]?[session] is JsonValue have && have.GetValue<int>() != amount)
                    setup = await menu.ChangeAsync(new JsonObject { ["action"] = "amount", ["session"] = session, ["amount"] = Math.Clamp(amount, 0, 1) });
        // the grid before the opponent count (LMU limits the count to the cars on the grid)
        if (d["classes"] is JsonArray classes && classes.Count > 0)
            setup = await menu.ChangeAsync(new JsonObject { ["action"] = "grid", ["classes"] = classes.DeepClone(), ["fullGrid"] = d["full_grid"]?.GetValue<bool>() ?? false });
        var missing = new List<string>();
        var wanted = new Dictionary<string, JsonNode?>();
        if (d["settings"] is JsonObject ds) foreach (var (k, v) in ds) wanted[k] = v;
        if (d["race_minutes"] is JsonValue rm && setup["settings"]?["SESSSET_race_time"] != null) wanted["SESSSET_race_time"] = rm;
        foreach (var (key, v) in wanted)
        {
            if (Dbl(v) is not double want) continue;
            if (setup["settings"]?[key]?["currentValue"] is not JsonValue cur || !cur.TryGetValue(out double have)) { missing.Add(key); continue; }
            if (Math.Abs(have - want) < 1e-6) continue;
            if (Numeric.Contains(key) || Clock.Contains(key))
                setup = await menu.ChangeAsync(new JsonObject { ["action"] = "sessionValue", ["key"] = key, ["value"] = (int)Math.Round(want) });
            else if (Math.Abs(want - Math.Round(want)) < 1e-6 && Math.Abs(have - Math.Round(have)) < 1e-6)
                setup = await menu.ChangeAsync(new JsonObject { ["action"] = "setting", ["key"] = key, ["steps"] = Math.Clamp((int)Math.Round(want - have), -100, 100) });
        }
        if (missing.Count > 0) AppInfo.Log("Launch: not in LMU's menu, left as LMU has it: " + string.Join(", ", missing) + ".");
        // LMU's menu with its last session still loaded may keep that session's setup: nothing is started then
        setup = await menu.SetupAsync();
        if ((track != null && Sel("trackInfo", "id") != track) || (car != null && !string.Equals(Sel("selectedCar", "id"), car, StringComparison.OrdinalIgnoreCase)))
            throw new GateException("LMU kept its last session's track or car. Leave that session in LMU's main menu, then press Start again.");
        return paint;
    }

    /// <summary>A Custom Team car chosen without a team livery.</summary>
    private bool PlainCustom(JsonObject d, JsonObject? paint)
    {
        if (paint != null || d["car"] is not JsonValue cv || !cv.TryGetValue(out string? car) || car == null) return false;
        lock (_lock)
            return (_catalog?["cars"] as JsonArray)?.OfType<JsonObject>().Any(c => string.Equals(S(c, "id"), car, StringComparison.OrdinalIgnoreCase) &&
                                                                              c["custom"] is JsonValue cu && cu.TryGetValue(out bool b) && b) == true;
    }

    private async Task<JsonObject> SendCar(LmuSessionClient menu, string car, JsonObject? paint, string? livery)
    {
        var body = new JsonObject { ["action"] = "car", ["id"] = car };
        if (paint != null) { body["paintBlobID"] = paint["paintBlobID"]?.DeepClone(); body["teamName"] = paint["teamName"]?.DeepClone(); body["vehicleNumber"] = paint["vehicleNumber"]?.DeepClone(); }
        var setup = await menu.ChangeAsync(body);
        // LMU's stored choice no longer tells what is on this car (and LMU's preset now holds the app's paint)
        lock (_lock) { _plainPick = car; _appLivery = livery; }
        return setup;
    }

    /// <summary>Writes the draft's track state, RealRoad time scale, race length and weather into LMU's session preset
    /// (LMU's own field names; only fields LMU's preset has are changed).</summary>
    private static JsonObject EditPreset(JsonObject p, JsonObject d, List<string> written, JsonObject? paint, bool plainCustom)
    {
        var missing = new List<string>();
        // v0.22.3: the team livery in LMU's session is the one sent with the car (LMU's preset keeps the last team livery
        // picked in its car picker, also for a Custom Team car chosen plain)
        if (At(At(p, "Player"), "CUSTOMLIVERY") is JsonObject cl)
        {
            if (paint != null)
            {
                cl["paintBlobID"] = paint["paintBlobID"]?.DeepClone(); cl["teamName"] = paint["teamName"]?.DeepClone(); cl["vehicleNumber"] = paint["vehicleNumber"]?.DeepClone();
                written.Add("team livery paint");
            }
            else if (plainCustom)
            {
                cl["paintBlobID"] = ""; cl["teamName"] = ""; cl["vehicleNumber"] = "";
                written.Add("no team livery (Custom Team car plain)");
            }
        }
        var go = At(At(p, "Player"), "Game Options") as JsonObject;
        var rc = At(At(p, "Player"), "Race Conditions") as JsonObject;
        if (d["race_minutes"] is JsonValue rm && rm.TryGetValue(out int minutes))
        {
            if (go?.ContainsKey("Race Time") == true) { go["Race Time"] = minutes; written.Add("race " + minutes + " min"); } else missing.Add("Race Time");
        }
        bool weatherSet = false;
        foreach (var s in Sessions)
        {
            var (wname, sname) = PresetNames[s];
            if (d["scale"]?[s] is JsonValue sv && sv.TryGetValue(out double scale))
            {
                if (rc?.ContainsKey(sname) == true) { rc[sname] = scale; written.Add(sname + " " + scale); } else missing.Add(sname);
            }
            var block = At(At(p, "Weather"), wname) as JsonObject;
            if (d["grip"]?[s] is JsonValue gv && gv.TryGetValue(out string? grip) && grip != null)
            {
                if (block?["Road"] is JsonObject road)
                {
                    road["RealRoad"] = grip;
                    if (road.ContainsKey("LoadTemperaturesFromRealRoadFile")) road["LoadTemperaturesFromRealRoadFile"] = false;
                    written.Add(wname + " " + grip);
                }
                else missing.Add("Weather." + wname + ".Road");
            }
            if (d["weather"]?[s] is JsonObject w)
            {
                if (block?["Weather"] is JsonArray slots && slots.Count > 0)
                {
                    var own = w["slots"] as JsonArray;     // per slot (the last one repeats if LMU has more), else one for all
                    int i = 0;
                    foreach (var slot in slots.OfType<JsonObject>())
                    {
                        var v = own != null && own.Count > 0 ? own[Math.Min(i, own.Count - 1)] as JsonObject ?? w : w;
                        if (v["sky"] is JsonValue sky) slot["Sky"] = sky.GetValue<int>();
                        if (v["rain"] is JsonValue rain) slot["RainChance"] = rain.GetValue<int>();
                        if (v["temp"] is JsonValue temp) slot["Temperature"] = temp.GetValue<int>();
                        i++;
                    }
                    if (own != null && own.Count != slots.Count) missing.Add($"{wname}: LMU has {slots.Count} weather slots, the setup {own.Count}");
                    weatherSet = true;
                    written.Add(wname + " weather " + w.ToJsonString());
                }
                else missing.Add("Weather." + wname + ".Weather");
            }
        }
        // the weather slots are LMU's scripted weather
        if (weatherSet && rc?.ContainsKey("Weather") == true) rc["Weather"] = 4;
        AppInfo.Log("Launch: written into LMU's session preset: " + (written.Count == 0 ? "nothing" : string.Join("; ", written)) +
                    (missing.Count > 0 ? "; not in LMU's preset (left as LMU has it): " + string.Join(", ", missing) : "") + ".");
        return p;
    }

    /// <summary>The car, its paint and the track state / weather of the session LMU generated, for the log.</summary>
    private static void LogSave(JsonObject save, bool team)
    {
        try
        {
            var found = new List<string>();
            void Walk(JsonNode? n, string path)
            {
                if (found.Count >= 16 || n == null) return;
                if (n is JsonObject o)
                    foreach (var (k, v) in o)
                    {
                        string p = path.Length == 0 ? k : path + "." + k;
                        if (k.Contains("paint", StringComparison.OrdinalIgnoreCase) || k.Contains("livery", StringComparison.OrdinalIgnoreCase) ||
                            k.Contains("skin", StringComparison.OrdinalIgnoreCase) || k.Contains("blob", StringComparison.OrdinalIgnoreCase) ||
                            k.Equals("Team Name", StringComparison.OrdinalIgnoreCase) || k.Equals("TeamName", StringComparison.OrdinalIgnoreCase))
                        {
                            string text = v?.ToJsonString() ?? "null";
                            found.Add(p + " = " + (text.Length > 400 ? text[..400] + "…" : text));
                        }
                        else if (p.Split('.').Length < 6) Walk(v, p);
                    }
            }
            Walk(save, "");
            var sp = save["SessionPreset"] as JsonObject;
            string driver = sp?["Player"]?["DRIVER"]?.ToJsonString() ?? "-";
            var wx = new List<string>();
            foreach (var name in new[] { "Practice", "Qualifying", "Race" })
                if (sp?["Weather"]?[name] is JsonObject b)
                    wx.Add(name + ": " + (b["Road"]?["RealRoad"]?.ToJsonString() ?? "-") + " " + (b["Weather"] is JsonArray sl && sl.FirstOrDefault() is JsonObject f
                        ? "sky " + f["Sky"]?.ToJsonString() + " rain " + f["RainChance"]?.ToJsonString() + " temp " + f["Temperature"]?.ToJsonString() : ""));
            AppInfo.Log($"Launch: session start ({(team ? "team livery sent with its paint" : "the car's own livery")}); car in the session: " +
                        (driver.Length > 300 ? driver[..300] + "…" : driver) + "; paint/livery fields: " + (found.Count == 0 ? "none" : string.Join("; ", found)) +
                        "; track and weather: " + (wx.Count == 0 ? "-" : string.Join("; ", wx)));
        }
        catch (Exception e) when (e is InvalidOperationException or JsonException or FormatException) { AppInfo.Log("Launch: session start (not logged: " + e.Message + ")"); }
    }

    private void Progress(string text) { lock (_lock) { _progress = text; if (_busy != null) _busy = text; } }

    // ------------------------------------------------------------------ presets (saved launch setups; shareable files)
    private static JsonArray Presets()
    {
        var a = new JsonArray();
        try
        {
            if (!Directory.Exists(PresetDir)) return a;
            foreach (var f in Directory.GetFiles(PresetDir, "*.json").OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
            {
                try
                {
                    var p = JsonNode.Parse(File.ReadAllText(f)) as JsonObject;
                    a.Add(new JsonObject { ["name"] = Path.GetFileNameWithoutExtension(f), ["summary"] = p?["summary"]?.DeepClone() });
                }
                catch (JsonException) { a.Add(new JsonObject { ["name"] = Path.GetFileNameWithoutExtension(f), ["summary"] = "(not readable)" }); }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return a;
    }

    private static string PresetPath(string name)
    {
        name = name.Trim();
        if (name.Length is 0 or > 80 || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) throw new ArgumentException("Choose a preset name without \\ / : * ? \" < > |.");
        return Path.Combine(PresetDir, name + ".json");
    }

    /// <summary>Saves the launch setup as a preset file.</summary>
    public JsonObject SavePreset(string name, string summary)
    {
        var p = LoadDraft();
        p["summary"] = summary.Length > 300 ? summary[..300] : summary;
        Directory.CreateDirectory(PresetDir);
        File.WriteAllText(PresetPath(name), p.ToJsonString(Pretty));
        return View(false);
    }

    /// <summary>Loads a preset into the launch setup. A preset saved by v0.21 (LMU's setting values) keeps its track, car,
    /// sessions, grid and settings.</summary>
    public JsonObject LoadPreset(string name)
    {
        lock (_lock) if (_busy != null) throw new InvalidOperationException("Wait until the launch has finished.");
        var f = PresetPath(name);
        if (!File.Exists(f)) throw new GateException("This preset file is gone.");
        JsonObject p;
        try { p = JsonNode.Parse(File.ReadAllText(f)) as JsonObject ?? throw new GateException("The preset file is not readable."); }
        catch (JsonException) { throw new GateException("The preset file is not readable."); }
        // v0.21 presets: LMU's setting values (their weather was per weather node, not used)
        if (p["format"] is JsonValue fv && fv.TryGetValue(out int format) && format == 1) p.Remove("weather");
        SaveDraft(p);
        return View(false);
    }

    public JsonObject DeletePreset(string name)
    {
        var f = PresetPath(name);
        if (File.Exists(f)) File.Delete(f);
        return View(false);
    }

    public void OpenPresetFolder()
    {
        Directory.CreateDirectory(PresetDir);
        AppInfo.OpenPath(PresetDir);
    }
}
