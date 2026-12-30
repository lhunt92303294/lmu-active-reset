// LMU Active Reset - (c) 2026 anonymous developer.
// The default tones are the same as the confirmation sounds of Sector (MIT), so the preview matches what the listener plays.
// Custom sounds: the user's file is converted once to a plain 16-bit PCM WAV (the only format the listener's winsound can
// play) and kept in %APPDATA%\LMU Active Reset\sounds. While the listener runs, its sound files
// (<runtime>\work\ui-audio\save.wav, restore.wav, rejected.wav) are kept equal to the chosen sounds, so the listener plays
// them at exactly the moment it would play its own tones.
using System.Media;
using System.Text.Json;
using System.Text.Json.Nodes;
using NAudio.Wave;

namespace LmuActiveReset.Reset;

public static class Sounds
{
    public static readonly string[] Names = { "save", "restore", "rejected", "countdown", "go" };

    /// <summary>Longest custom sound that is kept (longer files are cut), so a sound never overlaps the next reset.</summary>
    public const double MaxSeconds = 5.0;

    /// <summary>File types offered in the file browser (decoded by Windows Media Foundation).</summary>
    public static readonly string[] Extensions = { ".wav", ".mp3", ".m4a", ".aac", ".wma", ".flac" };

    private static readonly Dictionary<string, (double Freq, double Dur)[]> Tones = new()
    {
        ["save"] = new[] { (660.0, 0.09), (880.0, 0.13) },
        ["restore"] = new[] { (880.0, 0.08), (1100.0, 0.08), (1320.0, 0.14) },
        ["rejected"] = new[] { (330.0, 0.15), (220.0, 0.19) },
        ["countdown"] = [], ["go"] = [],                    // v0.24.0: see CountdownSounds
    };

    private static readonly object Lock = new();
    private static readonly Dictionary<string, byte[]> ToneCache = new();
    private static readonly Dictionary<string, DateTime> LastSync = new();     // ui-audio file -> mtime after our write

    private static string Dir => Path.Combine(AppInfo.ConfigDir, "sounds");
    private static string CustomPath(string name) => Path.Combine(Dir, name + ".wav");
    private static string MetaPath => Path.Combine(Dir, "sounds.json");

    private static void Check(string name)
    {
        if (!Tones.ContainsKey(name)) throw new UserError("Unknown sound.");
    }

    private static string _countdownStyle = CountdownSounds.Default;

    /// <summary>v0.24.0: which of the countdown sounds is used.</summary>
    public static void UseCountdown(string style)
    {
        lock (Lock)
        {
            if (!CountdownSounds.Known(style) || style == _countdownStyle) return;
            _countdownStyle = style;
            ToneCache.Remove("countdown");
            ToneCache.Remove("go");
        }
    }

    /// <summary>Plays the chosen countdown (two notes and "go") at its volume.</summary>
    public static void PlayCountdownPreview()
    {
        string style;
        lock (Lock) style = _countdownStyle;
        try { new SoundPlayer(new MemoryStream(WithVolume(CountdownSounds.Preview(style), Volume("countdown") / 100.0))).Play(); }
        catch (Exception e) { AppInfo.Log("Sound: " + e.Message); }
    }

    private static byte[] ToneWav(string name)
    {
        lock (Lock)
        {
            if (ToneCache.TryGetValue(name, out var b)) return b;
            b = name switch
            {
                "countdown" => CountdownSounds.Wav(_countdownStyle, "tick"),
                "go" => CountdownSounds.Wav(_countdownStyle, "go"),
                _ => BuildTones(Tones[name]),
            };
            ToneCache[name] = b;
            return b;
        }
    }

    /// <summary>A 16-bit mono WAV of a few tones (frequency in Hz, length in seconds).</summary>
    private static byte[] BuildTones((double Freq, double Dur)[] tones)
    {
        const int rate = 22050;
        var samples = new List<byte>();
        foreach (var (freq, dur) in tones)
        {
            int count = (int)(rate * dur);
            for (int i = 0; i < count; i++)
            {
                double env = Math.Min(1, Math.Min(i / (rate * 0.01), (count - 1 - i) / (rate * 0.02)));
                short v = (short)(6500 * env * Math.Sin(2 * Math.PI * freq * i / rate));
                samples.Add((byte)(v & 0xFF));
                samples.Add((byte)((v >> 8) & 0xFF));
            }
            samples.AddRange(new byte[2 * (int)(rate * 0.035)]);
        }
        using var ms = new MemoryStream();
        using (var w = new BinaryWriter(ms, System.Text.Encoding.ASCII, true))
        {
            w.Write("RIFF"u8.ToArray()); w.Write(36 + samples.Count); w.Write("WAVE"u8.ToArray());
            w.Write("fmt "u8.ToArray()); w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(rate); w.Write(rate * 2);
            w.Write((short)2); w.Write((short)16);
            w.Write("data"u8.ToArray()); w.Write(samples.Count); w.Write(samples.ToArray());
        }
        return ms.ToArray();
    }

