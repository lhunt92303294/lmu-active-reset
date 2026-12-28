// LMU Active Reset - (c) 2026 anonymous developer.
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace LmuActiveReset.Reset;

/// <summary>
/// v0.23.0: the car setup that LMU keeps in every telemetry recording (metadata "CarSetup"), as a setup file (.svm).
/// Sections, order and line form ("Name=index//text") are those of the files LMU saves itself.
/// <list type="bullet">
/// <item>The tyre compound is left out: the recording numbers the compounds differently from a
/// setup file, so a number from it could mean another tyre. LMU then keeps its own default.</item>
/// <item>The first lines (which car it is for) are not in the recording. They are taken from the newest setup LMU saved for
/// the same car model; without one only the car's class is known.</item>
/// </list>
/// </summary>
public static class SetupExport
{
    public sealed record Item(string Name, int Value, string Text);
    public sealed record Section(string Name, List<Item> Items);
    public sealed record Setup(List<Section> Sections, string Car, string CarClass);

    // section: setting=key in the recording ("VM_" is added); wheels: "WM_" + key + "-W_" + corner
    private static readonly (string Section, string Settings)[] Layout =
    [
        ("GENERAL", "CGHeight=WEIGHT_VERTICAL CGRight=WEIGHT_LATERAL CGRear=WEIGHT_DISTRIB Wedge=WEIGHT_WEDGE Fuel=FUEL_LEVEL " +
                    "FuelCapacity=FUEL_CAPACITY VirtualEnergy=VIRTUAL_ENERGY NumPitstops=NUM_PITSTOPS Pitstop1=PITSTOP_1 Pitstop2=PITSTOP_2 Pitstop3=PITSTOP_3"),
        ("LEFTFENDER", "FenderFlare=LEFT_FENDER_FLARE"),
        ("RIGHTFENDER", "FenderFlare=RIGHT_FENDER_FLARE"),
        ("FRONTWING", "FW=FRONT_WING"),
        ("REARWING", "RW=REAR_WING"),
        ("BODYAERO", "WaterRadiator=WATER_RADIATOR OilRadiator=OIL_RADIATOR BrakeDuct=BRAKE_DUCTS BrakeDuctRear=BRAKE_DUCTS_REAR"),
        ("SUSPENSION", "FrontWheelTrack=FRONT_WHEEL_TRACK RearWheelTrack=REAR_WHEEL_TRACK FrontAntiSway=FRONT_ANTISWAY RearAntiSway=REAR_ANTISWAY " +
                       "FrontToeIn=FRONT_TOEIN FrontToeOffset=FRONT_TOEOFFSET RearToeIn=REAR_TOEIN RearToeOffset=REAR_TOEOFFSET LeftCaster=LEFT_CASTER " +
                       "RightCaster=RIGHT_CASTER LeftTrackBar=LEFT_TRACK_BAR RightTrackBar=RIGHT_TRACK_BAR " +
                       "Front3rdPacker=FRONT_3RD_PACKERS Front3rdSpring=FRONT_3RD_SPRING Front3rdTenderSpring=FRONT_3RD_TENDERSPRING " +
                       "Front3rdTenderTravel=FRONT_3RD_TENDERSPRINGTRAVEL Front3rdSlowBump=FRONT_3RD_SLOWBUMP Front3rdFastBump=FRONT_3RD_FASTBUMP " +
                       "Front3rdSlowRebound=FRONT_3RD_SLOWREBOUND Front3rdFastRebound=FRONT_3RD_FASTREBOUND " +
                       "Rear3rdPacker=REAR_3RD_PACKERS Rear3rdSpring=REAR_3RD_SPRING Rear3rdTenderSpring=REAR_3RD_TENDERSPRING " +
                       "Rear3rdTenderTravel=REAR_3RD_TENDERSPRINGTRAVEL Rear3rdSlowBump=REAR_3RD_SLOWBUMP Rear3rdFastBump=REAR_3RD_FASTBUMP " +
                       "Rear3rdSlowRebound=REAR_3RD_SLOWREBOUND Rear3rdFastRebound=REAR_3RD_FASTREBOUND " +
                       "ChassisAdj00=CHASSIS_ADJ_00 ChassisAdj01=CHASSIS_ADJ_01 ChassisAdj02=CHASSIS_ADJ_02 ChassisAdj03=CHASSIS_ADJ_03 " +
                       "ChassisAdj04=CHASSIS_ADJ_04 ChassisAdj05=CHASSIS_ADJ_05 ChassisAdj06=CHASSIS_ADJ_06 ChassisAdj07=CHASSIS_ADJ_07 " +
                       "ChassisAdj08=CHASSIS_ADJ_08 ChassisAdj09=CHASSIS_ADJ_09 ChassisAdj10=CHASSIS_ADJ_10 ChassisAdj11=CHASSIS_ADJ_11"),
        ("CONTROLS", "SteerLock=STEER_LOCK RearBrake=BRAKE_BALANCE BrakeMigration=BRAKE_MIGRATION BrakePressure=BRAKE_PRESSURE " +
                     "HandfrontbrakePress=HANDFRONTBRAKE_PRESSURE HandbrakePress=HANDBRAKE_PRESSURE TC=TRACTION_CONTROL ABS=ANTILOCK_BRAKES " +
                     "TractionControlMap=TRACTIONCONTROLMAP TCPowerCutMap=TRACTIONCONTROLPOWERCUTMAP TCSlipAngleMap=TRACTIONCONTROLSLIPANGLEMAP " +
                     "AntilockBrakeSystemMap=ANTILOCKBRAKESYSTEMMAP"),
        ("ENGINE", "RevLimit=REV_LIMITER EngineBoost=ENGINE_BOOST RegenerationMap=REGEN_LEVEL ElectricMotorMap=ELECTRIC_MOTOR_MAP " +
                   "EngineMixture=ENGINE_MIXTURE EngineBrakingMap=ENGINE_BRAKEMAP"),
        ("DRIVELINE", "FinalDrive=GEAR_FINAL Reverse=GEAR_REVERSE Gear1=GEAR_1 Gear2=GEAR_2 Gear3=GEAR_3 Gear4=GEAR_4 Gear5=GEAR_5 Gear6=GEAR_6 " +
                      "Gear7=GEAR_7 Gear8=GEAR_8 Gear9=GEAR_9 RatioSet=RATIO_SET DiffPump=DIFF_PUMP DiffPower=DIFF_POWER DiffCoast=DIFF_COAST " +
                      "DiffPreload=DIFF_PRELOAD FrontDiffPump=FRONT_DIFF_PUMP FrontDiffPower=FRONT_DIFF_POWER FrontDiffCoast=FRONT_DIFF_COAST " +
                      "FrontDiffPreload=FRONT_DIFF_PRELOAD RearSplit=TORQUE_SPLIT GearAutoUpShift=GEAR_AUTOUPSHIFT GearAutoDownShift=GEAR_AUTODOWNSHIFT"),
    ];
    private const string WheelSettings = "Camber=CAMBER Pressure=PRESSURE Packer=PACKERS Spring=SPRING TenderSpring=TENDERSPRING " +
        "TenderTravel=TENDERSPRINGTRAVEL SpringRubber=SRUBBER RideHeight=RIDEHEIGHT SlowBump=SLOWBUMP FastBump=FASTBUMP " +
        "SlowRebound=SLOWREBOUND FastRebound=FASTREBOUND BrakeDisc=BRAKEDISC BrakePad=BRAKEPAD";
    private static readonly (string Section, string Corner)[] Corners =
        [("FRONTLEFT", "FL"), ("FRONTRIGHT", "FR"), ("REARLEFT", "RL"), ("REARRIGHT", "RR")];

