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
foreach (var (rate, prec, name) in new[] { (5, 3, "full-high"), (3, 1, "normal-normal"), (5, 2, "full-precise") })
{
    var s = new LoggerSettings { Enabled = true, DataRate = rate, Folder = outDir, ClassSubfolder = false, TrackSubfolder = false, FileNameFormat = name, CaptureMode = 0 };
    foreach (var g in Enum.GetValues<Group>()) s.Groups[g] = prec;
    using var run = new LogRun(s);
    var f = new Frame();
    double et = 1000.0, dist = 300.37;           // distance driven since the start
    int lap = 3; double lse = 994.0, cs1 = -1, cs2 = -1;
    var crossings = new List<double>(); var restores = new List<double>(); var splits = new List<double>();
    (double dist, int lap, double lse, double cs1, double cs2) saved = default;
    long ticks0 = Stopwatch.GetTimestamp();
    double scoreLse = lse, scoreCs1 = -1, scoreCs2 = -1, scoreDist = 0;
    var ffb = new List<(long Ticks, float V)>();
    for (int k = 0; k < 20000; k++)
    {
        double prevEt = et, prevDist = dist;
        if (k > 0) { et += 0.01; dist += V * 0.01; }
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
    }
    var log = run.Build(outDir);
    Console.WriteLine($"{name}: {log.Path} {log.Duration:0.00} s, {log.Laps} laps, fastest {log.Fastest}, {log.Channels} channels, {log.Bytes} bytes");
    expected.Add(new { name, path = log.Path, rate, prec, crossings, restores, splits, start_et = 1000.0, laps = log.Laps, fastest = log.Fastest });
}
File.WriteAllText(Path.Combine(outDir, "expected.json"), JsonSerializer.Serialize(expected, new JsonSerializerOptions { WriteIndented = true }));
