// LMU Active Reset - (c) 2026 anonymous developer.
namespace LmuActiveReset.Reset;

/// <summary>
/// v0.24.0: the two sounds of the countdown after a restore, made here from plain sine waves (no recorded audio): an arcade
/// race-start signal - a short, round note every second and a brighter chord one octave higher when the driving goes on.
/// </summary>
public static class CountdownSounds
{
    private const int Rate = 44100;

    /// <summary>Overtones of a note: how many times the base frequency, how loud, how long it rings (s).</summary>
    public sealed record Voice(double[] Notes, (double Ratio, double Level, double Ring)[] Partials, double Length, double Attack,
        double Drop, double Click, double Echo, double Peak);

    // round and warm: a synth mallet with a soft octave
    public static readonly Voice Tick = new([392.0], [(1, 1, 0.13), (2, 0.42, 0.09), (3, 0.16, 0.06), (4, 0.07, 0.04)], 0.42, 0.003, 0.05, 0.10, 0.16, 12000);
    // the same instrument an octave up, as an open chord (root, fifth, octave) that rings
    public static readonly Voice Go = new([784.0, 1174.66, 1568.0], [(1, 1, 0.30), (2, 0.34, 0.20), (3, 0.14, 0.11), (4, 0.06, 0.07)], 1.05, 0.003, 0.03, 0.10, 0.22, 14000);

    /// <summary>A 16-bit mono WAV.</summary>
    public static byte[] Wav(Voice v)
    {
        int n = (int)(v.Length * Rate);
        var x = new double[n];
        for (int k = 0; k < v.Notes.Length; k++)
            foreach (var (ratio, level, ring) in v.Partials)
            {
                double f = v.Notes[k] * ratio, loud = level / (1 + 0.8 * k), phase = 0;
                // two slightly detuned waves make the note wider
                for (int i = 0; i < n; i++)
                {
                    double t = (double)i / Rate;
                    phase += 2 * Math.PI * f * (1 + v.Drop * Math.Exp(-t / 0.012)) / Rate;       // a small drop in pitch: the "hit"
                    x[i] += loud * Math.Exp(-t / ring) * (0.7 * Math.Sin(phase) + 0.3 * Math.Sin(phase * 1.003 + 0.7));
                }
            }
        var noise = new Random(7);
        for (int i = 0; i < n && i < Rate / 50; i++) x[i] += v.Click * (noise.NextDouble() * 2 - 1) * Math.Exp(-i / (Rate * 0.0025));
        foreach (var (delay, gain) in new[] { (0.071, v.Echo), (0.113, v.Echo * 0.6), (0.167, v.Echo * 0.35) })     // a small room
        {
            int d = (int)(delay * Rate);
            for (int i = n - 1; i >= d; i--) x[i] += gain * x[i - d];
        }
        double max = 1e-9;
        for (int i = 0; i < n; i++)
        {
            double t = (double)i / Rate;
            x[i] *= Math.Min(1, t / v.Attack) * Math.Min(1, (n - 1 - i) / (Rate * 0.06));
            max = Math.Max(max, Math.Abs(x[i]));
        }
        using var ms = new MemoryStream();
        using (var w = new BinaryWriter(ms))
        {
            w.Write("RIFF"u8); w.Write(36 + n * 2); w.Write("WAVEfmt "u8); w.Write(16); w.Write((short)1); w.Write((short)1);
            w.Write(Rate); w.Write(Rate * 2); w.Write((short)2); w.Write((short)16); w.Write("data"u8); w.Write(n * 2);
            foreach (double s in x) w.Write((short)Math.Round(s / max * v.Peak));
        }
        return ms.ToArray();
    }
}