    private static bool IsSymmetric(JsonElement root) => root.TryGetProperty("symmetric", out var s) && s.ValueKind == JsonValueKind.True;

    /// <summary>The setup in a recording's metadata, or null when it holds none (or something unexpected).</summary>
    public static Setup? Read(IReadOnlyDictionary<string, string> meta)
    {
        if (!meta.TryGetValue("CarSetup", out var json) || string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;
            var sections = new List<Section>();
            void Add(string section, string settings, Func<string, string> key)
            {
                var items = new List<Item>();
                foreach (var pair in settings.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                {
                    int eq = pair.IndexOf('=');
                    if (!root.TryGetProperty(key(pair[(eq + 1)..]), out var v) || v.ValueKind != JsonValueKind.Object) continue;
                    if (v.TryGetProperty("available", out var a) && a.ValueKind == JsonValueKind.False) continue;   // LMU leaves these out too (e.g. gear 8)
                    if (!v.TryGetProperty("value", out var n) || n.ValueKind != JsonValueKind.Number) continue;
                    double d = n.GetDouble();
                    if (d != Math.Floor(d) || Math.Abs(d) > 1e6) throw new JsonException("not a setting's index");
                    string text = v.TryGetProperty("stringValue", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() ?? "" : "";
                    items.Add(new Item(pair[..eq] + "Setting", (int)d, OneLine(text)));
                }
                if (items.Count > 0) sections.Add(new Section(section, items));
            }
            foreach (var (section, settings) in Layout) Add(section, settings, k => "VM_" + k);
            foreach (var (section, corner) in Corners) Add(section, WheelSettings, k => "WM_" + k + "-W_" + corner);
            // a real setup has all of these; anything less isn't one we understand
            if (!Corners.All(c => sections.Any(s => s.Name == c.Section)) || sections.Sum(s => s.Items.Count) < 60) return null;
            sections[0].Items.Insert(0, new Item("Symmetric", IsSymmetric(root) ? 1 : 0, ""));
            return new Setup(sections, meta.GetValueOrDefault("CarName", ""), meta.GetValueOrDefault("CarClass", ""));
        }
        catch (JsonException) { return null; }
    }

    private static string OneLine(string s) => s.Replace("\r", " ").Replace("\n", " ");

    /// <summary>Writes the setup file; returns whether the car's own first lines were found in the player's setups.</summary>
    public static bool Write(Setup setup, string path, string recordingName, string? settingsFolder)
    {
        var head = Header(setup, settingsFolder);
        File.WriteAllText(path, Text(setup, recordingName, head), Encoding.Latin1);
        return head != null;
    }

    internal static string Text(Setup setup, string recordingName, IReadOnlyList<string>? head)
    {
        var b = new StringBuilder();
        void Line(string s) => b.Append(s).Append("\r\n");
        foreach (var l in head ?? [$"VehicleClassSetting=\"{setup.CarClass.Replace("\"", "")}\"", "UpgradeSetting=(0,0,0,0)"]) Line(l);
        Line("//Note: settings commented out if using the default");
        Line("");
        foreach (var s in setup.Sections)
        {
            Line($"[{s.Name}]");
            if (s.Name == "GENERAL") Line($"Notes=\"From the recording {recordingName.Replace("\"", "")}\"");
            foreach (var i in s.Items)
                Line(string.Create(CultureInfo.InvariantCulture, $"{i.Name}={i.Value}") + (i.Name == "Symmetric" ? "" : "//" + i.Text));
            Line("");
        }
        Line("[BASIC]");
        foreach (var l in new[] { "Downforce=0.500000", "Balance=0.500000", "Ride=0.500000", "Gearing=0.500000", "Custom=1" }) Line(l);
        Line("");
        return b.ToString();
    }

    /// <summary>LMU's setups folder that belongs to a recording (…\UserData\Telemetry → …\UserData\player\Settings), else LMU's own.</summary>
    public static string? SettingsFolder(string recording, string? lmuFolder)
    {
        string? userData = Path.GetDirectoryName(Path.GetDirectoryName(Path.GetFullPath(recording)));
        foreach (var root in new[] { userData, string.IsNullOrEmpty(lmuFolder) ? null : Path.Combine(lmuFolder, "UserData") })
            if (root != null && Path.Combine(root, "player", "Settings") is var dir && Directory.Exists(dir)) return dir;
        return null;
    }

    /// <summary>The first lines of the newest setup saved for the same car. Only for cars whose recorded name carries the model
    /// code, the year and the number of the car's file ("VLMDH Custom Team 2025 #397" is 397_25_VLMDH.VEH).</summary>
    internal static List<string>? Header(Setup setup, string? settingsFolder)
    {
        var m = Regex.Match(setup.Car, @"^(?<code>[A-Za-z0-9_-]+)\s.*\b20(?<year>\d\d)\s+#(?<number>\d+)$");
        if (!m.Success || settingsFolder == null) return null;
        string file = $"{m.Groups["number"].Value}_{m.Groups["year"].Value}_{m.Groups["code"].Value}.VEH";
        try
        {
            var options = new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 3, IgnoreInaccessible = true };
            foreach (var f in new DirectoryInfo(settingsFolder).EnumerateFiles("*.svm", options).OrderByDescending(f => f.LastWriteTimeUtc).Take(5000))
            {
                try
                {
                    var lines = File.ReadLines(f.FullName, Encoding.Latin1).TakeWhile(l => !l.StartsWith('[')).Take(12).Select(l => l.TrimEnd()).ToList();
                    string? car = lines.FirstOrDefault(l => l.StartsWith("//VEH=", StringComparison.Ordinal));
                    if (car == null || !string.Equals(car[(car.LastIndexOf('\\') + 1)..], file, StringComparison.OrdinalIgnoreCase)) continue;
                    if (!lines.Any(l => l.StartsWith("VehicleClassSetting=", StringComparison.Ordinal)) ||
                        !lines.Any(l => l.StartsWith("UpgradeSetting=", StringComparison.Ordinal))) continue;
                    return lines.Where(l => l.Length > 0 && !l.StartsWith("//Note:", StringComparison.Ordinal)).ToList();
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return null;
    }
}