    /// <summary>v0.19.0: plays a few tones (the telemetry logger's on / off / log written / error sounds).</summary>
    public static void PlayTones((double Freq, double Dur)[] tones)
    {
        try { new SoundPlayer(new MemoryStream(BuildTones(tones))).PlaySync(); }
        catch (Exception e) { AppInfo.Log("Sound: " + e.Message); }
    }

    /// <summary>The WAV bytes that are played for this event: the custom sound when one is set, otherwise the default tone,
    /// at the volume chosen for this event.</summary>
    private static byte[] Current(string name)
    {
        byte[] wav = ToneWav(name);
        string p = CustomPath(name);
        try { if (File.Exists(p)) wav = File.ReadAllBytes(p); }
        catch (IOException) { /* fall back to the tone */ }
        return WithVolume(wav, Volume(name) / 100.0);
    }

    // ------------------------------------------------------------------ volume (0 - 150 % per event, 100 % = unchanged)
    public const int MaxVolume = 150;

    public static int Volume(string name)
    {
        lock (Lock)
        {
            var meta = ReadMeta();
            return meta["volume"] is JsonObject v && v[name] is JsonValue jv && jv.TryGetValue(out int pct) ? Math.Clamp(pct, 0, MaxVolume) : 100;
        }
    }

    public static Dictionary<string, object?> Volumes() => Names.ToDictionary(n => n, n => (object?)Volume(n));

    public static void SetVolume(string name, int percent)
    {
        Check(name);
        lock (Lock)
        {
            Directory.CreateDirectory(Dir);
            var meta = ReadMeta();
            if (meta["volume"] is not JsonObject v) { v = new JsonObject(); meta["volume"] = v; }
            v[name] = Math.Clamp(percent, 0, MaxVolume);
            ResetSettings.WriteAtomic(MetaPath, meta.ToJsonString());
            _meta = null;
        }
    }

    /// <summary>A copy of a 16-bit PCM WAV with every sample scaled (louder samples are clipped, not wrapped).</summary>
    private static byte[] WithVolume(byte[] wav, double gain)
    {
        if (Math.Abs(gain - 1) < 0.005 || wav.Length < 44) return wav;
        try
        {
            // walk the RIFF chunks: check the format, then scale the data chunk
            int pos = 12, bits = 0, format = 0;
            while (pos + 8 <= wav.Length)
            {
                string id = System.Text.Encoding.ASCII.GetString(wav, pos, 4);
                int size = BitConverter.ToInt32(wav, pos + 4);
                int body = pos + 8;
                if (size < 0 || body + size > wav.Length) size = wav.Length - body;
                if (id == "fmt " && size >= 16)
                {
                    format = BitConverter.ToInt16(wav, body);
                    bits = BitConverter.ToInt16(wav, body + 14);
                }
                else if (id == "data")
                {
                    if (bits != 16 || (format != 1 && format != unchecked((short)0xFFFE))) return wav;    // not plain 16-bit PCM: leave it
                    var outp = (byte[])wav.Clone();
                    for (int i = body; i + 1 < body + size; i += 2)
                    {
                        int v = (int)Math.Round(BitConverter.ToInt16(wav, i) * gain);
                        short c = (short)Math.Clamp(v, short.MinValue, short.MaxValue);
                        outp[i] = (byte)(c & 0xFF);
                        outp[i + 1] = (byte)((c >> 8) & 0xFF);
                    }
                    return outp;
                }
                pos = body + size + (size & 1);      // chunks are padded to an even size
            }
        }
        catch (Exception e) when (e is ArgumentException or IndexOutOfRangeException) { /* unusual file: play it unchanged */ }
        return wav;
    }

    // ------------------------------------------------------------------ custom sounds
    // v0.19.15: sounds.json is read again only when it changed (the app's state is polled twice a second and read it
    // once per sound); every caller gets its own copy, as before
    private static JsonObject? _meta;
    private static (DateTime Written, long Length) _metaStamp;

    private static JsonObject ReadMeta()
    {
        try
        {
            var file = new FileInfo(MetaPath);
            if (file.Exists)
            {
                var stamp = (file.LastWriteTimeUtc, file.Length);
                if (_meta == null || stamp != _metaStamp)
                {
                    _meta = null;
                    if (JsonNode.Parse(File.ReadAllText(MetaPath)) is JsonObject o) { _meta = o; _metaStamp = stamp; }
                }
                if (_meta != null) return (JsonObject)_meta.DeepClone();
            }
        }
        catch (Exception e) when (e is IOException or JsonException) { _meta = null; AppInfo.Log("sounds.json: " + e.Message); }
        return new JsonObject();
    }

