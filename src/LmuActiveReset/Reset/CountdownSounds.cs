// LMU Active Reset - (c) 2026 anonymous developer.
using System.Reflection;

namespace LmuActiveReset.Reset;

/// <summary>
/// v0.24.0: the sounds of the countdown after a restore. Ten styles, each a note for every second ("tick") and one for the
/// moment the driving goes on ("go"). They are the app's own sounds, computed from plain waves and noise (no recorded audio);
/// the files are in Assets/countdown and are part of the app's .dll. All are 16-bit mono WAV, 44100 Hz.
/// </summary>
public static class CountdownSounds
{
    public const string Default = "arcade";
    private const int Rate = 44100;

    public static readonly (string Id, string Name)[] Styles =
    {
        ("arcade", "Arcade"), ("deep", "Deep"), ("bright", "Bright"), ("race-lights", "Race lights"), ("stadium-drums", "Stadium drums"),
        ("wood", "Wood"), ("glass-bells", "Glass bells"), ("retro-game", "Retro game"), ("synthwave", "Synthwave"), ("soft", "Soft"),
    };

    public static bool Known(string? style) => Styles.Any(s => s.Id == style);

    /// <summary>One sound of a style: "tick" or "go".</summary>
    public static byte[] Wav(string style, string part)
    {
        using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream($"countdown.{style}-{part}.wav")
            ?? throw new UserError("Unknown countdown sound.");
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        return ms.ToArray();
    }

    /// <summary>To listen to a style: two notes and "go", one second apart as in the real countdown.</summary>
    public static byte[] Preview(string style)
    {
        byte[] tick = Wav(style, "tick"), go = Wav(style, "go");
        var mix = new byte[44 + 2 * 2 * Rate + go.Length - 44];
        tick.AsSpan(0, 44).CopyTo(mix);
        BitConverter.TryWriteBytes(mix.AsSpan(4), mix.Length - 8);
        BitConverter.TryWriteBytes(mix.AsSpan(40), mix.Length - 44);
        tick.AsSpan(44).CopyTo(mix.AsSpan(44));                       // every note is shorter than a second
        tick.AsSpan(44).CopyTo(mix.AsSpan(44 + 2 * Rate));
        go.AsSpan(44).CopyTo(mix.AsSpan(44 + 4 * Rate));
        return mix;
    }
}
