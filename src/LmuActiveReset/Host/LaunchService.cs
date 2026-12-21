using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Nodes;
using InactiveReset.Core;
using LmuActiveReset.Reset;

namespace LmuActiveReset.Host;

/// <summary>v0.21.0: the Launch page. Reads LMU's menu (cars, liveries, tracks, session settings, weather, assists) and
/// changes it through LMU's own menu interface - the same calls LMU's menu makes, on this PC only (nothing online).
/// Every change is read back from LMU. Presets are files in Documents\LMU Active Reset\Launch presets (shareable).
/// Team liveries: LMU's menu stores your last chosen team livery (car, livery id, number) in its own storage file; the
/// app only reads those two entries to recognise it and lets you name it. It never contacts LMU's online service.</summary>
public sealed class LaunchService
{
    private static readonly HttpClient Http = new(new HttpClientHandler { UseProxy = false }) { BaseAddress = new Uri("http://127.0.0.1:6397/"), Timeout = TimeSpan.FromSeconds(10) };
    private static readonly JsonSerializerOptions Pretty = new() { WriteIndented = true };
    // settings that are a number LMU takes directly (minutes, %, counts); start times are minutes of the day
    private static readonly HashSet<string> Numeric = ["SESSSET_AI_Strength", "SESSSET_Damage_Multi", "SESSSET_Num_Opponents", "SESSSET_Practice_Length",
        "SESSSET_Qualify_Length", "SESSSET_cuts_allowed", "SESSSET_tires_available_in_garage"];
    private static readonly HashSet<string> Clock = ["SESSSET_practice1_starting_time", "SESSSET_qualify_starting_time", "SESSSET_race_starting_time"];

    private readonly ResetController _reset;
    private readonly object _lock = new();
    private JsonObject? _catalog;               // tracks + cars (read in the menu; kept on disk for when LMU is closed)
    private DateTime _catalogAt = DateTime.MinValue;
    private JsonObject? _setup;                 // LMU's session setup as last read
    private string? _busy, _progress, _error;
    private bool _defaultsDone;                                    // the default track state was set in this LMU run
    private readonly Dictionary<string, string> _teamSeen = new();   // team livery: last seen choice per source in LMU's storage
    private string? _plainPick, _teamError, _teamLogged;           // a car the app picked since, last read error, last logged choices

    public LaunchService(ResetController reset) => _reset = reset;

