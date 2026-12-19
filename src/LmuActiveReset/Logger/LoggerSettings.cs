// LMU Active Reset - (c) 2026 anonymous developer.
using System.Text.Json.Nodes;
using LmuActiveReset.Host;
using LmuActiveReset.Reset;

namespace LmuActiveReset.Logger;

/// <summary>The telemetry logger's settings (%APPDATA%\LMU Active Reset\logger.json): the options of the team's previous logger.</summary>
public sealed class LoggerSettings
{
    public const string DefaultFormat = "<date> - <time> - <track> - <session>";

    public bool Enabled;                     // logging on (also when the app starts)
    public string Key = "M";                 // key that switches logging on and off
    public int Modifier = 2;                 // 0 none, 1 Shift, 2 Ctrl, 3 Alt
    public bool LocalTime = true;            // log time in local time (else UTC)
    public int CaptureMode = 1;              // keep a log: 0 always, 1 car moved, 2 left the pits, 3 a timed lap started, 4 a timed lap completed
    public string Folder = "";               // empty = the default folder
    public bool ClassSubfolder = true, TrackSubfolder = true;
    public string FileNameFormat = DefaultFormat;
    public bool Sounds = true;
    public int DataRate = 5;                 // 1 Minimum .. 5 Full (every channel at full rate)
    public Dictionary<Group, int> Groups = DefaultGroups();   // base: 1 Normal, 2 Precise, 3 High range; extras also 0 = off
    public Dictionary<string, int> ChannelRates = new(StringComparer.Ordinal);   // v0.20.0: Hz per channel name (0 = off), else the data rate

    /// <summary>v0.20.0: the rates a channel can be given (force feedback also 200 and 400 Hz).</summary>
    public static readonly int[] Rates = [1, 2, 5, 10, 20, 50, 100];
    public static readonly int[] FfbRates = [1, 2, 5, 10, 20, 50, 100, 200, 400];

    public static string FilePath => Path.Combine(AppInfo.ConfigDir, "logger.json");

