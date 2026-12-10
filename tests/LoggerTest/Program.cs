// Feeds a LogRun with made-up frames of a car going round a 1000 m ring at 50 m/s (a lap every 20 s), with LMU's
// lap start times off the 0.01 s grid, a restore (the car put back 3.8 s with the clock jumping 0.47 s), split times
// that come with the scoring (5 times a second), and force feedback between the frames. Writes the logs and the
// expected events for checking.
using System.Buffers.Binary;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using LmuActiveReset.Logger;

string outDir = args.Length > 0 ? args[0] : "out";
Directory.CreateDirectory(outDir);
const double L = 1000, V = 50, R = L / (2 * Math.PI);

void D(byte[] b, int o, double v) => BinaryPrimitives.WriteDoubleLittleEndian(b.AsSpan(o), v);
void I(byte[] b, int o, int v) => BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(o), v);
void S(byte[] b, int o, string s) { var x = Encoding.ASCII.GetBytes(s); Array.Clear(b, o, 32); x.CopyTo(b, o); }

var expected = new List<object>();
var Expect = new Dictionary<string, (List<double> Cross, List<double> Splits, List<double> Restores, double Garage)>();
foreach (var (rate, prec, name) in new[] { (5, 3, "full-high"), (3, 1, "normal-normal"), (5, 2, "full-precise") })
{
    var s = new LoggerSettings { Enabled = true, DataRate = rate, Folder = outDir, ClassSubfolder = false, TrackSubfolder = false, FileNameFormat = name, CaptureMode = 0 };
    foreach (var g in Enum.GetValues<Group>()) s.Groups[g] = prec;
    using var run = new LogRun(s);
    var f = new Frame();
    double et = 1000.0025, dist = 300.37;           // distance driven since the start
    int lap = 3; double lse = 994.0, cs1 = -1, cs2 = -1;
    double garage = 0;
    var crossings = new List<double>(); var restores = new List<double>(); var splits = new List<double>();
    (double dist, int lap, double lse, double cs1, double cs2) saved = default;
    long ticks0 = Stopwatch.GetTimestamp();
    double scoreLse = lse, scoreCs1 = -1, scoreCs2 = -1, scoreDist = 0;
    var ffb = new List<(long Ticks, float V)>();
    var hist = new List<(double dist, int lap, double lse, double cs1, double cs2)>();
    int restore2At = -1;
    for (int k = 0; k < 20000; k++)
    {
        double prevEt = et, prevDist = dist;
        if (k > 0) { et += 0.01; dist += V * 0.01; }
        // restore 2 (as the team's restores): back 3 s, to before the line the car just crossed (LMU's lap count goes back)
        if (k == restore2At)
        {
            restores.Add(et);
            var st = hist[k - 300];
            et += 0.44; dist = st.dist; lap = st.lap; lse = st.lse; cs1 = st.cs1; cs2 = st.cs2;
            prevDist = dist;
        }
        // back to the garage at the end: the car is put elsewhere and LMU counts a lap (not a line crossing)
        if (k == 19950) { dist += 400; prevDist = dist; lap++; lse = et; garage = et; }
        if (k == 4620) saved = (dist, lap, lse, cs1, cs2);
        if (k == 5000)       // restore: back to the saved state, the clock jumps 0.47 s
        {
            restores.Add(et);
            et += 0.47; dist = saved.dist; lap = saved.lap; lse = saved.lse; cs1 = saved.cs1; cs2 = saved.cs2;
            prevDist = dist;
        }
        // line and sector crossings between the frames, at their exact moment
        double lapPos(double d) => d - Math.Floor(d / L) * L;
        if (Math.Floor(dist / L) > Math.Floor(prevDist / L))
        {
            double cross = et - (lapPos(dist)) / V;
            lap++; lse = cross; cs1 = cs2 = -1; crossings.Add(cross);
            if (k > 11000 && restore2At < 0) restore2At = k + 150;
        }
        if (lapPos(prevDist) < 333 && lapPos(dist) >= 333) { double ts = et - (lapPos(dist) - 333) / V; cs1 = ts - lse; splits.Add(ts); }
        if (lapPos(prevDist) < 666 && lapPos(dist) >= 666) { double ts = et - (lapPos(dist) - 666) / V; cs2 = ts - lse; splits.Add(ts); }
        if (k % 20 == 0) { scoreLse = lse; scoreCs1 = cs1; scoreCs2 = cs2; scoreDist = lapPos(dist); }   // scoring: 5 times a second

        double th = 2 * Math.PI * lapPos(dist) / L;
        var t = f.Telem; Array.Clear(t); Array.Clear(f.Veh); Array.Clear(f.Score);
        D(t, 12, et); I(t, 20, lap); D(t, 24, lse);
        S(t, 32, "Test Car #7"); S(t, 96, "Test Ring");
        D(t, 160, R * Math.Cos(th)); D(t, 168, 0); D(t, 176, R * Math.Sin(th));
        D(t, 200, -V); D(t, 208, -V * V / R);
        I(t, 352, 5); D(t, 356, 7000); D(t, 388, 0.8); D(t, 404, 0.25); D(t, 524, 50 - et / 100);
        t[744] = 2;
        for (int w = 0; w < 4; w++)
        {
            int b = 848 + w * 260;
            D(t, b + 24, 400 + w); D(t, b + 40, -V / 0.33); D(t, b + 120, 150 + w); D(t, b + 128, 350); D(t, b + 136, 351); D(t, b + 144, 352); D(t, b + 152, 0.97);
        }
        I(t, 600, (int)(lapPos(dist) / 333.34));
        S(f.Score, 0, "Test Ring"); I(f.Score, 64, 1); f.Score[115] = 1; f.Score[108] = 5;
        S(f.Veh, 4, "Test Driver"); S(f.Veh, 200, "Hypercar"); f.Veh[196] = 1; f.Veh[199] = 1;
        D(f.Veh, 104, scoreDist); D(f.Veh, 176, scoreCs1); D(f.Veh, 184, scoreCs2); D(f.Veh, 256, scoreLse);
        f.HasVeh = true;
        f.Ticks = ticks0 + (long)((et - 1000.0) * Stopwatch.Frequency);
        f.Ffb = (float)(0.5 * Math.Sin(et * 10));
        ffb.Clear();
        for (int q = 1; q < 4; q++) ffb.Add((f.Ticks - (long)((4 - q) * 0.0025 * Stopwatch.Frequency), (float)(0.5 * Math.Sin((et - (4 - q) * 0.0025) * 10))));
        run.Add(f, ffb);
        hist.Add((dist, lap, lse, cs1, cs2));
    }
    var log = run.Build(outDir);
    Console.WriteLine($"{name}: {log.Path} {log.Duration:0.00} s, {log.Laps} laps, fastest {log.Fastest}, {log.Channels} channels, {log.Bytes} bytes");
    expected.Add(new { name, path = log.Path, rate, prec, crossings, restores, splits, garage, start_et = 1000.0, laps = log.Laps, fastest = log.Fastest });
    Expect[name] = (crossings.ToList(), splits.ToList(), restores.ToList(), garage);
}
File.WriteAllText(Path.Combine(outDir, "expected.json"), JsonSerializer.Serialize(expected, new JsonSerializerOptions { WriteIndented = true }));