    private const int CatalogFormat = 3;
    private static string CatalogFile => Path.Combine(AppInfo.ConfigDir, "launch-catalog.json");
    private static string NamesFile => Path.Combine(AppInfo.ConfigDir, "team-liveries.json");
    // v0.21.4: every team livery seen in LMU's storage (livery id -> car, number, series), so they stay listed
    private static string KnownFile => Path.Combine(AppInfo.ConfigDir, "team-liveries-seen.json");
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
                var setup = _reset.LaunchMenu().SetupAsync().GetAwaiter().GetResult();
                lock (_lock) _setup = setup;
                StartDefaults();
            }
            catch (Exception e) when (e is GateException or HttpRequestException or TaskCanceledException or InvalidOperationException)
            {
                lock (_lock) _error ??= e.Message;
            }
        }
        if (state == "closed") lock (_lock) _defaultsDone = false;      // the next LMU start gets the default track state again
        lock (_lock)
        {
            _catalog ??= LoadCatalog();
            var o = new JsonObject
            {
                ["lmu"] = new JsonObject { ["state"] = state, ["running"] = _reset.LmuRunning },
                ["editable"] = state == "menu" && _busy == null,
                ["busy"] = _busy, ["progress"] = _progress, ["error"] = _error,
                ["tracks"] = _catalog?["tracks"]?.DeepClone() ?? new JsonArray(),
                ["cars"] = _catalog?["cars"]?.DeepClone() ?? new JsonArray(),
                ["setup"] = state == "menu" ? _setup?.DeepClone() : null,
                ["team_liveries"] = TeamLiveries(),
                ["presets"] = Presets(),
                ["preset_folder"] = PresetDir,
            };
            return o;
        }
    }

    /// <summary>closed / starting / menu / session.</summary>
    private string State()
    {
        if (!_reset.LmuRunning) return "closed";
        try
        {
            var nav = JsonNode.Parse(Http.GetStringAsync("navigation/state").GetAwaiter().GetResult()) as JsonObject;
            var s = nav?["state"] as JsonObject;
            bool loading = nav?["loadingStatus"]?["loading"] is JsonValue lv && lv.TryGetValue(out bool l) && l;
            string Str(string k) => s?[k] is JsonValue v && v.TryGetValue(out string? t) ? t ?? "" : "";
            if (Str("navigationState") == "NAV_MAIN_MENU" && Str("gameState") == "GSTATE_SETUP" && !loading)
                return Str("settingMode") == "SETTING_GRANDPRIX" ? "menu" : "other";
            return loading ? "loading" : "session";
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException) { return "starting"; }
    }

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
            }
            // the team liveries seen before (not LMU's current choice): still listed, to be picked in LMU's car picker
            foreach (var (livery, info) in J.LoadFile(KnownFile))
            {
                if (info is not JsonObject k || list.OfType<JsonObject>().Any(o => S(o, "livery_id") == livery)) continue;
                string vehicle = S(k, "vehicle");
                var car = (_catalog?["cars"] as JsonArray)?.OfType<JsonObject>().FirstOrDefault(c => string.Equals(S(c, "id"), vehicle, StringComparison.OrdinalIgnoreCase));
                list.Add(new JsonObject
                {
                    ["source"] = "seen", ["vehicle"] = vehicle, ["livery_id"] = livery, ["number"] = S(k, "number"), ["current"] = false,
                    ["model"] = car == null ? null : S(car, "model"), ["name"] = names[livery]?.DeepClone(), ["replaced"] = false,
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
        var known = J.LoadFile(KnownFile);
        if (known[livery] is JsonObject k && S(k, "vehicle") == vehicle && S(k, "number") == number) return;
        known[livery] = new JsonObject { ["vehicle"] = vehicle, ["number"] = number, ["seen"] = DateTime.UtcNow.ToString("O") };
        J.SaveFile(KnownFile, known);
    }

    /// <summary>Removes a remembered team livery (and its name) from the app's list.</summary>
    public JsonObject ForgetLivery(string liveryId)
    {
        var known = J.LoadFile(KnownFile);
        if (known.Remove(liveryId)) J.SaveFile(KnownFile, known);
        var names = J.LoadFile(NamesFile);
        if (names.Remove(liveryId)) J.SaveFile(NamesFile, names);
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
        var names = J.LoadFile(NamesFile);
        name = name.Trim();
        if (name.Length == 0) names.Remove(liveryId); else names[liveryId] = name.Length > 60 ? name[..60] : name;
        J.SaveFile(NamesFile, names);
        return View(false);
    }

    // ------------------------------------------------------------------ changes (LMU in its main menu)
    public JsonObject Change(JsonObject body)
    {
        lock (_lock)
        {
            if (_busy != null) throw new InvalidOperationException("Wait until the launch has finished.");
            _error = null;
        }
        try
        {
            var setup = _reset.LaunchMenu().ChangeAsync(body).GetAwaiter().GetResult();
            lock (_lock)
            {
                _setup = setup;
                if (J.Str(J.Get(body, "action")) == "car") _plainPick = J.Str(J.Get(body, "id"));
            }
        }
        catch (GateException e) { lock (_lock) _error = e.Message; }
        return View(false);
    }

    // ------------------------------------------------------------------ default track state (v0.21.4)
    // Once per LMU run, when the page first reads LMU's menu: every session starts on a saturated track (grip) that stays
    // as it is (RealRoad time scale Static). Changes made afterwards (here or in LMU) are kept; a preset sets its own.
    private static readonly (string Key, string Want, int Dir)[] Defaults =
    [
        ("SESSSET_pract1_realroad_init", "Saturated", 1), ("SESSSET_qual1_realroad_init", "Saturated", 1), ("SESSSET_race_realroad_init", "Saturated", 1),
        ("SESSSET_realroad_timescale_practice", "Static", -1), ("SESSSET_realroad_timescale_qualify", "Static", -1), ("SESSSET_realroad_timescale_race", "Static", -1),
    ];

    private void StartDefaults()
    {
        lock (_lock)
        {
            if (_defaultsDone || _busy != null) return;
            _defaultsDone = true;
            _busy = "Setting the default track state…";
        }
        _ = Task.Run(async () =>
        {
            try { await ApplyDefaults(_reset.LaunchMenu()); }
            catch (Exception e) when (e is not OutOfMemoryException) { AppInfo.Log("Launch: the default track state was not set: " + e.Message); }
            finally { lock (_lock) if (_busy == "Setting the default track state…") _busy = null; }
        });
    }

    private async Task ApplyDefaults(LmuSessionClient menu)
    {
        var missed = new List<string>();
        foreach (var (key, want, dir) in Defaults)
            if (!await StepTo(menu, key, want, dir)) missed.Add(key);
        var setup = await menu.SetupAsync();
        lock (_lock) _setup = setup;
        AppInfo.Log("Launch: default track state set (saturated, static)" + (missed.Count > 0 ? "; not found: " + string.Join(", ", missed) : "") + ".");
    }

    /// <summary>Steps one of LMU's settings until its label contains the wanted word (LMU only tells the label of the
    /// current value). Goes the other way once when the end of the list is reached. False = not found.</summary>
    private static async Task<bool> StepTo(LmuSessionClient menu, string key, string want, int dir)
    {
        var setup = await menu.SetupAsync();
        string Label(JsonObject s) => s["settings"]?[key]?["stringValue"] is JsonValue v && v.TryGetValue(out string? t) ? t ?? "" : "";
        if (setup["settings"]?[key] == null) return false;
        bool turned = false;
        for (int i = 0; i < 30; i++)
        {
            string before = Label(setup);
            if (before.Contains(want, StringComparison.OrdinalIgnoreCase)) return true;
            setup = await menu.ChangeAsync(new JsonObject { ["action"] = "setting", ["key"] = key, ["steps"] = dir });
            if (Label(setup) == before)          // the end of the list
            {
                if (turned) return false;
                turned = true; dir = -dir;
            }
        }
        return false;
    }

    // ------------------------------------------------------------------ start
    public JsonObject Start(string? preset)
    {
        lock (_lock)
        {
            if (_busy != null) return View(false);
            _busy = "Starting…"; _progress = null; _error = null;
        }
        _ = Task.Run(async () =>
        {
            try
            {
                if (!_reset.LmuRunning)
                {
                    // the app's own start (without Easy Anti-Cheat, which the reset needs) - not Steam's
                    Progress("Starting Le Mans Ultimate…");
                    _reset.LaunchGame();
                }
                var until = DateTime.UtcNow.AddMinutes(6);
                while (State() != "menu")
                {
                    if (DateTime.UtcNow > until) throw new GateException("LMU did not reach its main menu within 6 minutes.");
                    Progress(_reset.LmuRunning ? "Waiting for LMU's main menu…" : "Waiting for LMU to start…");
                    await Task.Delay(2000);
                }
                var menu = _reset.LaunchMenu();
                bool defaults;
                lock (_lock) { defaults = !_defaultsDone; _defaultsDone = true; }      // a start sets the state of this LMU run
                if (preset != null) await Apply(menu, LoadPreset(preset));
                else if (defaults) { Progress("Setting the default track state…"); await ApplyDefaults(menu); }
                // a team livery on LMU's car: use LMU's setup as it is (applying LMU's preset again names the car without
                // its paint), and log what LMU put in the session for the car
                var carNow = (await menu.SetupAsync())["selection"]?["selectedCar"]?["id"]?.GetValue<string>();
                bool team = TeamLiveryOn(carNow) != null;
                await menu.StartAsync(Progress, applyPreset: !team, onSave: save => LogSave(save, team));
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

    /// <summary>The car part of the session LMU generated (and anything about paint, livery or team in it), for the log.</summary>
    private static void LogSave(JsonObject save, bool team)
    {
        try
        {
            var found = new List<string>();
            void Walk(JsonNode? n, string path)
            {
                if (found.Count >= 12 || n == null) return;
                if (n is JsonObject o)
                    foreach (var (k, v) in o)
                    {
                        string p = path.Length == 0 ? k : path + "." + k;
                        if (k.Contains("paint", StringComparison.OrdinalIgnoreCase) || k.Contains("livery", StringComparison.OrdinalIgnoreCase) ||
                            k.Contains("skin", StringComparison.OrdinalIgnoreCase) || k.Contains("blob", StringComparison.OrdinalIgnoreCase) ||
                            k.Equals("Team Name", StringComparison.OrdinalIgnoreCase) || k.Equals("TeamName", StringComparison.OrdinalIgnoreCase))
                        {
                            string text = v?.ToJsonString() ?? "null";
                            found.Add(p + " = " + (text.Length > 120 ? text[..120] + "…" : text));
                        }
                        else if (p.Split('.').Length < 6) Walk(v, p);
                    }
            }
            Walk(save, "");
            string driver = save["SessionPreset"]?["Player"]?["DRIVER"]?.ToJsonString() ?? save["Player"]?["DRIVER"]?.ToJsonString() ?? "-";
            AppInfo.Log($"Launch: session start ({(team ? "team livery on the car: LMU's preset not applied again" : "no team livery")}); car in the session: " +
                        (driver.Length > 300 ? driver[..300] + "…" : driver) + "; paint/livery fields: " + (found.Count == 0 ? "none" : string.Join("; ", found)));
        }
        catch (Exception e) when (e is InvalidOperationException or JsonException) { AppInfo.Log("Launch: session start (not logged: " + e.Message + ")"); }
    }

    private void Progress(string text) { lock (_lock) { _progress = text; if (_busy != null) _busy = text; } }

    // ------------------------------------------------------------------ presets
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

    private static JsonObject LoadPreset(string name) =>
        JsonNode.Parse(File.ReadAllText(PresetPath(name))) as JsonObject ?? throw new GateException("The preset file is not readable.");

    /// <summary>Saves LMU's current setup (as read now) as a preset.</summary>
    public JsonObject SavePreset(string name, string summary)
    {
        if (State() != "menu") throw new GateException("Go to LMU's main menu to save its setup as a preset.");
        var setup = _reset.LaunchMenu().SetupAsync().GetAwaiter().GetResult();
        var sel = setup["selection"] as JsonObject;
        var p = new JsonObject
        {
            ["format"] = 1, ["summary"] = summary,
            ["track"] = sel?["trackInfo"]?["id"]?.DeepClone(), ["track_name"] = sel?["trackInfo"]?["sceneDesc"]?.DeepClone(),
            ["car"] = sel?["selectedCar"]?["id"]?.DeepClone(), ["car_name"] = sel?["selectedCar"]?["desc"]?.DeepClone(),
            ["team_livery"] = TeamLiveryOn(sel?["selectedCar"]?["id"]?.GetValue<string>())?["livery_id"]?.DeepClone(),
            ["full_grid"] = sel?["fullGrid"]?.DeepClone(), ["classes"] = sel?["classesSelection"]?.DeepClone(),
            ["settings"] = Values(setup["settings"] as JsonObject), ["amounts"] = setup["amounts"]?.DeepClone(),
            ["weather"] = WeatherValues(setup["weather"] as JsonObject),
        };
        Directory.CreateDirectory(PresetDir);
        File.WriteAllText(PresetPath(name), p.ToJsonString(Pretty));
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

    private static JsonObject Values(JsonObject? settings)
    {
        var o = new JsonObject();
        if (settings != null)
            foreach (var (k, v) in settings) if (v?["currentValue"] is JsonValue cv) o[k] = cv.DeepClone();
        return o;
    }

    private static JsonObject WeatherValues(JsonObject? weather)
    {
        var o = new JsonObject();
        if (weather != null)
            foreach (var (session, nodes) in weather)
                if (nodes is JsonObject n)
                {
                    var s = new JsonObject();
                    foreach (var (node, keys) in n) s[node] = Values(keys as JsonObject);
                    o[session] = s;
                }
        return o;
    }

    /// <summary>Puts a preset into LMU's menu, one setting at a time, each through LMU's menu and read back.</summary>
    private async Task Apply(LmuSessionClient menu, JsonObject p)
    {
        Progress("Applying the preset…");
        var setup = await menu.SetupAsync();
        string Cur(string path) => path.Split('.').Aggregate((JsonNode?)setup, (n, k) => n?[k])?.ToJsonString() ?? "";
        if (p["track"] is JsonValue tv && tv.TryGetValue(out string? track) && track != null && Cur("selection.trackInfo.id") != JsonValue.Create(track)!.ToJsonString())
            setup = await menu.ChangeAsync(new JsonObject { ["action"] = "track", ["id"] = track });
        // a team livery is chosen in LMU's own car picker: then the car stays as LMU has it
        bool team = p["team_livery"] is JsonValue lv && lv.TryGetValue(out string? liv) && liv != null;
        if (team)
        {
            string? carNow = setup["selection"]?["selectedCar"]?["id"]?.GetValue<string>();
            if (TeamLiveryOn(carNow)?["livery_id"]?.GetValue<string>() != p["team_livery"]!.GetValue<string>())
                throw new GateException("This preset uses a team livery that is not the one selected in LMU. Pick it in LMU's car picker first.");
        }
        else if (p["car"] is JsonValue cv && cv.TryGetValue(out string? car) && car != null && Cur("selection.selectedCar.id") != JsonValue.Create(car)!.ToJsonString())
        {
            setup = await menu.ChangeAsync(new JsonObject { ["action"] = "car", ["id"] = car });
            lock (_lock) _plainPick = car;
        }
        if (p["amounts"] is JsonObject amounts)
            foreach (var (session, v) in amounts)
                if (session is "PRACTICE" or "QUALIFY" or "RACE" && v is JsonValue av && av.TryGetValue(out int amount) &&
                    setup["amounts"]?[session]?.GetValue<int>() != amount)
                    setup = await menu.ChangeAsync(new JsonObject { ["action"] = "amount", ["session"] = session, ["amount"] = Math.Clamp(amount, 0, 1) });
        if (p["settings"] is JsonObject settings)
            foreach (var (key, v) in settings)
            {
                if (v is not JsonValue target || !target.TryGetValue(out double want)) continue;
                if (setup["settings"]?[key]?["currentValue"] is not JsonValue cur || !cur.TryGetValue(out double have) || Math.Abs(have - want) < 1e-6) continue;
                if (Numeric.Contains(key) || Clock.Contains(key))
                    setup = await menu.ChangeAsync(new JsonObject { ["action"] = "sessionValue", ["key"] = key, ["value"] = (int)Math.Round(want) });
                else if (Math.Abs(want - Math.Round(want)) < 1e-6 && Math.Abs(have - Math.Round(have)) < 1e-6)
                    setup = await menu.ChangeAsync(new JsonObject { ["action"] = "setting", ["key"] = key, ["steps"] = (int)Math.Round(want - have) });
            }
        // assists are left to the driver in LMU (not part of presets)
        if (p["weather"] is JsonObject weather)
            foreach (var (session, nodes) in weather)
                if (nodes is JsonObject n && session is "PRACTICE" or "QUALIFY" or "RACE")
                    foreach (var (node, keys) in n)
                        if (keys is JsonObject k)
                            foreach (var (key, v) in k)
                                if (v is JsonValue w && w.TryGetValue(out double want) && setup["weather"]?[session]?[node]?[key]?["currentValue"] is JsonValue cur &&
                                    cur.TryGetValue(out double have) && Math.Abs(have - want) > 1e-6)
                                    setup = await menu.ChangeAsync(new JsonObject { ["action"] = "weather", ["session"] = session, ["node"] = node, ["key"] = key,
                                        ["steps"] = Math.Clamp((int)Math.Round(want - have), -100, 100) });
        if (p["classes"] is JsonArray classes && classes.Count > 0)
            setup = await menu.ChangeAsync(new JsonObject { ["action"] = "grid", ["classes"] = classes.DeepClone(), ["fullGrid"] = p["full_grid"]?.GetValue<bool>() ?? false });
        lock (_lock) _setup = setup;
    }
}