    /// <summary>Per event: the original file name of the custom sound, or null for the default tone.</summary>
    public static Dictionary<string, object?> View()
    {
        lock (Lock)
        {
            var meta = ReadMeta();
            var outp = new Dictionary<string, object?>();
            foreach (string n in Names)
                outp[n] = File.Exists(CustomPath(n)) ? ((string?)meta[n] ?? "Custom sound") : null;
            return outp;
        }
    }

    /// <summary>Converts the chosen file to a 16-bit PCM WAV (max 5 s) and uses it for this event.</summary>
    public static void Import(string name, string source)
    {
        Check(name);
        if (!File.Exists(source)) throw new UserError("That sound file does not exist.");
        if (!Extensions.Contains(Path.GetExtension(source).ToLowerInvariant()))
            throw new UserError("Choose a WAV, MP3, M4A, AAC, WMA or FLAC file.");
        Directory.CreateDirectory(Dir);
        string tmp = CustomPath(name) + ".tmp";
        try
        {
            using (var reader = new MediaFoundationReader(source))
            {
                var target = new WaveFormat(44100, 16, Math.Min(2, Math.Max(1, reader.WaveFormat.Channels)));
                using var conv = new MediaFoundationResampler(reader, target) { ResamplerQuality = 60 };
                using var writer = new WaveFileWriter(tmp, target);
                long max = (long)(target.AverageBytesPerSecond * MaxSeconds);
                max -= max % target.BlockAlign;
                var buf = new byte[target.AverageBytesPerSecond / 4];
                long total = 0;
                int n;
                while (total < max && (n = conv.Read(buf, 0, (int)Math.Min(buf.Length, max - total))) > 0)
                {
                    writer.Write(buf, 0, n);
                    total += n;
                }
                if (total == 0) throw new UserError("That sound file contains no sound.");
            }
            lock (Lock)
            {
                File.Move(tmp, CustomPath(name), true);
                var meta = ReadMeta();
                meta[name] = Path.GetFileName(source);
                ResetSettings.WriteAtomic(MetaPath, meta.ToJsonString());
                _meta = null;
            }
        }
        catch (UserError) { throw; }
        catch (Exception e)
        {
            AppInfo.Log("Sound import " + source + ": " + e);
            throw new UserError("This sound file could not be read (" + e.Message + "). Try a WAV or MP3 file.");
        }
        finally
        {
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch { /* ignore */ }
        }
    }

    /// <summary>Back to the default tone for this event.</summary>
    public static void Clear(string name)
    {
        Check(name);
        lock (Lock)
        {
            try { if (File.Exists(CustomPath(name))) File.Delete(CustomPath(name)); }
            catch (IOException e) { throw new UserError("The custom sound could not be removed: " + e.Message); }
            var meta = ReadMeta();
            meta.Remove(name);
            ResetSettings.WriteAtomic(MetaPath, meta.ToJsonString());
            _meta = null;
        }
    }

    // ------------------------------------------------------------------ playing
    public static void Play(string name)
    {
        Check(name);
        try
        {
            var player = new SoundPlayer(new MemoryStream(Current(name)));
            player.Play();
        }
        catch (Exception e) { AppInfo.Log("Sound: " + e.Message); }
    }

    /// <summary>Keeps the listener's sound files equal to the chosen sounds. The listener writes its own tones when it
    /// starts, so this runs regularly while it is running; a file is only rewritten when it changed since our last write.</summary>
    public static void SyncListener(string runtimeRoot)
    {
        string dir = Path.Combine(runtimeRoot, "work", "ui-audio");
        if (!Directory.Exists(dir)) return;          // the listener has not written its sounds yet
        foreach (string n in Names)
        {
            string target = Path.Combine(dir, n + ".wav");
            try
            {
                if (!File.Exists(target)) continue;
                var fi = new FileInfo(target);
                // v0.22.8: nothing changed since the last write: the sound isn't read and scaled again (this runs every second;
                // a changed sound or volume clears LastSync, see Invalidate)
                lock (Lock)
                    if (LastSync.TryGetValue(target, out var t) && fi.LastWriteTimeUtc == t) continue;
                byte[] want = Current(n);
                string tmp = target + ".ar.tmp";
                File.WriteAllBytes(tmp, want);
                File.Move(tmp, target, true);
                lock (Lock) LastSync[target] = File.GetLastWriteTimeUtc(target);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                /* the listener may be playing the file right now - next tick */
            }
        }
    }

    /// <summary>After a custom sound changed: rewrite the listener's files on the next sync.</summary>
    public static void Invalidate()
    {
        lock (Lock) LastSync.Clear();
    }
}