// ---------------------------------------------------------------- read the logs back (as i2 would) and print them
foreach (var name in new[] { "full-high", "normal-normal", "full-precise" })
{
    var b = File.ReadAllBytes(Path.Combine(outDir, name + ".ld"));
    Console.WriteLine($"== {name}: header date '{Txt(b, 94, 16)}' time '{Txt(b, 126, 16)}' driver '{Txt(b, 158, 64)}' car '{Txt(b, 222, 64)}' venue '{Txt(b, 350, 64)}'");
    int p = (int)BitConverter.ToUInt32(b, 8);
    var beaconRaw = Array.Empty<short>(); int beaconHz = 0;
    var vals = new Dictionary<string, (int Freq, double[] V)>();
    while (p != 0)
    {
        int dp = (int)BitConverter.ToUInt32(b, p + 8), n = (int)BitConverter.ToUInt32(b, p + 12);
        int id = BitConverter.ToUInt16(b, p + 16), dta = BitConverter.ToUInt16(b, p + 18), size = BitConverter.ToUInt16(b, p + 20), freq = BitConverter.ToUInt16(b, p + 22);
        short shift = BitConverter.ToInt16(b, p + 24), mul = BitConverter.ToInt16(b, p + 26), scale = BitConverter.ToInt16(b, p + 28), dec = BitConverter.ToInt16(b, p + 30);
        string cn = Txt(b, p + 32, 32), unit = Txt(b, p + 72, 12);
        var v = new double[n];
        for (int i = 0; i < n; i++)
        {
            int at = dp + i * size;
            double raw = dta == 7 ? BitConverter.ToSingle(b, at) : size == 2 ? BitConverter.ToInt16(b, at) : size == 4 ? BitConverter.ToInt32(b, at) : (sbyte)b[at];
            v[i] = dta == 7 ? raw : raw * mul / (scale == 0 ? 1 : scale) / Math.Pow(10, dec) + shift;
        }
        vals[cn] = (freq, v);
        if (cn == "Beacon") { beaconRaw = new short[n]; for (int i = 0; i < n; i++) beaconRaw[i] = BitConverter.ToInt16(b, dp + i * 2); beaconHz = freq; }
        if (name != "normal-normal" || cn is "Ground Speed" or "Session Elapsed Time" or "Lap Number" or "FFB Output" or "Throttle Pos" or "Tyre Temp FL Outer" or "Tyre Temp FR Outer" or "GPS Latitude")
            Console.WriteLine($"   {cn,-28} {unit,-7} id {id,5} {freq,3} Hz n {n,6} dta {dta}/{size} dec {dec} mul {mul}  first {v.FirstOrDefault():0.####}  min {(n > 0 ? v.Min() : 0):0.####}  max {(n > 0 ? v.Max() : 0):0.####}");
        p = (int)BitConverter.ToUInt32(b, p + 4);
    }
    // beacons as i2 reads them: the whole second of the packet's sample plus its milliseconds
    var marks = new List<(double T, int Id)>();
    for (int s2 = 0; s2 + 3 < beaconRaw.Length; s2++)
        if ((ushort)beaconRaw[s2] == 0xE000 && (beaconRaw[s2 + 1] & 0x8000) != 0)
        {
            // i2's reading: the latest moment with the packet's milliseconds at or before the packet's last sample
            double T4 = (s2 + 3) / (double)beaconHz, t = Math.Floor(T4) + (beaconRaw[s2 + 2] & 0x3FF) / 1000.0;
            marks.Add((t > T4 + 1e-9 ? t - 1 : t, beaconRaw[s2 + 3])); s2 += 3;
        }
    Console.WriteLine("   lap beacons (i2): " + string.Join(", ", marks.Where(m => m.Id == 100).Select(m => m.T.ToString("0.000"))));
    Console.WriteLine("   split beacons (i2): " + string.Join(", ", marks.Where(m => m.Id == 56).Select(m => m.T.ToString("0.000"))));
    var laps = marks.Where(m => m.Id == 100).ToList();
    Console.WriteLine("   laps (i2): " + string.Join(", ", laps.Zip(laps.Skip(1), (a, c) => (c.T - a.T).ToString("0.000"))));
    var ex = Expect[name];
    var wantLaps = ex.Cross.Select(c => Math.Round(c - 1000.0, 3)).ToList();   // (the log starts at 1000.0025 - 0.0025)
    bool lapsOk = wantLaps.Count == laps.Count && wantLaps.Zip(laps, (w, g) => Math.Abs(w - g.T) <= 0.004).All(x => x);
    var wantTimes = ex.Cross.Zip(ex.Cross.Skip(1), (a, c) => Math.Round(c - a, 3, MidpointRounding.AwayFromZero)).ToList();
    var gotTimes = laps.Zip(laps.Skip(1), (a, c) => Math.Round(c.T - a.T, 3)).ToList();
    Console.WriteLine($"   CHECK lap times equal LMU's (rounded to ms): {(wantTimes.SequenceEqual(gotTimes) ? "PASS" : "FAIL")}  want {string.Join(", ", wantTimes)}  got {string.Join(", ", gotTimes)}");
    Console.WriteLine($"   CHECK lap beacons at LMU's lap starts (session time - 1000): {(lapsOk ? "PASS" : "FAIL")}  want {string.Join(", ", wantLaps.Select(x => x.ToString("0.000")))}");
    var wantSplits = ex.Splits.Select(c => Math.Round(c - 1000.0, 3)).ToList();
    var gotSplits = marks.Where(m => m.Id == 56).Select(m => m.T).ToList();
    int splitHits = wantSplits.Count(w => gotSplits.Any(g => Math.Abs(g - w) <= 0.004));
    Console.WriteLine($"   CHECK split beacons at LMU's sector times: {splitHits} of {wantSplits.Count} placed, {gotSplits.Count(g => !wantSplits.Any(w => Math.Abs(g - w) <= 0.004))} elsewhere");
    Console.WriteLine($"   CHECK no beacon at the garage teleport ({ex.Garage - 1000:0.00}): {(marks.Any(m => Math.Abs(m.T - (ex.Garage - 1000)) < 0.5) ? "FAIL" : "PASS")}");
    bool hold = true; short held = 0;
    for (int s3 = 0; s3 < beaconRaw.Length; s3++)
    {
        if ((ushort)beaconRaw[s3] == 0xE000 && s3 + 3 < beaconRaw.Length) { held = beaconRaw[s3 + 3]; s3 += 3; continue; }
        if (beaconRaw[s3] != held) { hold = false; break; }
    }
    Console.WriteLine($"   CHECK beacon holds the last id between packets: {(hold ? "PASS" : "FAIL")}");
    foreach (var g in new[] { "GPS Latitude", "GPS Longitude" })
        if (vals.TryGetValue(g, out var gv))
        {
            int same = 0; for (int i = 1; i < gv.V.Length; i++) if (gv.V[i] == gv.V[i - 1]) same++;
            Console.WriteLine($"   CHECK {g} moves every sample (no steps): {(same < gv.V.Length / 50 ? "PASS" : "FAIL")} ({same} repeats of {gv.V.Length}, first {gv.V[0]:0.0000000})");
        }
    if (vals.TryGetValue("Lap Number", out var ln)) Console.WriteLine($"   Lap Number {ln.V.Min()}..{ln.V.Max()}");
    if (vals.TryGetValue("Realtime Loss", out var rl))
        Console.WriteLine("   Realtime Loss nonzero (second: value): " + string.Join(", ", rl.V.Select((v, i) => (v, i)).Where(x => x.v != 0).Select(x => $"{x.i}: {x.v:0.00}")) +
            "   restores at " + string.Join(", ", ex.Restores.Select(r => (r - 1000).ToString("0.00"))));
    // FFB against the sine it was made from (log time -> session time: +1000 before the restore, +1000.46 after)
    if (vals.TryGetValue("FFB Output", out var ff))
    {
        double worst = 0;
        for (int i = 0; i < ff.V.Length; i++)
        {
            double lt = i / (double)ff.Freq, et = 1000 + lt;
            if (Expect[name].Restores.Any(r => lt > r - 1000 - 0.02 && lt < r - 1000 + 0.5) || lt > Expect[name].Garage - 1000 - 0.02) continue;
            double want = 50 * Math.Sin(et * 10);
            worst = Math.Max(worst, Math.Abs(ff.V[i] - want));
        }
        Console.WriteLine($"   FFB: {ff.V.Length} samples at {ff.Freq} Hz, largest difference from the source {worst:0.00} % (one 400 Hz step of the sine is up to {50 * 10 * 0.0025:0.00} %)");
    }
    if (vals.TryGetValue("Session Elapsed Time", out var etc))
    {
        var v = etc.V; int jumps = 0;
        for (int i = 1; i < v.Length; i++) if (Math.Abs(v[i] - v[i - 1] - 1.0 / etc.Freq) > 0.002) jumps++;
        Console.WriteLine($"   Session ET: {v.Length} samples, {jumps} steps that are not 1/{etc.Freq} s (the restore's clock jump should be the only one)");
    }
}
{
    var hb = File.ReadAllBytes(Path.Combine(outDir, "full-high.ld"));
    int metaAt = BitConverter.ToInt32(hb, 8);
    Console.WriteLine("HEADERHEX " + Convert.ToHexString(hb, 0, metaAt + 124 * 3));
}
Console.WriteLine("ldx: " + File.ReadAllText(Path.Combine(outDir, "full-high.ldx")).Replace("\n", " "));
Console.WriteLine("expected: " + File.ReadAllText(Path.Combine(outDir, "expected.json")).Replace("\n", " ").Replace("  ", ""));

static string Txt(byte[] b, int at, int len) { int e = at; while (e < at + len && b[e] != 0) e++; return Encoding.ASCII.GetString(b, at, e - at); }
