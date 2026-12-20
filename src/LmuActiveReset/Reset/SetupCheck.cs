using LmuActiveReset.Logger;

namespace LmuActiveReset.Reset;

/// <summary>v0.20.4 (test): which setup values the exact restore after the pits takes back to the checkpoint's setup.
/// Read-only. While you drive, the car's physics block is read every 2 s. A value that stays exactly the same while
/// driving is setup-like (not car state). At the restore after the pits: a setup-like value that changed in the pits
/// (new setup) and is back at the checkpoint's value after the restore was set back by the restore; one that kept its
/// new value stayed. The result goes to setup-check.log (in the Copy log).</summary>
internal sealed class SetupCheck
{
    public const int Length = 0x5000;
    private const int MinSamples = 4;
    private const double MinSpeed = 15;             // m/s: only readings taken while really driving
    private readonly Func<int, (ulong Physics, byte[] Data)?> _read;
    private readonly object _lock = new();
    private readonly List<(DateTime At, ulong Physics, byte[] Data)> _ring = new();
    private DateTime _nextSample = DateTime.MinValue;
    private Reference? _ref;
    private byte[]? _rebuilt;

    private sealed class Reference(DateTime at, byte[] saved, bool[]? constant, int samples)
    {
        public DateTime At { get; } = at;
        public byte[] Saved { get; } = saved;
        public bool[]? Constant { get; } = constant;
        public int Samples { get; } = samples;
        public bool Reported { get; set; }
    }

    public static string LogFile => Path.Combine(BasicReset.Root, "car-state", "setup-check.log");

    public SetupCheck(Func<int, (ulong Physics, byte[] Data)?> read) => _read = read;

    /// <summary>Call often while the exact engine runs; takes a reading every 2 s while you drive at speed.</summary>
    public void Tick(bool driving)
    {
        if (!driving || DateTime.UtcNow < _nextSample) return;
        _nextSample = DateTime.UtcNow.AddSeconds(2);
        if (Speed() is not double speed || speed < MinSpeed) return;
        if (_read(Length) is not { } b) return;
        lock (_lock)
        {
            if (_ring.Count > 0 && _ring[^1].Physics != b.Physics) _ring.Clear();   // another (rebuilt) car
            _ring.Add((DateTime.UtcNow, b.Physics, b.Data));
            while (_ring.Count > 12) _ring.RemoveAt(0);
        }
    }

    /// <summary>Sector saved a checkpoint: the reference for the next restore after the pits.</summary>
    public void Saved()
    {
        var b = _read(Length);
        lock (_lock)
        {
            _rebuilt = null;
            if (b is not { } now) { _ref = null; return; }
            var recent = _ring.Where(s => s.Physics == now.Physics && DateTime.UtcNow - s.At < TimeSpan.FromSeconds(120)).ToList();
            bool[]? constant = null;
            if (recent.Count >= MinSamples)
            {
                constant = new bool[Length / 8];
                for (int i = 0; i < constant.Length; i++)
                {
                    long v = Slot(now.Data, i);
                    constant[i] = recent.All(s => Slot(s.Data, i) == v);
                }
            }
            _ref = new Reference(DateTime.Now, now.Data, constant, recent.Count);
        }
    }

    /// <summary>The restore after the pits is about to run: read the rebuilt car (the new setup).</summary>
    public void BeforeCarried()
    {
        var b = _read(Length);
        lock (_lock) _rebuilt = b?.Data;
    }

    /// <summary>The exact restore after the pits completed: compare (call about a second later).</summary>
    public void AfterCarried()
    {
        var b = _read(Length);
        Reference? r;
        byte[]? rebuilt;
        lock (_lock) { r = _ref; rebuilt = _rebuilt; _rebuilt = null; }
        string head = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} exact restore after the pits" + (r == null ? "" : $" (checkpoint saved {r.At:HH:mm:ss})");
        var lines = new List<string>();
        if (r == null || rebuilt == null || b == null)
            lines.Add(head + ": not checked (" + (r == null ? "no reading at the save" : rebuilt == null ? "no reading of the rebuilt car" : "no reading after the restore") + ").");
        else if (r.Constant == null)
            lines.Add(head + $": not checked - not enough driving before the save ({r.Samples} readings at over {MinSpeed * 3.6:F0} km/h in the last 2 minutes, {MinSamples} needed).");
        else
        {
            var back = new List<int>();
            var kept = new List<int>();
            int other = 0;
            for (int i = 0; i < r.Constant.Length; i++)
            {
                if (!r.Constant[i]) continue;
                long s = Slot(r.Saved, i), n = Slot(rebuilt, i), a = Slot(b.Value.Data, i);
                if (n == s || Pointer(s) || Pointer(n)) continue;
                if (a == s) back.Add(i);
                else if (a == n) kept.Add(i);
                else other++;
            }
            int changed = back.Count + kept.Count + other;
            if (changed == 0 && r.Reported) return;    // a later restore of the same checkpoint: nothing new
            r.Reported = true;
            lines.Add(head + $": {changed} setup-like values changed in the pits - kept the new setup: {kept.Count}, set back to the checkpoint's: {back.Count}, other: {other}.");
            foreach (int i in back.Take(60))
                lines.Add($"  set back  physics+0x{i * 8:X4}  checkpoint {F(Slot(r.Saved, i))}  new setup {F(Slot(rebuilt, i))}  after {F(Slot(b.Value.Data, i))}");
            foreach (int i in kept.Take(60))
                lines.Add($"  kept      physics+0x{i * 8:X4}  checkpoint {F(Slot(r.Saved, i))}  new setup {F(Slot(rebuilt, i))}");
        }
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(LogFile)!);
            File.AppendAllLines(LogFile, lines);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    private static long Slot(byte[] data, int i) => BitConverter.ToInt64(data, i * 8);

    // heap / module addresses: rebuilt objects get new ones - not a setting
    private static bool Pointer(long v) => v >= 0x100_0000_0000 && v <= 0x7FFF_FFFF_FFFF && (v & 7) == 0;

    private static string F(long v)
    {
        double d = BitConverter.Int64BitsToDouble(v);
        if (v == 0) return "0";
        if (double.IsFinite(d) && Math.Abs(d) is > 1e-9 and < 1e9) return d.ToString("G7", System.Globalization.CultureInfo.InvariantCulture);
        float lo = BitConverter.Int32BitsToSingle((int)v), hi = BitConverter.Int32BitsToSingle((int)(v >> 32));
        static bool Ok(float f) => f == 0 || (float.IsFinite(f) && Math.Abs(f) is > 1e-6f and < 1e7f);
        if (Ok(lo) && Ok(hi)) return $"f32 {lo.ToString("G6", System.Globalization.CultureInfo.InvariantCulture)} / {hi.ToString("G6", System.Globalization.CultureInfo.InvariantCulture)}";
        return $"0x{v:X16}";
    }

    private static double? Speed()
    {
        try
        {
            using var shm = LmuSharedMemory.TryOpen();
            var f = new Frame();
            return shm != null && shm.Copy(f) ? f.Speed : null;
        }
        catch (Exception e) when (e is not OutOfMemoryException) { return null; }
    }
}