    public static string DefaultFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "MoTeC", "Logs");

    public string LogFolder => string.IsNullOrWhiteSpace(Folder) ? DefaultFolder : Folder;

    public static Dictionary<Group, int> DefaultGroups() => Enum.GetValues<Group>().ToDictionary(g => g, _ => 3);

    /// <summary>The precision of a group (0 = not logged; base groups are always logged).</summary>
    public int Precision(Group g)
    {
        int p = Groups.TryGetValue(g, out int v) ? v : 3;
        return LogChannels.IsBase(g) ? Math.Clamp(p, 1, 3) : Math.Clamp(p, 0, 3);
    }

    /// <summary>v0.20.0: a channel whose rate can't be set (the beacon, and channels written once a second or at one fixed rate).</summary>
    internal static bool FixedRate(LogChannel c) => c.Kind == ChannelKind.Beacon || c.RateNormal == c.RateFull;

    /// <summary>v0.20.0: the rate a channel is logged at (0 = not logged): its own rate when one is set, else the data rate's.
    /// Base channels can't be switched off; a channel of a switched-off group is not logged.</summary>
    internal int RateOf(LogChannel c)
    {
        if (Precision(c.Group) <= 0) return 0;
        int auto = c.Rate(DataRate);
        if (FixedRate(c) || !ChannelRates.TryGetValue(c.Name, out int r)) return auto;
        if (r <= 0) return LogChannels.IsBase(c.Group) ? auto : 0;
        return (c.Kind == ChannelKind.Ffb ? FfbRates : Rates).Contains(r) ? r : auto;
    }

    public LoggerSettings Clone()
    {
        var c = (LoggerSettings)MemberwiseClone();
        c.Groups = new Dictionary<Group, int>(Groups);
        c.ChannelRates = new Dictionary<string, int>(ChannelRates, StringComparer.Ordinal);
        return c;
    }

    public static LoggerSettings Load()
    {
        var s = new LoggerSettings();
        try
        {
            if (File.Exists(FilePath) && JsonNode.Parse(File.ReadAllText(FilePath)) is JsonObject o) s.Apply(o);
        }
        catch (Exception e) when (e is IOException or System.Text.Json.JsonException or UnauthorizedAccessException) { AppInfo.Log("Logger settings: " + e.Message); }
        return s;
    }

    /// <summary>Takes the fields that are in the object (from the file or from the app's page).</summary>
    public void Apply(JsonObject o)
    {
        if (o["enabled"] is { } en) Enabled = J.Bool(en);
        if (o["key"] is { } k && ValidKey(J.Str(k))) Key = J.Str(k).ToUpperInvariant();
        if (o["modifier"] is { } m) Modifier = Math.Clamp((int)J.Num(m), 0, 3);
        if (o["local_time"] is { } lt) LocalTime = J.Bool(lt);
        if (o["capture"] is { } cm) CaptureMode = Math.Clamp((int)J.Num(cm), 0, 4);
        if (o["folder"] is { } fo) Folder = J.Str(fo).Trim();
        if (o["class_subfolder"] is { } cs) ClassSubfolder = J.Bool(cs);
        if (o["track_subfolder"] is { } ts) TrackSubfolder = J.Bool(ts);
        if (o["filename"] is { } fn) FileNameFormat = J.Str(fn).Trim().Length > 0 ? J.Str(fn).Trim() : DefaultFormat;
        if (o["sounds"] is { } so) Sounds = J.Bool(so);
        if (o["data_rate"] is { } dr) DataRate = Math.Clamp((int)J.Num(dr), 1, 5);
        if (o["groups"] is JsonObject g)
            foreach (var (name, v) in g)
                if (Enum.TryParse<Group>(name, out var grp) && v != null)
                    Groups[grp] = LogChannels.IsBase(grp) ? Math.Clamp((int)J.Num(v), 1, 3) : Math.Clamp((int)J.Num(v), 0, 3);
        // v0.20.0: channel rates - a number sets it, null (or -1) goes back to the data rate; "channel_rates_reset" clears all
        if (o["channel_rates_reset"] is { } cr && J.Bool(cr)) ChannelRates.Clear();
        if (o["channel_rates"] is JsonObject rates)
            foreach (var (name, v) in rates)
            {
                var ch = LogChannels.All.FirstOrDefault(c => c.Name == name);
                if (ch == null || FixedRate(ch)) continue;
                int hz = v == null ? -1 : (int)J.Num(v);
                bool ok = hz == 0 ? !LogChannels.IsBase(ch.Group) : (ch.Kind == ChannelKind.Ffb ? FfbRates : Rates).Contains(hz);
                if (hz < 0 || !ok) ChannelRates.Remove(name);
                else ChannelRates[name] = hz;
            }
    }

    public static bool ValidKey(string k) => k.Length == 1 && char.IsAsciiLetterOrDigit(k[0]);

    public JsonObject ToJson() => new()
    {
        ["enabled"] = Enabled, ["key"] = Key, ["modifier"] = Modifier, ["local_time"] = LocalTime, ["capture"] = CaptureMode,
        ["folder"] = Folder, ["class_subfolder"] = ClassSubfolder, ["track_subfolder"] = TrackSubfolder, ["filename"] = FileNameFormat,
        ["sounds"] = Sounds, ["data_rate"] = DataRate,
        ["groups"] = new JsonObject(Groups.OrderBy(p => p.Key).Select(p => KeyValuePair.Create(p.Key.ToString(), (JsonNode?)p.Value))),
        ["channel_rates"] = new JsonObject(ChannelRates.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => KeyValuePair.Create(p.Key, (JsonNode?)p.Value))),
    };

    public void Save() => ResetSettings.WriteAtomic(FilePath, ToJson().ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
}
