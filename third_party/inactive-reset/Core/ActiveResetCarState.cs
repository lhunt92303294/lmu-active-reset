// Active Reset patch 5 (v0.8.0): car state for Basic reset - fuel, virtual energy, battery, engine and brake
// temperatures, tyre wear (found by a read-only learner that follows LMU's own telemetry) and the exact tyre thermal
// state (the engine's discovered tyre layout). Saved with the checkpoint, written back inside the direct reset's
// physics pause, then checked against the telemetry. Nothing is written that was not proven at save and again at restore.
using System.Text.Json;
using System.Text.Json.Nodes;
namespace InactiveReset.Core;

public enum CarQuantityKind { Proportional, Temperature, Flag }

/// <summary>A value that LMU reports in its telemetry and Basic reset can learn and restore.</summary>
public sealed record CarQuantity(string Id, string Label, CarQuantityKind Kind, double MinChange, double Tolerance,
    double VerifyTolerance, Func<CarTelemetry, double> Read)
{
    private static readonly string[] Wheels = ["FL", "FR", "RL", "RR"];
    public static readonly CarQuantity[] All =
    [
        new("fuel", "fuel", CarQuantityKind.Proportional, 0.15, 0.003, 0.6, t => t.Fuel),
        new("energy", "virtual energy", CarQuantityKind.Proportional, 0.004, 0.0001, 0.02, t => t.VirtualEnergy),
        // tolerance 0.5 %: the battery charges and drains so fast that memory and telemetry are a few ms apart
        new("battery", "battery charge", CarQuantityKind.Proportional, 0.01, 0.005, 0.04, t => t.BatteryFraction),
        // Active Reset patch 9 (v0.9.8): the pit limiter (on/off); learned from a byte that follows it when you switch it
        new("limiter", "pit limiter", CarQuantityKind.Flag, 0.5, 0.01, 0.5, t => t.SpeedLimiter),
        // Active Reset patch 12 (v0.9.12): the brake pressure the car had at the save (usually none). Without it a car that
        // stood with LMU's brake hold on (in the pits) kept that pressure for a moment after the restore and locked its
        // wheels. Not checked afterwards (it follows your pedal straight away).
        .. Enumerable.Range(0, 4).Select(i => new CarQuantity("pressure" + i, Wheels[i] + " brake pressure",
            CarQuantityKind.Proportional, 0.05, 0.002, 2, t => t.BrakePressure?[i] ?? double.NaN)),
        new("water", "water temperature", CarQuantityKind.Temperature, 1.0, 0.3, 3, t => t.WaterCelsius),
        new("oil", "oil temperature", CarQuantityKind.Temperature, 1.0, 0.3, 3, t => t.OilCelsius),
        .. Enumerable.Range(0, 4).Select(i => new CarQuantity("brake" + i, Wheels[i] + " brake temperature",
            CarQuantityKind.Temperature, 15, 3, 80, t => t.BrakeCelsius[i])),
        .. Enumerable.Range(0, 4).Select(i => new CarQuantity("wear" + i, Wheels[i] + " tyre wear",
            CarQuantityKind.Proportional, 0.002, 0.00002, 0.003, t => t.Wear[i])),
        // (v0.11.8 learned the tyre pressures here; v0.12.2 restores the tyre's gas state instead - TyreThermal.Gas - because
        // LMU computes the pressure from it: the places that followed the reported pressure were display copies or
        // derived values that never matched exactly.)
    ];

    /// <summary>Active Reset patch 19 (v0.10.1): values that hold by themselves once written (unlike the brake and tyre values,
    /// which LMU recomputes from a deeper model), with the change between two telemetry reads 0.1 s apart that only LMU
    /// setting the value can explain (refuelling, a new battery charge). null = not watched after a restore.</summary>
    public double? Jump => Id switch
    {
        "fuel" => 0.8, "energy" => 0.01, "battery" => 0.06, "water" or "oil" => 6, _ => null,
    };
}

/// <summary>Where a learned value lives: Region 0 = vehicle, 1 = physics; Pointer = offset of a pointer in that
/// region (-1 = directly in the region); Offset inside the region or the pointed-to object. memory = Scale * telemetry + Bias.</summary>
public sealed record CarSlot(int Region, int Pointer, int Offset, int Width, double Scale, double Bias)
{
    public string Describe() => $"{(Region == 0 ? "vehicle" : "physics")}{(Pointer >= 0 ? $"->[0x{Pointer:X}]" : "")}+0x{Offset:X} {(Width == 8 ? "f64" : Width == 1 ? "u8" : "f32")} x{Scale:G6}{(Bias != 0 ? $" +{Bias:G6}" : "")}";
}

/// <summary>One read of the car's memory: the vehicle and physics structures and the objects they point to.</summary>
internal sealed class CarMemory
{
    // Active Reset patch 7 (v0.9.6): the whole vehicle structure (fuel and hybrid values also live above 0x1A000)
    public const int VehicleSize = 0x46000, PhysicsSize = 0x10000, ObjectSize = 0x800, MaxObjects = 768, Page = 0x1000;
    public ulong[] Base = new ulong[2];
    public byte[][] Data = new byte[2][];
    public bool[][] Readable = new bool[2][];
    public readonly Dictionary<(int Region, int Pointer), (ulong Address, byte[] Data)> Objects = new();

    public static CarMemory Read(ProcessMemory memory, ulong vehicle, ulong physics)
    {
        var m = new CarMemory();
        (m.Data[0], m.Readable[0]) = Region(memory, vehicle, VehicleSize);
        (m.Data[1], m.Readable[1]) = Region(memory, physics, PhysicsSize);
        m.Base[0] = vehicle; m.Base[1] = physics;
        var seen = new HashSet<ulong>();
        var buffer = new byte[ObjectSize];
        for (var r = 1; r >= 0 && m.Objects.Count < MaxObjects; r--)          // physics first: most state lives there
            for (var o = 0; o + 8 <= m.Data[r].Length && m.Objects.Count < MaxObjects; o += 8)
            {
                if (!m.Readable[r][o / Page]) continue;
                var p = BitConverter.ToUInt64(m.Data[r], o);
                if (p < 0x10000 || p > 0x7FFF_FFFF_0000 || p % 8 != 0 || m.Inside(p) || !seen.Add(p)) continue;
                if (!memory.TryRead(p, buffer, out _)) continue;
                m.Objects[(r, o)] = (p, (byte[])buffer.Clone());
            }
        return m;
    }

    private bool Inside(ulong p) => (p >= Base[0] && p < Base[0] + VehicleSize) || (p >= Base[1] && p < Base[1] + PhysicsSize);

    private static (byte[], bool[]) Region(ProcessMemory memory, ulong address, int size)
    {
        var data = new byte[size];
        var ok = new bool[size / Page];
        for (var page = 0; page < ok.Length; page++)
            ok[page] = memory.TryRead(address + (ulong)(page * Page), data.AsSpan(page * Page, Page), out _);
        return (data, ok);
    }

    public bool TryValue(CarSlot s, out double value)
    {
        value = 0;
        byte[] data;
        if (s.Pointer < 0)
        {
            if (s.Offset < 0 || s.Offset + s.Width > Data[s.Region].Length || !Readable[s.Region][s.Offset / Page] ||
                !Readable[s.Region][(s.Offset + s.Width - 1) / Page]) return false;
            data = Data[s.Region];
        }
        else
        {
            if (!Objects.TryGetValue((s.Region, s.Pointer), out var obj) || s.Offset + s.Width > obj.Data.Length) return false;
            data = obj.Data;
        }
        value = s.Width == 8 ? BitConverter.ToDouble(data, s.Offset) : s.Width == 1 ? data[s.Offset] : BitConverter.ToSingle(data, s.Offset);
        return double.IsFinite(value);
    }

    /// <summary>Every slot of every region with its value now and in an earlier read (same objects only).</summary>
    public static IEnumerable<(CarSlot Slot, double Before, double Now)> Pairs(CarMemory before, CarMemory now)
    {
        for (var r = 0; r < 2; r++)
            foreach (var p in Pairs(r, -1, before.Data[r], now.Data[r], before.Readable[r], now.Readable[r])) yield return p;
        foreach (var (key, obj) in now.Objects)
            if (before.Objects.TryGetValue(key, out var old) && old.Address == obj.Address)
                foreach (var p in Pairs(key.Region, key.Pointer, old.Data, obj.Data, null, null)) yield return p;
    }

    /// <summary>Every byte that is 0 or 1 in both reads and changed between them (for on/off values).</summary>
    public static IEnumerable<(CarSlot Slot, double Before, double Now)> FlagPairs(CarMemory before, CarMemory now)
    {
        IEnumerable<(CarSlot, double, double)> Bytes(int region, int pointer, byte[] a, byte[] b, bool[]? okA, bool[]? okB)
        {
            for (var o = 0; o < a.Length && o < b.Length; o++)
            {
                if (okA != null && (!okA[o / Page] || !okB![o / Page])) continue;
                if (a[o] != b[o] && a[o] <= 1 && b[o] <= 1) yield return (new CarSlot(region, pointer, o, 1, 1, 0), a[o], b[o]);
            }
        }
        for (var r = 0; r < 2; r++)
            foreach (var p in Bytes(r, -1, before.Data[r], now.Data[r], before.Readable[r], now.Readable[r])) yield return p;
        foreach (var (key, obj) in now.Objects)
            if (before.Objects.TryGetValue(key, out var old) && old.Address == obj.Address)
                foreach (var p in Bytes(key.Region, key.Pointer, old.Data, obj.Data, null, null)) yield return p;
    }

    private static IEnumerable<(CarSlot, double, double)> Pairs(int region, int pointer, byte[] a, byte[] b, bool[]? okA, bool[]? okB)
    {
        for (var o = 0; o + 4 <= a.Length; o += 4)
        {
            if (okA != null && (!okA[o / Page] || !okB![o / Page])) continue;
            yield return (new CarSlot(region, pointer, o, 4, 1, 0), BitConverter.ToSingle(a, o), BitConverter.ToSingle(b, o));
            if (o % 8 == 0 && o + 8 <= a.Length)
                yield return (new CarSlot(region, pointer, o, 8, 1, 0), BitConverter.ToDouble(a, o), BitConverter.ToDouble(b, o));
        }
    }
}

/// <summary>Learned value locations for one LMU build and car, with the learner's progress.</summary>
public sealed class CarStateLearner
{
    private sealed class Candidate
    {
        public required CarSlot Slot; public int Hits; public double Min, Max; public bool Predicted; public int Changes; public double Last = double.NaN;
        public bool Seeded, Rescaled;           // from another car on this LMU version; scale fitted to this car once
    }
    private sealed class Progress
    {
        public CarMemory? Base; public double BaseValue; public DateTime BaseAt;
        public List<Candidate>? Candidates; public List<CarSlot>? Learned; public string Status = "waiting for the value to change";
        public bool PredictTried, SeedTried;
        public CarMemory? Mid; public double MidValue;               // battery: a second sample for the 3-point search
    }

    private readonly string _path;
    // Active Reset patch 17 (v0.9.19): locations other cars learned on this LMU version (the car data has the same layout for
    // every car of one version), tried first for a new car and proven against this car's own telemetry
    private readonly Dictionary<string, List<CarSlot>> _seeds = new();
    private readonly Dictionary<string, Progress> _progress = CarQuantity.All.ToDictionary(q => q.Id, _ => new Progress());
    // Active Reset patch 19 (v0.10.1): places that matched the telemetry but did not hold a restored value (copies LMU makes
    // for its display, rewritten from the real value every update). Never learned again, for any car of this LMU version.
    private readonly Dictionary<string, HashSet<(int, int, int, int)>> _rejected = new();
    private readonly Dictionary<string, int> _failures = new();
    private readonly object _lock = new();
    public string Vehicle { get; }

    private static (int, int, int, int) Key(CarSlot s) => (s.Region, s.Pointer, s.Offset, s.Width);
    private bool IsRejected(string id, CarSlot s) => _rejected.TryGetValue(id, out var r) && r.Contains(Key(s));

    private void AddRejected(JsonNode? node)
    {
        if (node is not JsonObject list) return;
        foreach (var (id, slots) in list)
        {
            if (!_progress.ContainsKey(id) || slots is not JsonArray array) continue;
            var set = _rejected.TryGetValue(id, out var r) ? r : _rejected[id] = new();
            foreach (var x in array) set.Add(Key(JsonSerializer.Deserialize<CarSlot>(x!.ToJsonString())!));
        }
    }

    /// <summary>The engine's wheel stride in the physics structure (0 = unknown), for per-wheel values.</summary>
    public long WheelStride { get; set; }

    public CarStateLearner(string directory, string hash, string vehicle, string? seedFile = null)
    {
        Vehicle = vehicle;
        var safe = new string(vehicle.Select(c => char.IsLetterOrDigit(c) ? c : '_').ToArray());
        _path = Path.Combine(directory, $"{hash[..16]}-{(safe.Length > 60 ? safe[..60] : safe)}.json");
        // the other cars' places and the built-in ones first: they also bring the places known not to hold
        try { LoadSeeds(directory, hash[..16]); }
        catch (Exception) { /* without seeds: learned the usual way */ }
        try { LoadBuiltInSeeds(seedFile, hash); }
        catch (Exception) { /* without built-in seeds: learned the usual way */ }
        try
        {
            if (File.Exists(_path) && JsonNode.Parse(File.ReadAllText(_path)) is JsonObject root &&
                root["vehicle"]?.GetValue<string>() == vehicle)
            {
                AddRejected(root["rejected"]);
                if (root["quantities"] is JsonObject list)
                    foreach (var (id, node) in list)
                        if (_progress.TryGetValue(id, out var p) && node is JsonArray slots)
                        {
                            var learned = Clean(slots.Select(s => JsonSerializer.Deserialize<CarSlot>(s!.ToJsonString())!).ToList())
                                .Where(s => !IsRejected(id, s)).ToList();
                            if (learned.Count == 0) continue;                                    // only places that don't hold: learn again
                            if (id == "battery" && !learned.Any(s => s.Region == 1)) continue;   // display copies only: learn again
                            if (id == "energy" && !learned.Any(s => s.Region == 1)) continue;    // patch 33: the same for the energy
                            p.Learned = learned;
                            p.Status = "learned";
                        }
            }
        }
        catch (Exception) { /* a damaged file is relearned */ }
        foreach (var (id, list) in _seeds) list.RemoveAll(s => IsRejected(id, s));
    }

    /// <summary>A restored value did not hold at its learned places (checked after an on-track restore). The second time
    /// the places are rejected and the value is learned again elsewhere. True when that happened.</summary>
    public bool ReportNotHolding(string id, IEnumerable<CarSlot> slots)
    {
        lock (_lock)
        {
            if (!_progress.ContainsKey(id)) return false;
            _failures[id] = _failures.GetValueOrDefault(id) + 1;
            if (_failures[id] < 2) return false;
            _failures.Remove(id);
            var set = _rejected.TryGetValue(id, out var r) ? r : _rejected[id] = new();
            foreach (var s in slots) set.Add(Key(s));
            if (_seeds.TryGetValue(id, out var seeded)) seeded.RemoveAll(s => IsRejected(id, s));
            _progress[id] = new Progress { Status = "learning again (the learned place did not hold the restored value)" };
            Save();
            return true;
        }
    }

    /// <summary>The locations every other car learned on this LMU version, most often found first (at most 16 per value).</summary>
    private void LoadSeeds(string directory, string prefix)
    {
        if (!Directory.Exists(directory)) return;
        var counts = new Dictionary<string, Dictionary<CarSlot, int>>();
        foreach (var file in Directory.EnumerateFiles(directory, prefix + "-*.json"))
        {
            if (string.Equals(Path.GetFullPath(file), Path.GetFullPath(_path), StringComparison.OrdinalIgnoreCase)) continue;
            try
            {
                if (JsonNode.Parse(File.ReadAllText(file)) is not JsonObject root) continue;
                AddRejected(root["rejected"]);                    // the same layout for every car: a copy is a copy for all
                if (root["quantities"] is not JsonObject list) continue;
                foreach (var (id, node) in list)
                {
                    if (!_progress.ContainsKey(id) || node is not JsonArray slots) continue;
                    var c = counts.TryGetValue(id, out var d) ? d : counts[id] = new();
                    foreach (var slot in Clean(slots.Select(x => JsonSerializer.Deserialize<CarSlot>(x!.ToJsonString())!).ToList()))
                        c[slot] = c.GetValueOrDefault(slot) + 1;
                }
            }
            catch (Exception) { /* a damaged file is skipped */ }
        }
        foreach (var (id, c) in counts)
        {
            // the same place with another scale (another car's battery size) is one seed: the scale is fitted per car
            var seeds = c.OrderByDescending(kv => kv.Value).Select(kv => kv.Key)
                .GroupBy(x => (x.Region, x.Pointer, x.Offset, x.Width)).Select(g => g.First()).Take(16).ToList();
            if (seeds.Count > 0) _seeds[id] = seeds;
        }
    }

    /// <summary>Active Reset patch 18 (v0.9.20): places proven on Sector's build and moved to this build with its Sector layout
    /// (car-seeds.json, only for the exact exe it was made for). Tried before the other cars' places; still proven
    /// against this car's telemetry like every seed.</summary>
    private void LoadBuiltInSeeds(string? file, string hash)
    {
        if (string.IsNullOrEmpty(file) || !File.Exists(file)) return;
        if (JsonNode.Parse(File.ReadAllText(file)) is not JsonObject root || root["quantities"] is not JsonObject list) return;
        if (!string.Equals(root["exe_sha256"]?.GetValue<string>(), hash, StringComparison.OrdinalIgnoreCase)) return;
        AddRejected(root["rejected"]);
        foreach (var (id, node) in list)
        {
            if (!_progress.ContainsKey(id) || node is not JsonArray slots) continue;
            var builtIn = slots.Select(x => JsonSerializer.Deserialize<CarSlot>(x!.ToJsonString())!).ToList();
            var others = _seeds.TryGetValue(id, out var o) ? o : new List<CarSlot>();
            _seeds[id] = builtIn.Concat(others.Where(x => !builtIn.Any(b => b.Region == x.Region && b.Pointer == x.Pointer &&
                                                                              b.Offset == x.Offset && b.Width == x.Width)))
                .Take(16).ToList();
        }
    }

    public IReadOnlyList<CarSlot>? Learned(string id) { lock (_lock) return _progress[id].Learned; }

    /// <summary>Per value: "learned", or what the learner is waiting for.</summary>
    public IReadOnlyDictionary<string, string> Status()
    {
        lock (_lock) return CarQuantity.All.ToDictionary(q => q.Label, q => _progress[q.Id].Status);
    }

    /// <summary>A learned location stopped matching the telemetry: learn it again.</summary>
    private readonly Dictionary<string, int> _misses = new();

    /// <summary>Active Reset patch 20 (v0.10.1): a learned value did not match the telemetry at a save. One miss can be
    /// timing (brake pressure follows the pedal within milliseconds); only the third miss in a row means learning it
    /// again. True = forget it now.</summary>
    public bool Missed(string id)
    {
        lock (_lock)
        {
            _misses[id] = _misses.GetValueOrDefault(id) + 1;
            if (_misses[id] < 3) return false;
            _misses.Remove(id);
            return true;
        }
    }

    public void Matched(string id) { lock (_lock) _misses.Remove(id); }

    /// <summary>Active Reset patch 26 (v0.11.6): virtual energy is kept in Joules, and how many Joules make 100 % differs
    /// per track and session (the stint's energy allowance). The places stay the same; only the scale changes. When every
    /// learned place of the value moved by the same factor against the telemetry (the place in the physics and at least
    /// one more, within 0.2 %), that factor is the new allowance: the scales are adjusted and the value is kept instead
    /// of being learned again from scratch. Places that do not agree are dropped. Null when it does not fit.</summary>
    internal IReadOnlyList<CarSlot>? TryRescale(CarQuantity q, CarMemory memory, double lo, double hi, out double factor)
    {
        factor = double.NaN;
        lock (_lock)
        {
            if (_progress[q.Id].Learned is not { } learned) return null;
            double f = (lo + hi) / 2;
            if (!(f >= 0.05)) return null;                                  // near empty the factor is not reliable
            var ratio = learned.Select(s => memory.TryValue(s, out var v) ? (v - s.Bias) / s.Scale / f : double.NaN).ToList();
            var phys = Enumerable.Range(0, learned.Count).Where(i => learned[i].Region == 1).ToList();
            if (phys.Count == 0 || !double.IsFinite(ratio[phys[0]])) return null;
            double k = ratio[phys[0]];
            if (!(k > 0.5 && k < 2)) return null;
            var agree = Enumerable.Range(0, learned.Count).Where(i => double.IsFinite(ratio[i]) && Math.Abs(ratio[i] - k) <= 2e-3 * k).ToList();
            if (agree.Count < 2 || !phys.All(agree.Contains)) return null;
            var slots = agree.Select(i => learned[i] with { Scale = learned[i].Scale * ratio[i] }).ToList();
            if (!slots.All(s => memory.TryValue(s, out var v) && Fits(q, s, v, lo, hi))) return null;
            _progress[q.Id].Learned = slots;
            _progress[q.Id].Status = "learned";
            _misses.Remove(q.Id);
            Save();
            factor = k;
            return slots;
        }
    }

    public void Forget(string id)
    {
        lock (_lock) { _progress[id] = new Progress { Status = "learning again (no longer matched)" }; Save(); }
    }

    internal static bool Fits(CarQuantity q, CarSlot s, double memory, double lo, double hi, double minTolerance = 0)
    {
        double a = s.Scale * lo + s.Bias, b = s.Scale * hi + s.Bias;
        if (a > b) (a, b) = (b, a);
        double tol = Math.Abs(s.Scale) * Math.Max(Math.Max(q.Tolerance, minTolerance), 2e-4 * Math.Max(Math.Abs(lo), Math.Abs(hi)));
        return memory >= a - tol && memory <= b + tol;
    }

    /// <summary>v0.22.10: does a place that was learned before still hold LMU's value? LMU keeps counting below zero once the
    /// virtual energy is used up, while its telemetry stays at 0 - so at 0 an energy place may also be (a little) negative.</summary>
    internal static bool FitsLearned(CarQuantity q, CarSlot s, double memory, double lo, double hi, double minTolerance = 0)
    {
        if (Fits(q, s, memory, lo, hi, minTolerance)) return true;
        if (q.Id != "energy" || lo > 0 || s.Scale == 0) return false;
        double fraction = (memory - s.Bias) / s.Scale;
        return fraction < 0 && fraction > -1;
    }

    /// <summary>One learning step: a read of the car's memory between two telemetry reads (all read-only).</summary>
    internal void Step(CarMemory memory, CarTelemetry before, CarTelemetry after)
    {
        lock (_lock)
        {
            var changed = false;
            foreach (var q in CarQuantity.All)
            {
                var p = _progress[q.Id];
                if (p.Learned != null) continue;
                double lo = Math.Min(q.Read(before), q.Read(after)), hi = Math.Max(q.Read(before), q.Read(after));
                if (!double.IsFinite(lo) || !double.IsFinite(hi)) { p.Status = "not reported by this car"; continue; }
                if (hi - lo > q.MinChange) continue;                     // changing too fast inside one read: skip sample
                double now = (lo + hi) / 2;
                if (p.Candidates == null && !p.SeedTried && _seeds.TryGetValue(q.Id, out var seeded) && seeded.Count > 0)
                {
                    p.SeedTried = true;
                    p.Candidates = seeded.Select(sl => new Candidate { Slot = sl, Seeded = true, Min = now, Max = now }).ToList();
                    p.Base = null;
                    p.Status = $"checking {p.Candidates.Count} locations known from other cars";
                }
                if (!p.PredictTried && (p.Candidates == null || !p.Candidates.Any(c => c.Seeded)) &&
                    Predict(q) is { Count: > 0 } predicted)       // also replaces a search still running
                {
                    p.PredictTried = true;
                    // the same value of the other wheels is already known: the four wheels sit at a fixed stride
                    p.Candidates = predicted.Select(sl => new Candidate { Slot = sl, Predicted = true, Min = now, Max = now }).ToList();
                    p.Base = null;
                    p.Status = $"checking {p.Candidates.Count} likely locations (from the other wheels)";
                }
                if (p.Candidates == null)
                {
                    if (p.Base == null || DateTime.UtcNow - p.BaseAt > TimeSpan.FromMinutes(4))
                    {
                        p.Base = memory; p.BaseValue = now; p.BaseAt = DateTime.UtcNow; p.Mid = null;
                        continue;
                    }
                    if (Math.Abs(now - p.BaseValue) < q.MinChange) continue;
                    if (q.Id is "battery" or "energy")
                    {
                        // the battery may be kept as energy with an offset: memory = k * fraction + b, found from three
                        // samples at three different charge levels (a straight line through all three). Active Reset patch
                        // 19: virtual energy too - the fraction LMU reports has copies that do not hold; the value itself
                        // may be kept as energy used (a negative scale with an offset).
                        if (p.Mid == null) { p.Mid = memory; p.MidValue = now; continue; }
                        if (Math.Abs(now - p.MidValue) < q.MinChange) continue;
                        p.Candidates = FindLine(q, p.Base, p.Mid, memory, p.BaseValue, p.MidValue, now);
                        p.Mid = null;
                    }
                    else p.Candidates = Find(q, p.Base, memory, p.BaseValue, now);
                    p.Candidates.RemoveAll(c => IsRejected(q.Id, c.Slot));
                    p.Base = null;
                    if (p.Candidates.Count == 0) { p.Candidates = null; p.Status = "not found yet, still looking"; continue; }
                    p.Status = $"checking {p.Candidates.Count} possible locations";
                    foreach (var c in p.Candidates) { c.Min = Math.Min(p.BaseValue, now); c.Max = Math.Max(p.BaseValue, now); c.Hits = 2; c.Changes = 1; c.Last = now; }
                    continue;
                }
                // a seed with another car's scale gets one chance to take this car's scale (battery size, brake pressure)
                foreach (var c in p.Candidates.Where(x => x.Seeded && !x.Rescaled && q.Kind == CarQuantityKind.Proportional))
                    if (memory.TryValue(c.Slot, out var v0) && !Fits(q, c.Slot, v0, lo, hi) && Math.Abs(now) >= q.MinChange)
                    {
                        var k = (v0 - c.Slot.Bias) / now;
                        if (double.IsFinite(k) && Math.Abs(k) is > 1e-6 and < 1e9) { c.Slot = c.Slot with { Scale = k }; c.Rescaled = true; }
                    }
                p.Candidates.RemoveAll(c => !memory.TryValue(c.Slot, out var v) || !Fits(q, c.Slot, v, lo, hi));
                foreach (var c in p.Candidates)
                {
                    c.Hits++; c.Min = Math.Min(c.Min, lo); c.Max = Math.Max(c.Max, hi);
                    if (!double.IsNaN(c.Last) && Math.Abs(now - c.Last) >= q.MinChange) c.Changes++;
                    c.Last = now;
                }
                if (p.Candidates.Count == 0) { p.Candidates = null; p.Status = "not found yet, still looking"; continue; }
                // a location predicted from the other wheels needs less movement to be proven than one found by search
                // an on/off value is proven by switching it: the byte followed at least three switches
                // a seed (the same place on another car) is proven by matching this car's telemetry for 8 samples; one
                // whose scale was fitted to this car also needs the value to move
                // (a proportional seed must also have been seen at a clear non-zero value: at 0 every scale fits)
                // Active Reset patch 30 (v0.15.1): a seed of a changing value (fuel, energy, temperatures...) must also
                // have followed a change: a constant place (e.g. the fuel set for the start, while the car stands in the
                // garage) matched 8 samples of a value that did not move, and was then wrongly learned as the fuel
                var proven = p.Candidates.Where(c => c.Seeded ? c.Hits >= 8 && (q.Kind == CarQuantityKind.Flag ? !c.Rescaled || c.Max - c.Min >= q.MinChange
                                                                                                               : c.Max - c.Min >= q.MinChange) &&
                        (q.Kind != CarQuantityKind.Proportional || Math.Max(Math.Abs(c.Min), Math.Abs(c.Max)) >= q.MinChange)
                    : q.Kind == CarQuantityKind.Flag ? c.Hits >= 6 && c.Changes >= 2
                    : c.Hits >= 6 && c.Max - c.Min >= (c.Predicted ? 1 : 3) * q.MinChange).ToList();
                if (proven.Count == 0) { p.Status = $"checking {p.Candidates.Count} possible locations"; continue; }
                if (proven.Count > 8) { p.Candidates = null; p.Status = "too many possible locations, looking again"; continue; }
                var slotsProven = Clean(proven.Select(c => c.Slot).ToList());
                // the battery itself lives in the physics; the vehicle values are copies for LMU's display and do not hold
                if (q.Id == "battery" && !slotsProven.Any(s => s.Region == 1))
                {
                    if (p.Candidates.Any(c => c.Slot.Region == 1)) { p.Status = "found the display copies, waiting for the battery itself"; continue; }
                    p.Candidates = null; p.Status = "found only display copies, still looking"; continue;
                }
                // Active Reset patch 31 (v0.15.2): the same for the brake temperatures - LMU's vehicle copies are rewritten
                // from the physics at once, so restoring only them changed nothing (the brakes stayed at the live value)
                if (q.Id.StartsWith("brake", StringComparison.Ordinal) && !slotsProven.Any(s => s.Region == 1))
                {
                    if (p.Candidates.Any(c => c.Slot.Region == 1)) { p.Status = "found the display copies, waiting for the brake itself"; continue; }
                    p.Candidates = null; p.Status = "found only display copies, still looking"; continue;
                }
                // Active Reset patch 33 (v0.15.8): the same for the virtual energy - its vehicle values are LMU's display
                // copies of the energy kept in the physics; restored there it went straight back (after a rejoin it showed
                // the pit menu's value)
                if (q.Id == "energy" && !slotsProven.Any(s => s.Region == 1))
                {
                    if (p.Candidates.Any(c => c.Slot.Region == 1)) { p.Status = "found the display copies, waiting for the energy itself"; continue; }
                    p.Candidates = null; p.Status = "found only display copies, still looking"; continue;
                }
                p.Learned = slotsProven;
                p.Candidates = null;
                p.Status = "learned";
                changed = true;
            }
            if (Disambiguate()) changed = true;
            if (changed) Save();
        }
    }

    /// <summary>Drops a 4-byte location that is the upper half of an 8-byte one in the same list (not a value of its own).</summary>
    private static List<CarSlot> Clean(List<CarSlot> slots) =>
        slots.Where(s => !(s.Width == 4 && slots.Any(t => t.Width == 8 && t.Region == s.Region && t.Pointer == s.Pointer &&
                                                         (s.Offset == t.Offset + 4 || s.Offset == t.Offset)))).ToList();

    /// <summary>Active Reset patch 14 (v0.9.14): two wheels of one axle often report the same value (brake pressure: front left =
    /// front right), so the learner proves the same locations for both. Split such a pair by the wheel stride: of two
    /// locations one stride apart in the same structure the lower belongs to the lower wheel; locations that are not
    /// per wheel are dropped from both. True when something changed.</summary>
    private bool Disambiguate()
    {
        if (WheelStride <= 0) return false;
        var changed = false;
        foreach (var kind in new[] { "brake", "wear", "pressure" })
            for (var a = 0; a < 4; a++)
                for (var b = a + 1; b < 4; b++)
                {
                    var la = _progress[kind + a].Learned;
                    var lb = _progress[kind + b].Learned;
                    if (la == null || lb == null || la.Count != lb.Count || !la.All(lb.Contains)) continue;
                    long step = (b - a) * WheelStride;
                    var forA = la.Where(x => la.Any(y => y.Region == x.Region && y.Pointer == x.Pointer && y.Width == x.Width &&
                                                         y.Offset - x.Offset == step)).ToList();
                    if (forA.Count == 0) continue;
                    var forB = forA.Select(x => la.First(y => y.Region == x.Region && y.Pointer == x.Pointer && y.Width == x.Width &&
                                                              y.Offset - x.Offset == step)).ToList();
                    _progress[kind + a].Learned = forA;
                    _progress[kind + b].Learned = forB;
                    changed = true;
                }
        return changed;
    }

    /// <summary>For a per-wheel value (brake temperature, tyre wear): where it should be, from two other wheels whose
    /// locations are learned and sit a fixed stride apart in the same structure. Proven like any other candidate.</summary>
    private List<CarSlot> Predict(CarQuantity q)
    {
        var result = new List<CarSlot>();
        var m = System.Text.RegularExpressions.Regex.Match(q.Id, @"^(brake|wear|pressure)([0-3])$");
        if (!m.Success) return result;
        string kind = m.Groups[1].Value;
        int wheel = int.Parse(m.Groups[2].Value);
        var known = Enumerable.Range(0, 4).Where(i => i != wheel && _progress[kind + i].Learned != null)
            .ToDictionary(i => i, i => _progress[kind + i].Learned!);
        foreach (var (a, slotsA) in known)
            foreach (var (b, slotsB) in known)
            {
                if (b <= a) continue;
                foreach (var sa in slotsA)
                    foreach (var sb in slotsB)
                    {
                        if (sa.Region != sb.Region || sa.Pointer != sb.Pointer || sa.Width != sb.Width || sa.Bias != sb.Bias ||
                            Math.Abs(sa.Scale - sb.Scale) > 1e-3 * Math.Abs(sa.Scale)) continue;
                        int diff = sb.Offset - sa.Offset;
                        if (diff == 0 || diff % (b - a) != 0) continue;
                        int stride = diff / (b - a);
                        if (Math.Abs(stride) > 0x1000) continue;
                        var slot = sa with { Offset = sa.Offset + (wheel - a) * stride };
                        if (slot.Offset >= 0 && !result.Contains(slot)) result.Add(slot);
                    }
            }
        return result.Count > 16 ? [] : result;
    }

    /// <summary>Slots on one straight line with the telemetry through three samples (memory = k * value + b).</summary>
    /// <summary>The places that follow a value as memory = k * value + b over three samples (for the battery probe).</summary>
    internal static List<CarSlot> SearchLine(CarQuantity q, CarMemory a, CarMemory b, CarMemory c, double t0, double t1, double t2) =>
        FindLine(q, a, b, c, t0, t1, t2).Select(x => x.Slot).ToList();

    private static List<Candidate> FindLine(CarQuantity q, CarMemory a, CarMemory b, CarMemory c, double t0, double t1, double t2)
    {
        var found = new List<Candidate>();
        if (Math.Abs(t1 - t0) < q.MinChange || Math.Abs(t2 - t0) < q.MinChange || Math.Abs(t2 - t1) < q.MinChange) return found;
        foreach (var (slot, v0, v1) in CarMemory.Pairs(a, b))
        {
            if (!double.IsFinite(v0) || !double.IsFinite(v1) || v0 == v1 || Math.Abs(v0) > 1e12 || Math.Abs(v1) > 1e12) continue;
            var k = (v1 - v0) / (t1 - t0);
            if (!double.IsFinite(k) || Math.Abs(k) < 1e-6 || Math.Abs(k) > 1e9) continue;
            var bias = v0 - k * t0;
            var s = slot with { Scale = k, Bias = bias };
            if (!c.TryValue(s, out var v2) || !Fits(q, s, v2, t2, t2)) continue;
            found.Add(new Candidate { Slot = s });
            if (found.Count > 256) return [];
        }
        return found;
    }

    private static List<Candidate> Find(CarQuantity q, CarMemory before, CarMemory now, double t0, double t1)
    {
        var found = new List<Candidate>();
        if (q.Kind == CarQuantityKind.Flag)
        {
            foreach (var (slot, v0, v1) in CarMemory.FlagPairs(before, now))
            {
                if (v0 != Math.Round(t0) || v1 != Math.Round(t1)) continue;
                found.Add(new Candidate { Slot = slot });
                if (found.Count > 256) return [];
            }
            return found;
        }
        foreach (var (slot, v0, v1) in CarMemory.Pairs(before, now))
        {
            if (!double.IsFinite(v0) || !double.IsFinite(v1) || v0 == v1 || Math.Abs(v0) > 1e7 || Math.Abs(v1) > 1e7) continue;
            if (q.Kind == CarQuantityKind.Temperature)
            {
                foreach (var bias in new[] { 0.0, 273.15 })
                {
                    var s = slot with { Bias = bias };
                    if (Math.Abs(v1 - v0) >= q.MinChange / 2 && Fits(q, s, v0, t0, t0) && Fits(q, s, v1, t1, t1))
                    { found.Add(new Candidate { Slot = s }); break; }
                }
            }
            else
            {
                if (t0 == 0 || t1 == 0) continue;
                var k = (v1 - v0) / (t1 - t0);
                // the battery may be kept as energy (joules or kWh) instead of a fraction: a much wider scale
                bool wide = q.Id == "battery" || q.Id.StartsWith("pressure", StringComparison.Ordinal);   // energy / kPa
                double kMax = wide ? 1e9 : 1e3, kMin = wide ? 1e-6 : 1e-3;
                if (!double.IsFinite(k) || Math.Abs(k) < kMin || Math.Abs(k) > kMax) continue;
                var s = slot with { Scale = k };
                if (Fits(q, s, v0, t0, t0) && Fits(q, s, v1, t1, t1)) found.Add(new Candidate { Slot = s });
            }
            if (found.Count > 256) return [];                         // coincidence-heavy: not a usable signal
        }
        return found;
    }

    private void Save()
    {
        try
        {
            var list = new JsonObject();
            foreach (var q in CarQuantity.All)
                if (_progress[q.Id].Learned is { } slots)
                    list[q.Id] = new JsonArray(slots.Select(s => JsonNode.Parse(JsonSerializer.Serialize(s))).ToArray());
            var rejected = new JsonObject();
            foreach (var (id, set) in _rejected)
                if (set.Count > 0)
                    rejected[id] = new JsonArray(set.Select(k => JsonNode.Parse(JsonSerializer.Serialize(
                        new CarSlot(k.Item1, k.Item2, k.Item3, k.Item4, 1, 0)))).ToArray());
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            var root = new JsonObject { ["vehicle"] = Vehicle, ["quantities"] = list };
            if (rejected.Count > 0) root["rejected"] = rejected;
            // write next to it and swap: a crash or full disk while writing never leaves a half file
            var temp = _path + ".tmp";
            File.WriteAllText(temp, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temp, _path, overwrite: true);
        }
        catch (Exception) { /* learning continues in memory */ }
    }
}

/// <summary>The car state saved with a checkpoint.</summary>
public sealed class CarStateSnapshot
{
    internal sealed record Value(CarQuantity Quantity, double Telemetry, List<(CarSlot Slot, byte[] Bytes)> Slots);
    internal sealed record TyreThermal(int Wheel, ulong Tyre, ulong Table, ulong[] Nodes, byte[][] NodeBytes, byte[] Bulk, byte[][] Channels, double Surface, double Carcass)
    {
        /// <summary>Per tread node the rubber left (node+0x30, null = not usable). LMU recomputes the reported tyre wear
        /// from these every update (Steam 25661166 EE4F60: wear = 1 - sum((row+0x68 - node+0x30) * row+0x70)), so writing
        /// the reported wear alone does not hold.</summary>
        public byte[][]? NodeWear { get; init; }

        /// <summary>Active Reset patch 29 (v0.12.2): the tyre's gas state (tyre+0xFB0 gas temperature K, +0xFB8 absolute
        /// pressure Pa, +0xFC0 its running temperature), null = not found. The pit test showed it: after the pits LMU sets
        /// it to the garage values and the pressure (computed from it) stayed about 4 kPa low after a restore while every
        /// other tyre temperature came back. Sector's exact restore writes the same three fields.</summary>
        public byte[]? Gas { get; init; }

        /// <summary>v0.12.11: the wheel's rim temperature (K) at Sector's wheel block + 0x3F0 (physics + 0xA08 + w * 0x6B0),
        /// null = not a plausible temperature. The 0.12.10 scan: after the pits it stays ~315 K (it cooled in the pits) while
        /// the restored tyre gas (~350 K) loses its heat into it - the pressure drop.</summary>
        public byte[]? Rim { get; init; }
    }

    internal List<Value> Values { get; } = [];
    internal List<TyreThermal> Tyres { get; } = [];
    /// <summary>Brake thermal state per wheel: physics offsets and bytes of the whole brake block (see CaptureBrakes).</summary>
    internal List<(int Wheel, int Offset, byte[] Bytes)> Brakes { get; } = [];
    internal Dictionary<string, ulong> TyreOffsets { get; init; } = new();
    internal ulong[] TyreChannels { get; set; } = [];
    public CarTelemetry Telemetry { get; init; } = null!;
    /// <summary>The car's physics object at the save: another one at the restore = LMU rebuilt the car (garage).</summary>
    public ulong Physics { get; init; }
    public List<string> Skipped { get; } = [];
    public IEnumerable<string> Included => Values.Select(v => v.Quantity.Label)
        .Concat(Tyres.Count == 4 ? new[] { "tyre temperatures" } : Array.Empty<string>());

    // ---- Active Reset patch 21 (v0.10.1): kept on disk with a saved checkpoint, for a later LMU session --------------
    // Only the values (places relative to the car's structures and their bytes) are kept, never an address: in another
    // LMU process the tyre models are found again like after the garage (CarStateRestore with newTyres), and every
    // place is proven against that session's telemetry before anything is written. Only for the same LMU build and car.

    /// <summary>The car state as JSON, for the LMU build with this executable hash.</summary>
    public string ToJson(string executableSha256)
    {
        static string B(byte[] b) => Convert.ToBase64String(b);
        var root = new JsonObject
        {
            ["format"] = 1, ["exe_sha256"] = executableSha256, ["vehicle"] = Telemetry.VehicleName,
            ["values"] = new JsonArray(Values.Select(v => (JsonNode)new JsonObject
            {
                ["id"] = v.Quantity.Id, ["telemetry"] = v.Telemetry,
                ["slots"] = new JsonArray(v.Slots.Select(x => (JsonNode)new JsonObject
                {
                    ["slot"] = JsonNode.Parse(JsonSerializer.Serialize(x.Slot)), ["bytes"] = B(x.Bytes),
                }).ToArray()),
            }).ToArray()),
            ["tyres"] = new JsonArray(Tyres.Select(t => (JsonNode)new JsonObject
            {
                ["wheel"] = t.Wheel, ["nodes"] = new JsonArray(t.NodeBytes.Select(n => (JsonNode)B(n)).ToArray()),
                ["wear"] = t.NodeWear == null ? null : new JsonArray(t.NodeWear.Select(n => (JsonNode)B(n)).ToArray()),
                ["gas"] = t.Gas == null ? null : B(t.Gas),
                ["rim"] = t.Rim == null ? null : B(t.Rim),
                ["bulk"] = B(t.Bulk), ["channels"] = new JsonArray(t.Channels.Select(c => (JsonNode)B(c)).ToArray()),
                ["surface"] = t.Surface, ["carcass"] = t.Carcass,
            }).ToArray()),
            ["brakes"] = new JsonArray(Brakes.Select(b => (JsonNode)new JsonObject
            {
                ["wheel"] = b.Wheel, ["offset"] = b.Offset, ["bytes"] = B(b.Bytes),
            }).ToArray()),
            ["tyre_offsets"] = new JsonObject(TyreOffsets.Select(kv => KeyValuePair.Create(kv.Key, (JsonNode?)kv.Value.ToString()))),
            ["tyre_channels"] = new JsonArray(TyreChannels.Select(c => (JsonNode)c.ToString()).ToArray()),
        };
        return root.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }

    /// <summary>A car state kept with a saved checkpoint, or null (with the reason) when it can't be used here: another
    /// LMU build, another car or a damaged file.</summary>
    public static CarStateSnapshot? FromJson(string json, string executableSha256, string vehicle, out string? why)
    {
        why = null;
        try
        {
            if (JsonNode.Parse(json) is not JsonObject root || root["format"]?.GetValue<int>() != 1) { why = "unknown file format"; return null; }
            if (!string.Equals(root["exe_sha256"]?.GetValue<string>(), executableSha256, StringComparison.OrdinalIgnoreCase))
            { why = "saved on another LMU version"; return null; }
            if (root["vehicle"]?.GetValue<string>() != vehicle) { why = "saved with another car"; return null; }
            static byte[] B(JsonNode? n) => Convert.FromBase64String(n!.GetValue<string>());
            var snapshot = new CarStateSnapshot
            {
                // only the car's name is used from the telemetry of the save (the car was undamaged: saves require it)
                Telemetry = new CarTelemetry(0, vehicle, 0, 0, 0, 0, 0, 0, 0, new double[4], new double[4], new double[4], new double[4],
                    Array.Empty<byte>(), false, new bool[4], new bool[4]),
                TyreOffsets = root["tyre_offsets"]!.AsObject().ToDictionary(kv => kv.Key, kv => ulong.Parse(kv.Value!.GetValue<string>())),
            };
            snapshot.TyreChannels = root["tyre_channels"]!.AsArray().Select(c => ulong.Parse(c!.GetValue<string>())).ToArray();
            foreach (var v in root["values"]!.AsArray())
            {
                var q = CarQuantity.All.FirstOrDefault(x => x.Id == v!["id"]!.GetValue<string>());
                if (q == null) continue;
                var slots = v!["slots"]!.AsArray().Select(x => (JsonSerializer.Deserialize<CarSlot>(x!["slot"]!.ToJsonString())!, B(x["bytes"]))).ToList();
                if (slots.Any(x => x.Item2.Length != x.Item1.Width)) continue;
                snapshot.Values.Add(new(q, v["telemetry"]!.GetValue<double>(), slots));
            }
            foreach (var t in root["tyres"]!.AsArray())
            {
                var nodes = t!["nodes"]!.AsArray().Select(B).ToArray();
                snapshot.Tyres.Add(new(t["wheel"]!.GetValue<int>(), 0, 0, new ulong[nodes.Length], nodes, B(t["bulk"]),
                    t["channels"]!.AsArray().Select(B).ToArray(), t["surface"]!.GetValue<double>(), t["carcass"]!.GetValue<double>())
                { NodeWear = t["wear"] is JsonArray w ? w.Select(B).ToArray() : null, Gas = t["gas"] is JsonNode g ? B(g) : null,
                  Rim = t["rim"] is JsonNode rm ? B(rm) : null });
            }
            if (snapshot.Tyres.Count != 4 || snapshot.TyreChannels.Length == 0) snapshot.Tyres.Clear();
            foreach (var b in root["brakes"]!.AsArray())
                snapshot.Brakes.Add((b!["wheel"]!.GetValue<int>(), b["offset"]!.GetValue<int>(), B(b["bytes"])));
            if (snapshot.Brakes.Count != 8) snapshot.Brakes.Clear();
            return snapshot;
        }
        catch (Exception e) when (e is JsonException or FormatException or InvalidOperationException or NullReferenceException or KeyNotFoundException)
        {
            why = "the car state file is damaged";
            return null;
        }
    }
}

/// <summary>Read-only access for learning and saving (one per LMU process).</summary>
public sealed partial class CarStateService : IDisposable
{
    private readonly GameSession _session;
    private readonly SharedMemoryReader _telemetry;
    private readonly string _directory, _offsetDirectory;
    private readonly object _lock = new();
    private CarStateLearner? _learner;

    private readonly string? _seedFile;

    /// <param name="seedFile">Car-state places known for this exact LMU build (LMU Active Reset's car-seeds.json), or null.</param>
    public CarStateService(string offsetDirectory, string directory, string? seedFile = null)
    {
        _seedFile = seedFile;
        _offsetDirectory = offsetDirectory;
        _directory = directory;
        _session = GameSession.Attach(offsetDirectory, forWriting: false);
        try { _telemetry = new SharedMemoryReader(SharedMemoryOffsets.Load(Path.Combine(offsetDirectory, "shared-memory.json"))); }
        catch { _session.Dispose(); throw; }
    }

    public int ProcessId => _session.Process.Id;
    public string ExecutableSha256 => _session.ExecutableSha256;
    /// <summary>v0.13.1: where the tyre gas and rims are on this LMU build is known (Sector's build or its build pack).</summary>
    public bool TyreGasKnown => GasLayout.For(_seedFile, _session.ExecutableSha256) != null;
    public CarStateLearner? Learner { get { lock (_lock) return _learner; } }

    private (ulong Vehicle, ulong Physics) Car()
    {
        var layout = _session.RequireMotion();
        var slot = new LiveStateReader(_session).ResolveSlotIndex();
        var vehicle = _session.Offsets.Containers.ContainerAddress(_session.ModuleBase, slot) + _session.Offsets.Containers.VehicleDelta;
        var physics = _session.Memory.ReadUInt64(vehicle + layout.VehiclePhysics);
        if (physics == 0) throw new GateException("The car's physics are not loaded.");
        return (vehicle, physics);
    }

    /// <summary>Active Reset v0.20.4: a raw read-only copy of the player car's physics object (for the setup check).</summary>
    public (ulong Physics, byte[] Data)? ReadPhysicsBlock(int length)
    {
        lock (_lock)
        {
            try
            {
                var (_, physics) = Car();
                return (physics, _session.Memory.ReadBytes(physics, length));
            }
            catch (Exception e) when (e is not OutOfMemoryException) { return null; }
        }
    }

    private CarStateLearner LearnerFor(string vehicle)
    {
        if (_learner == null || _learner.Vehicle != vehicle)
            _learner = new CarStateLearner(_directory, _session.ExecutableSha256, vehicle, _seedFile) { WheelStride = (long)_session.RequireMotion().WheelStride };
        return _learner;
    }

    /// <summary>One read-only learning step (call about once a second while the player drives on track).</summary>
    public void Learn()
    {
        lock (_lock)
        {
            var before = _telemetry.ReadCar();
            if (before == null || string.IsNullOrEmpty(before.VehicleName)) return;
            if (new LiveStateReader(_session).ReadControlOwner(new LiveStateReader(_session).ResolveSlotIndex()) != 0) return;
            var (vehicle, physics) = Car();
            var memory = CarMemory.Read(_session.Memory, vehicle, physics);
            var after = _telemetry.ReadCar();
            if (after == null || after.VehicleName != before.VehicleName) return;
            var learner = LearnerFor(before.VehicleName);
            learner.Step(memory, before, after);
            try { ProbeBattery(learner, memory, after, physics); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* diagnostics only */ }
            try { ProbeLaps(learner, memory, after); }
            catch (Exception e) when (e is not OutOfMemoryException) { ProbeWrite($"{DateTime.Now:HH:mm:ss} lap probe: {e.Message}\n"); }
        }
    }

    // ---- Active Reset patch 23 (v0.10.1): battery probe ----------------------------------------------------------------
    // Right after the garage LMU's battery sometimes does not follow the learned places for a minute or so (the restore
    // then misses the battery). While that is the case, this writes what it sees to battery-probe.log (in the Copy log):
    // both battery values LMU reports, what every learned place holds, and the places that follow LMU's values now.
    private DateTime? _probeStart;
    private DateTime _probeLast;
    private readonly List<(CarMemory Memory, double Fraction, double Soc)> _probeSamples = new();
    private bool _probeSearched, _socAgrees;

    public string ProbeFile => Path.Combine(_directory, "battery-probe.log");

    private static readonly CarQuantity SocQuantity = new("soc", "battery state of charge", CarQuantityKind.Proportional, 0.01, 0.005, 0.04,
        t => t.StateOfCharge > 1.5 ? t.StateOfCharge / 100 : t.StateOfCharge);

    private void ProbeBattery(CarStateLearner learner, CarMemory memory, CarTelemetry now, ulong physics)
    {
        if (learner.Learned("battery") is not { } slots || slots.Count == 0) return;
        double fraction = now.BatteryFraction, soc = SocQuantity.Read(now);
        var implied = slots.Select(sl => memory.TryValue(sl, out var v) ? (v - sl.Bias) / sl.Scale : double.NaN).ToList();
        // the two battery values LMU reports only count once they have been seen agreeing (some cars may differ always)
        if (Math.Abs(fraction - soc) <= 0.005) _socAgrees = true;
        bool apart = implied.Any(f => double.IsNaN(f) || Math.Abs(f - fraction) > 0.01) || (_socAgrees && Math.Abs(fraction - soc) > 0.01);
        var nowUtc = DateTime.UtcNow;
        if (_probeStart == null)
        {
            if (!apart) return;
            _probeStart = nowUtc;
            _probeSamples.Clear();
            _probeSearched = false;
            Directory.CreateDirectory(_directory);
            if (File.Exists(ProbeFile) && new FileInfo(ProbeFile).Length > 200_000) File.Delete(ProbeFile);
            File.AppendAllText(ProbeFile, $"=== {DateTime.Now:yyyy-MM-dd HH:mm:ss} {now.VehicleName}: the battery does not follow the learned places " +
                $"(physics 0x{physics:X})\n    places: {string.Join(", ", slots.Select(x => x.Describe()))}\n" +
                "    s   fraction  soc   | learned places (as fraction)\n");
        }
        if ((nowUtc - _probeLast).TotalSeconds < 0.9) return;
        _probeLast = nowUtc;
        double secs = (nowUtc - _probeStart.Value).TotalSeconds;
        File.AppendAllText(ProbeFile, $"  {secs,4:0} {fraction,8:0.0000} {soc,7:0.0000} | " +
            string.Join(" ", implied.Select(f => double.IsNaN(f) ? "  -   " : f.ToString("0.0000"))) + "\n");
        // three samples at three charge levels: where do LMU's two battery values live right now?
        if (!_probeSearched && apart && (_probeSamples.Count == 0 || _probeSamples.All(x => Math.Abs(x.Soc - soc) >= 0.01 && Math.Abs(x.Fraction - fraction) >= 0.01)))
        {
            _probeSamples.Add((memory, fraction, soc));
            if (_probeSamples.Count == 3)
            {
                _probeSearched = true;
                var (a, b, c) = (_probeSamples[0], _probeSamples[1], _probeSamples[2]);
                var forSoc = CarStateLearner.SearchLine(SocQuantity, a.Memory, b.Memory, c.Memory, a.Soc, b.Soc, c.Soc);
                var battery = CarQuantity.All.First(q => q.Id == "battery");
                var forFraction = CarStateLearner.SearchLine(battery, a.Memory, b.Memory, c.Memory, a.Fraction, b.Fraction, c.Fraction);
                File.AppendAllText(ProbeFile,
                    $"    follows the state of charge now ({forSoc.Count}): {string.Join(", ", forSoc.Take(24).Select(x => x.Describe()))}\n" +
                    $"    follows the battery fraction now ({forFraction.Count}): {string.Join(", ", forFraction.Take(24).Select(x => x.Describe()))}\n");
                _probeSamples.Clear();
            }
        }
        if (!apart || secs > 180)
        {
            File.AppendAllText(ProbeFile, $"    {(apart ? "probe stopped after 180 s" : $"follows the learned places again after {secs:0} s")}\n");
            _probeStart = null;
            _probeSamples.Clear();
        }
    }

    /// <summary>Car state for a checkpoint: every learned value proven against the telemetry right now, and the tyre
    /// model's thermal state. Values that do not prove are left out (and learned again).</summary>
    public CarStateSnapshot Capture()
    {
        lock (_lock)
        {
            var t = _telemetry.ReadCar() ?? throw new GateException("No player telemetry.");
            var (vehicle, physics) = Car();
            var learner = LearnerFor(t.VehicleName);
            var memory = CarMemory.Read(_session.Memory, vehicle, physics);
            var after = _telemetry.ReadCar() ?? t;
            var snapshot = new CarStateSnapshot { Telemetry = t, Physics = physics };
            foreach (var q in CarQuantity.All)
            {
                if (learner.Learned(q.Id) is not { } slots) { snapshot.Skipped.Add(q.Label + " (not learned yet)"); continue; }
                // Active Reset patch 31 (v0.15.2): brake temperatures learned before at LMU's display copies only: learn again
                // Active Reset patch 33 (v0.15.8): the virtual energy too
                if ((q.Id.StartsWith("brake", StringComparison.Ordinal) || q.Id == "energy") && !slots.Any(s => s.Region == 1))
                {
                    learner.Forget(q.Id);
                    snapshot.Skipped.Add(q.Label + " (only LMU's display copies were known, learning again)");
                    continue;
                }
                double lo = Math.Min(q.Read(t), q.Read(after)), hi = Math.Max(q.Read(t), q.Read(after));
                List<(CarSlot, byte[])>? values = new();
                bool hasPhysics = slots.Any(x => x.Region == 1);
                foreach (var s in slots)
                {
                    if (!memory.TryValue(s, out var v) || !CarStateLearner.FitsLearned(q, s, v, lo, hi))
                    {
                        if (hasPhysics && s.Region == 0) continue;      // v0.10.1: a copy in the vehicle may lag; the physics may not
                        values = null;
                        break;
                    }
                    values.Add((s, Bytes(memory, s)));
                }
                if (values is { Count: 0 }) values = null;
                if (values == null)
                {
                    LogMiss(q, slots, memory, lo, hi, t.VehicleName);
                    if (q.Id == "energy" && learner.TryRescale(q, memory, lo, hi, out var factor) is { } rescaled)
                    {
                        File.AppendAllText(CarLogFile, $"    same places, new scale x{factor:0.00000} (energy allowance changed) - kept: " +
                            string.Join(", ", rescaled.Select(x => x.Describe())) + "\n");
                        learner.Matched(q.Id);
                        snapshot.Values.Add(new(q, (lo + hi) / 2, rescaled.Select(s => (s, Bytes(memory, s))).ToList()));
                        continue;
                    }
                    // Active Reset patch 30 (v0.15.1): every place far from LMU's value is not timing: learn it again now
                    if (FarOff(q, slots, memory, lo, hi) || learner.Missed(q.Id)) { learner.Forget(q.Id); snapshot.Skipped.Add(q.Label + " (no longer matched, learning again)"); }
                    else snapshot.Skipped.Add(q.Label + " (did not match LMU's value at this moment - saved again next time)");
                    continue;
                }
                learner.Matched(q.Id);
                snapshot.Values.Add(new(q, (lo + hi) / 2, values));
            }
            try { CaptureBrakes(snapshot, learner, physics); }
            catch (Exception e) when (e is not OperationCanceledException) { snapshot.Brakes.Clear(); }
            try { CaptureTyres(snapshot, physics, after); }
            catch (Exception e) when (e is not OperationCanceledException)
            { snapshot.Tyres.Clear(); snapshot.Skipped.Add("tyre temperatures (" + e.Message + ")"); }
            return snapshot;
        }
    }

    /// <summary>Active Reset patch 30 (v0.15.1): every readable learned place holds a value more than 10 minimum changes away
    /// from LMU's (e.g. 20 l of fuel while LMU reports 4.4 l) - not a few milliseconds of timing.</summary>
    private static bool FarOff(CarQuantity q, IReadOnlyList<CarSlot> slots, CarMemory memory, double lo, double hi)
    {
        if (q.Kind == CarQuantityKind.Flag) return false;
        int read = 0;
        foreach (var s in slots)
        {
            if (!memory.TryValue(s, out var v) || s.Scale == 0) continue;
            double value = (v - s.Bias) / s.Scale;
            if (value >= lo - 10 * q.MinChange && value <= hi + 10 * q.MinChange) return false;
            read++;
        }
        return read > 0;
    }

    /// <summary>Car state notes for the Copy log: a learned value that did not match LMU's telemetry at a save, with what
    /// every learned place held (as the value it stands for).</summary>
    public string CarLogFile => Path.Combine(_directory, "car-state.log");

    private void LogMiss(CarQuantity q, IReadOnlyList<CarSlot> slots, CarMemory memory, double lo, double hi, string vehicle)
    {
        try
        {
            Directory.CreateDirectory(_directory);
            if (File.Exists(CarLogFile) && new FileInfo(CarLogFile).Length > 200_000) File.Delete(CarLogFile);
            var held = slots.Select(s => memory.TryValue(s, out var v) ? $"{s.Describe()} = {(v - s.Bias) / s.Scale:0.00000}" : $"{s.Describe()} = unreadable");
            File.AppendAllText(CarLogFile, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {vehicle}: {q.Label} did not match at the save - " +
                $"LMU reports {lo:0.00000}..{hi:0.00000}\n    {string.Join("\n    ", held)}\n");
        }
        catch (Exception) { /* diagnostics only */ }
    }

    private static byte[] Bytes(CarMemory memory, CarSlot s)
    {
        var data = s.Pointer < 0 ? memory.Data[s.Region] : memory.Objects[(s.Region, s.Pointer)].Data;
        return data.AsSpan(s.Offset, s.Width).ToArray();
    }

    // Active Reset patch 10 (v0.9.9): the brake temperature LMU reports is one value of a small thermal model in the wheel
    // record (Sector's brake state: the 5 doubles from 0x10 before it and the double 0x48 after it, in Steam 25661166
    // wheel+0x5D8..0x600 and +0x630). Writing only the reported value lets the rest of the model pull it back within
    // seconds, so the whole block is saved and restored. Used only when all four brake temperatures were learned in the
    // physics wheel records at the engine's wheel stride.
    private const int BrakeBlockBefore = 0x10, BrakeBlockLength = 40, BrakeExtraAfter = 0x48;

    private void CaptureBrakes(CarStateSnapshot snapshot, CarStateLearner learner, ulong physics)
    {
        var stride = (long)_session.RequireMotion().WheelStride;
        var at = new int[4];
        for (var w = 0; w < 4; w++)
        {
            var slot = learner.Learned("brake" + w)?.FirstOrDefault(sl => sl.Region == 1 && sl.Pointer < 0 && sl.Width == 8 &&
                                                                             Math.Abs(sl.Scale - 1) < 1e-3 && sl.Bias == 0);
            if (slot == null) return;
            at[w] = slot.Offset;
        }
        for (var w = 1; w < 4; w++) if (at[w] - at[0] != w * stride) return;
        var m = _session.Memory;
        foreach (var w in Enumerable.Range(0, 4))
        {
            var block = m.ReadBytes(physics + (ulong)(at[w] - BrakeBlockBefore), BrakeBlockLength);
            var extra = m.ReadBytes(physics + (ulong)(at[w] + BrakeExtraAfter), 8);
            if (!BrakeBlockValid(block, extra)) { snapshot.Brakes.Clear(); return; }
            snapshot.Brakes.Add((w, at[w] - BrakeBlockBefore, block));
            snapshot.Brakes.Add((w, at[w] + BrakeExtraAfter, extra));
        }
    }

    /// <summary>Sector's own check of the brake state: finite values, the first two not negative.</summary>
    internal static bool BrakeBlockValid(byte[] block, byte[] extra)
    {
        for (var i = 0; i < 5; i++) if (!double.IsFinite(BitConverter.ToDouble(block, i * 8))) return false;
        return BitConverter.ToDouble(block, 0) >= 0 && BitConverter.ToDouble(block, 8) >= 0 && double.IsFinite(BitConverter.ToDouble(extra, 0));
    }

    // Active Reset patch 10 (v0.9.9): tread node + 0x30 = rubber left on that node. A plain positive
    // value; anything else and tyre wear is left to the reported-value copies.
    internal const int NodeWearOffset = 0x30;

    // Active Reset patch 29 (v0.12.2): the tyre's gas state (see TyreThermal.Gas). Sector's offsets on its LMU build
    // (vehicle_restore_plan.c: tire+0xFB0 / 0xFB8 / 0xFC0; tyre = physics+0x618+wheel*0x6B0 -> +0x3E8). Used only when that
    // path leads to the very tyre model the engine found itself and the values are physical.
    // v0.13.1: these places (and the rim, v0.12.11) are known per LMU build: Sector's own build, or the "tyre" block of a
    // build pack's car-seeds.json (layout_tool.py seeds moves them with the layout). On any other build both are skipped -
    // the rim has no proof of its own, so a guessed place is never written.
    internal sealed record GasLayout(ulong Base, ulong Stride, ulong Pointer, ulong Gas, ulong Rim)
    {
        public static readonly GasLayout Sector = new(0x618, 0x6B0, 0x3E8, 0xFB0, 0x3F0);
        private static readonly string[] Keys = ["gasWheelBase", "gasWheelStride", "gasTyrePointer", "gasOffset", "rimOffset"];

        public ulong Wheel(ulong physics, int wheel) => physics + Base + (ulong)wheel * Stride;
        public ulong RimAddress(ulong physics, int wheel) => Wheel(physics, wheel) + Rim;

        /// <summary>The places for this exact exe: car-seeds.json's "tyre" block, else Sector's build, else null.</summary>
        public static GasLayout? For(string? seedFile, string hash)
        {
            // v0.19.15: car-seeds.json is parsed again only when it (or the exe) changed - the app's state, polled twice a
            // second, asks for this
            (DateTime, long)? stamp = null;
            try
            {
                if (!string.IsNullOrEmpty(seedFile))
                {
                    var file = new FileInfo(seedFile);
                    if (file.Exists) stamp = (file.LastWriteTimeUtc, file.Length);
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                return Find(seedFile, hash);                                  // not cached: its state is unknown
            }
            lock (CacheLock)
                if (_cached is { } c && c.Seed == seedFile && c.Hash == hash && c.Stamp == stamp) return c.Layout;
            var layout = Find(seedFile, hash);
            lock (CacheLock) _cached = (seedFile, hash, stamp, layout);
            return layout;
        }

        private static readonly object CacheLock = new();
        private static (string? Seed, string Hash, (DateTime, long)? Stamp, GasLayout? Layout)? _cached;

        private static GasLayout? Find(string? seedFile, string hash)
        {
            try
            {
                if (!string.IsNullOrEmpty(seedFile) && File.Exists(seedFile) && JsonNode.Parse(File.ReadAllText(seedFile)) is JsonObject root &&
                    string.Equals(root["exe_sha256"]?.GetValue<string>(), hash, StringComparison.OrdinalIgnoreCase) && root["tyre"] is JsonObject t)
                {
                    ulong H(string k) => Convert.ToUInt64(t[k]!.GetValue<string>()[2..], 16);
                    return new(H("wheel_base"), H("wheel_stride"), H("tyre_pointer"), H("gas"), H("rim"));
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or FormatException or NullReferenceException or InvalidOperationException) { }
            return string.Equals(hash, PhysicsPause.SupportedBuild, StringComparison.OrdinalIgnoreCase) ? Sector : null;
        }

        public void Store(Dictionary<string, ulong> o) { o[Keys[0]] = Base; o[Keys[1]] = Stride; o[Keys[2]] = Pointer; o[Keys[3]] = Gas; o[Keys[4]] = Rim; }

        /// <summary>The places stored with a checkpoint; a checkpoint saved before v0.13.1 only ever took them on Sector's build.</summary>
        public static GasLayout? From(Dictionary<string, ulong> o, string hash) =>
            Keys.All(o.ContainsKey) ? new(o[Keys[0]], o[Keys[1]], o[Keys[2]], o[Keys[3]], o[Keys[4]])
            : string.Equals(hash, PhysicsPause.SupportedBuild, StringComparison.OrdinalIgnoreCase) ? Sector : null;
    }

    /// <summary>A plausible rim temperature (K).</summary>
    internal static bool RimValid(byte[]? b) => b is { Length: 8 } && BitConverter.ToDouble(b, 0) is > 230 and < 700;

    private static byte[]? TryRead(ProcessMemory m, ulong address, int length)
    {
        try { return m.ReadBytes(address, length); } catch (MemoryAccessException) { return null; }
    }

    internal static bool GasValid(byte[] b)
    {
        if (b.Length != 24) return false;
        double t = BitConverter.ToDouble(b, 0), p = BitConverter.ToDouble(b, 8), run = BitConverter.ToDouble(b, 16);
        return t is > 200 and < 600 && p is > 50_000 and < 1_000_000 && run is > 200 and < 600;
    }

    /// <summary>The tyre's gas state, or null when Sector's path does not lead to this tyre model (another LMU build).</summary>
    internal static byte[]? ReadGas(ProcessMemory m, ulong physics, int wheel, ulong tyre, GasLayout l)
    {
        try
        {
            if (m.ReadUInt64(l.Wheel(physics, wheel) + l.Pointer) != tyre) return null;
            var gas = m.ReadBytes(tyre + l.Gas, 24);
            return GasValid(gas) ? gas : null;
        }
        catch (Exception e) when (e is MemoryAccessException or GateException) { return null; }
    }
    internal static bool NodeWearValid(byte[] bytes)
    {
        var v = BitConverter.ToDouble(bytes, 0);
        return double.IsFinite(v) && v >= 0 && v < 10;     // 0 = a node without rubber left (some nodes are, on some tyres)
    }

    private void CaptureTyres(CarStateSnapshot snapshot, ulong physics, CarTelemetry t)
    {
        var profile = AutomaticTyreOffsets.Load(_session, _offsetDirectory);
        var reset = profile["reset"]!.AsObject();
        ulong H(JsonNode? n) => Convert.ToUInt64(n!.GetValue<string>()[2..], 16);
        var offsets = new[] { "wheelStride", "tyrePointerOffset", "thermalNodesCountOffset", "thermalNodesTableOffset", "tyreBulkTemperatureOffset" }
            .ToDictionary(n => n, n => H(reset[n]));
        var channels = reset["temperatureOffsets"]!.AsArray().Select(H).ToArray();
        foreach (var (k, v) in offsets) snapshot.TyreOffsets[k] = v;
        var gasLayout = GasLayout.For(_seedFile, _session.ExecutableSha256);
        if (gasLayout != null) gasLayout.Store(snapshot.TyreOffsets);
        else snapshot.Skipped.Add("tyre gas and rims (not known for this LMU build yet)");
        snapshot.TyreChannels = channels;
        var m = _session.Memory;
        for (var i = 0; i < 4; i++)
        {
            var wheel = physics + (ulong)i * offsets["wheelStride"];
            // the engine's own proof before any thermal write: the cached channels agree with the telemetry
            var surface = BitConverter.ToDouble(m.ReadBytes(wheel + channels[5], 8)) - 273.15;
            var carcass = BitConverter.ToDouble(m.ReadBytes(wheel + channels[0], 8)) - 273.15;
            if (Math.Abs(surface - t.SurfaceCelsius[i]) > 2 || Math.Abs(carcass - t.CarcassCelsius[i]) > 2)
                throw new GateException("the tyre temperature layout disagrees with the telemetry");
            var tyre = m.ReadUInt64(wheel + offsets["tyrePointerOffset"]);
            if (tyre == 0) throw new GateException("a tyre model is missing");
            var count = m.ReadInt32(tyre + offsets["thermalNodesCountOffset"]);
            if (count is <= 0 or > 4096) throw new GateException("invalid tyre thermal node count");
            var table = m.ReadUInt64(tyre + offsets["thermalNodesTableOffset"]);
            if (table == 0) throw new GateException("the tyre thermal node table is missing");
            var raw = m.ReadBytes(table, count * 8);
            var nodes = Enumerable.Range(0, count).Select(n => BitConverter.ToUInt64(raw, n * 8)).ToArray();
            var wear = nodes.Select(n => m.ReadBytes(n + NodeWearOffset, 8)).ToArray();
            var gas = gasLayout != null ? ReadGas(m, physics, i, tyre, gasLayout) : null;
            snapshot.Tyres.Add(new(i, tyre, table, nodes, nodes.Select(n => m.ReadBytes(n, 40)).ToArray(),
                m.ReadBytes(tyre + offsets["tyreBulkTemperatureOffset"], 8),
                channels.Select(c => m.ReadBytes(wheel + c, 8)).ToArray(), t.SurfaceCelsius[i], t.CarcassCelsius[i])
            { NodeWear = wear.All(NodeWearValid) ? wear : null, Gas = gas,
              // the rim only where the gas path proved this layout on this wheel
              Rim = gas != null && TryRead(m, gasLayout!.RimAddress(physics, i), 8) is { } rim && RimValid(rim) ? rim : null });
            if (snapshot.Tyres[^1].Gas == null && gasLayout != null)
                try
                {
                    // diagnostics (v0.12.3): why the tyre gas was not taken
                    ulong path = m.ReadUInt64(gasLayout.Wheel(physics, i) + gasLayout.Pointer);
                    var gasNow = path == tyre ? m.ReadBytes(tyre + gasLayout.Gas, 24) : null;
                    File.AppendAllText(CarLogFile, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} tyre gas not taken ({new[] { "FL", "FR", "RL", "RR" }[i]}): " +
                        (path != tyre ? $"Sector's path leads to 0x{path:X}, the tyre model is 0x{tyre:X} (wheel stride 0x{offsets["wheelStride"]:X}, tyre pointer 0x{offsets["tyrePointerOffset"]:X})"
                                      : $"values {BitConverter.ToDouble(gasNow!, 0):G6} / {BitConverter.ToDouble(gasNow!, 8):G6} / {BitConverter.ToDouble(gasNow!, 16):G6}") + "\n");
                }
                catch (Exception e) when (e is MemoryAccessException or IOException or UnauthorizedAccessException) { }
            if (!wear.All(NodeWearValid)) snapshot.Skipped.Add(new[] { "FL", "FR", "RL", "RR" }[i] + " tyre tread wear (unexpected node values)");
        }
    }

    public CarTelemetry? ReadTelemetry() { lock (_lock) return _telemetry.ReadCar(); }

    public void Dispose()
    {
        _telemetry.Dispose();
        _session.Dispose();
    }
}

/// <summary>Writes a snapshot back inside the direct reset's physics pause. Each value is proven again before it is
/// written; anything that does not prove is skipped (the position reset goes ahead). Never throws from Apply.</summary>
public sealed class CarStateRestore : IDirectResetExtension
{
    private readonly GameSession _game;
    private readonly CarStateSnapshot _snapshot;
    private readonly SharedMemoryReader _telemetry;
    private readonly List<(string Label, List<(ulong Address, byte[] Bytes, bool Thermal)> Writes)> _plan = [];
    public List<string> Restored { get; } = [];
    public List<string> Skipped { get; } = [];
    /// <summary>Restored values the telemetry proved: they had clearly changed since the save and came back.</summary>
    public List<string> Confirmed { get; } = [];
    private CarTelemetry? _before;
    private readonly bool _newTyres;

    /// <summary>Known after Prepare: LMU rebuilt the car since the save (garage, setup change).</summary>
    public bool CarRebuilt { get; private set; }

    // Active Reset patch 19 (v0.10.1): what is needed to put a value back after the restore (see Guard)
    private sealed record GuardWrite(CarSlot Slot, ulong Address, byte[] Bytes, ulong PointerAt, ulong PointerValue);
    private readonly List<(CarQuantity Q, double Saved, List<GuardWrite> Writes)> _guarded = [];
    private int _slot = -1;
    private ulong _vehicle, _physics, _vehiclePhysics;

    /// <param name="newTyres">The car was rebuilt since the save (garage, setup change, pit stop): the tyre models are new
    /// objects. Their thermal state is then written into the new tyre models when they have the same node layout.</param>
    public CarStateRestore(GameSession game, CarStateSnapshot snapshot, SharedMemoryReader telemetry, bool newTyres = false)
    { _game = game; _snapshot = snapshot; _telemetry = telemetry; _newTyres = newTyres; Skipped.AddRange(snapshot.Skipped); }

    // Active Reset patch 47 (v0.23.0): values whose place did not hold LMU's value at this moment. LMU's telemetry can be a step
    // behind the physics when the pause starts, so the restore may prepare once more on a fresh frame (nothing is written yet).
    // A value that fails in all three tries fails for another reason: it is not asked for again (per car, while the app runs)
    // until a restore finds it again.
    private readonly HashSet<string> _unproven = [];
    private readonly Dictionary<string, int> _misses = [];
    private static readonly HashSet<string> Hopeless = [];
    public bool WantsAnotherFrame { get; private set; }

    public void Prepare()
    {
        // every try starts clean: nothing of an earlier try may reach the writes
        _unproven.Clear(); _plan.Clear(); _guarded.Clear(); _gas.Clear(); _rim.Clear();
        _gasIssue = null; CarRebuilt = false; _before = null; _slot = -1;
        Skipped.Clear(); Skipped.AddRange(_snapshot.Skipped);
        try { PrepareCore(); }
        catch (Exception e) when (e is not OperationCanceledException)
        { _plan.Clear(); Skipped.Add("car state (" + e.Message + ")"); }
        lock (Hopeless)
        {
            string Key(string id) => _snapshot.Telemetry.VehicleName + "|" + id;
            foreach (var (label, _) in _plan)
                if (_snapshot.Values.FirstOrDefault(v => v.Quantity.Label == label) is { } found) Hopeless.Remove(Key(found.Quantity.Id));
            foreach (var id in _unproven)
                if ((_misses[id] = _misses.GetValueOrDefault(id) + 1) >= 3) Hopeless.Add(Key(id));
            WantsAnotherFrame = _unproven.Any(id => !Hopeless.Contains(Key(id)));
        }
    }

    private void PrepareCore()
    {
        var layout = _game.RequireMotion();
        var slot = new LiveStateReader(_game).ResolveSlotIndex();
        var vehicle = _game.Offsets.Containers.ContainerAddress(_game.ModuleBase, slot) + _game.Offsets.Containers.VehicleDelta;
        var physics = _game.Memory.ReadUInt64(vehicle + layout.VehiclePhysics);
        var now = _telemetry.ReadCar();
        _before = now;
        if (physics == 0 || now == null || now.VehicleName != _snapshot.Telemetry.VehicleName)
        { Skipped.Add("car state (another car or no telemetry)"); return; }
        var memory = CarMemory.Read(_game.Memory, vehicle, physics);
        // v0.13.2: LMU's telemetry is read before and after the car's memory (as at a save): the virtual energy falls by
        // up to ~0.0005 a second at full throttle, more than the learning tolerance (0.0001) between two reads
        var after = _telemetry.ReadCar();
        if (after == null || after.VehicleName != now.VehicleName) after = now;
        _slot = slot; _vehicle = vehicle; _physics = physics; _vehiclePhysics = layout.VehiclePhysics;
        CarRebuilt = _snapshot.Physics != 0 && physics != _snapshot.Physics;
        foreach (var value in _snapshot.Values)
        {
            var q = value.Quantity;
            List<(ulong, byte[], bool)>? writes = new();
            var guarded = new List<GuardWrite>();
            bool hasPhysics = value.Slots.Any(x => x.Slot.Region == 1);
            // Active Reset patch 33 (v0.15.8): energy or brakes kept (e.g. in a saved checkpoint) at display copies only
            if (!hasPhysics && (q.Id == "energy" || q.Id.StartsWith("brake", StringComparison.Ordinal)))
            {
                Skipped.Add(q.Label + " (only LMU's display copies were known when it was saved)");
                continue;
            }
            var fitting = new List<(CarSlot Slot, byte[] Bytes)>();
            double lo = Math.Min(q.Read(now), q.Read(after)), hi = Math.Max(q.Read(now), q.Read(after));
            foreach (var (s, bytes) in value.Slots)
            {
                // v0.13.2: the places were proven at the save; here they only have to still hold this value. The virtual
                // energy gets 0.002 (0.2 %): an empty battery reads 0 in the telemetry while its place stops just above,
                // and the burn rate between the reads - both made the proof fail after the pits.
                if (!memory.TryValue(s, out var v) || !CarStateLearner.FitsLearned(q, s, v, lo, hi, q.Id == "energy" ? 0.002 : 0))
                {
                    // v0.10.1: a copy in the vehicle that does not match is left out; a place in the physics never is
                    if (hasPhysics && s.Region == 0) continue;
                    writes = null;
                    break;
                }
                var address = (s.Pointer < 0 ? memory.Base[s.Region] : memory.Objects[(s.Region, s.Pointer)].Address) + (ulong)s.Offset;
                try { _game.Memory.RequireWritableDataPage(address, s.Width); } catch (MemoryAccessException) { writes = null; break; }
                writes.Add((address, bytes, false));
                fitting.Add((s, bytes));
                guarded.Add(s.Pointer < 0 ? new GuardWrite(s, address, bytes, 0, 0)
                    : new GuardWrite(s, address, bytes, memory.Base[s.Region] + (ulong)s.Pointer, memory.Objects[(s.Region, s.Pointer)].Address));
            }
            if (writes is { Count: 0 }) writes = null;
            if (writes == null) { Skipped.Add(q.Label + " (location could not be proven again)"); _unproven.Add(q.Id); }
            else
            {
                if (q.Id == "fuel")
                {
                    // the car's weight goes with the fuel, in the same physics pause (like the exact restore)
                    var mass = FuelMassWrites(physics, fitting, out var why);
                    if (mass != null) writes.AddRange(mass.Select(m => (m.Address, m.Bytes, false)));
                    else Skipped.Add("fuel weight (" + why + " - LMU sets it with the next fuel update)");
                }
                _plan.Add((q.Label, writes));
                if (q.Jump != null) _guarded.Add((q, value.Telemetry, guarded));
            }
        }
        if (_snapshot.Tyres.Count == 4) PrepareTyres(physics);
        if (_snapshot.Brakes.Count == 8) PrepareBrakes(physics);
    }

    private void PrepareBrakes(ulong physics)
    {
        var writes = new List<(ulong, byte[], bool)>();
        for (var i = 0; i < 8; i += 2)
        {
            var (_, blockAt, block) = _snapshot.Brakes[i];
            var (_, extraAt, extra) = _snapshot.Brakes[i + 1];
            // the same model must be there now (finite, plausible), otherwise nothing is written
            if (!CarStateService.BrakeBlockValid(_game.Memory.ReadBytes(physics + (ulong)blockAt, block.Length), _game.Memory.ReadBytes(physics + (ulong)extraAt, 8)))
            { Skipped.Add("brake thermal state (the brake model looks different now)"); return; }
            writes.Add((physics + (ulong)blockAt, block, false));
            writes.Add((physics + (ulong)extraAt, extra, false));
        }
        try { foreach (var (address, bytes, _) in writes) _game.Memory.RequireWritableDataPage(address, bytes.Length); }
        catch (MemoryAccessException) { Skipped.Add("brake thermal state (memory not writable)"); return; }
        _plan.Add(("brake thermal state", writes));
    }

    // v0.12.3: the tyre gas is its own step (and watched after the restore, see GuardGas)
    private readonly List<(ulong Address, byte[] Bytes)> _gas = [];
    // v0.12.11: the rims' temperature (written before the gas, put back with it)
    private readonly List<(ulong Address, byte[] Bytes)> _rim = [];
    private string? _gasIssue;

    private void PrepareTyres(ulong physics)
    {
        var o = _snapshot.TyreOffsets;
        var writes = new List<(ulong, byte[], bool)>();
        _gas.Clear();
        _rim.Clear();
        var gasLayout = CarStateService.GasLayout.From(_snapshot.TyreOffsets, _game.ExecutableSha256);
        _gasIssue = gasLayout == null ? "not known for this LMU build" : _snapshot.Tyres.Any(x => x.Gas == null) ? "not found at the save" : null;
        foreach (var t in _snapshot.Tyres)
        {
            var wheel = physics + (ulong)t.Wheel * o["wheelStride"];
            var m = _game.Memory;
            // same tyre model, same node table and nodes as at save (a pit stop or a new car fits new tyres)
            ulong tyre = t.Tyre;
            ulong[] nodes = t.Nodes;
            if (m.ReadUInt64(wheel + o["tyrePointerOffset"]) != t.Tyre || m.ReadUInt64(t.Tyre + o["thermalNodesTableOffset"]) != t.Table ||
                m.ReadInt32(t.Tyre + o["thermalNodesCountOffset"]) != t.Nodes.Length)
            {
                if (!_newTyres) { Skipped.Add("tyre temperatures (the tyres were changed since the save)"); return; }
                // after the pits: the new tyre model of this wheel, if it has the same thermal node layout
                tyre = m.ReadUInt64(wheel + o["tyrePointerOffset"]);
                if (tyre == 0) { Skipped.Add("tyre temperatures (a tyre model is missing)"); return; }
                var count = m.ReadInt32(tyre + o["thermalNodesCountOffset"]);
                var table = m.ReadUInt64(tyre + o["thermalNodesTableOffset"]);
                if (count != t.Nodes.Length || table == 0) { Skipped.Add("tyre temperatures (the new tyres have another thermal layout)"); return; }
                var fresh = m.ReadBytes(table, count * 8);
                nodes = Enumerable.Range(0, count).Select(n => BitConverter.ToUInt64(fresh, n * 8)).ToArray();
                if (nodes.Any(n => n < 0x10000)) { Skipped.Add("tyre temperatures (the new tyre model is incomplete)"); return; }
                // the saved bytes and the new nodes' bytes must both be plain values (never pointers or garbage)
                var held = t.NodeBytes.All(b => b.Length == t.NodeBytes[0].Length) ? m.ReadMany(nodes, t.NodeBytes[0].Length)
                    : nodes.Select((n, i) => m.ReadBytes(n, t.NodeBytes[i].Length)).ToArray();
                for (var n = 0; n < nodes.Length; n++)
                    if (!PlainValues(t.NodeBytes[n]) || !PlainValues(held[n]))
                    { Skipped.Add("tyre temperatures (the new tyre model has another layout)"); return; }
            }
            else
            {
                var raw = m.ReadBytes(t.Table, t.Nodes.Length * 8);
                for (var n = 0; n < t.Nodes.Length; n++)
                    if (BitConverter.ToUInt64(raw, n * 8) != t.Nodes[n]) { Skipped.Add("tyre temperatures (the tyre model was rebuilt)"); return; }
            }
            for (var n = 0; n < nodes.Length; n++) writes.Add((nodes[n], t.NodeBytes[n], true));
            if (t.NodeWear != null)
            {
                // the tread rubber (= tyre wear) of every node, only where the node holds a plain value now as well
                var now = m.ReadMany(nodes.Select(n => n + (ulong)CarStateService.NodeWearOffset).ToArray(), 8);
                if (now.All(CarStateService.NodeWearValid))
                    for (var n = 0; n < nodes.Length; n++) writes.Add((nodes[n] + (ulong)CarStateService.NodeWearOffset, t.NodeWear[n], false));
                else Skipped.Add("tyre tread wear (the tyre model looks different now)");
            }
            writes.Add((tyre + o["tyreBulkTemperatureOffset"], t.Bulk, true));
            if (t.Rim != null && gasLayout != null && CarStateService.ReadGas(m, physics, t.Wheel, tyre, gasLayout) != null)
            {
                ulong at = gasLayout.RimAddress(physics, t.Wheel);
                byte[]? now = null;
                try { now = m.ReadBytes(at, 8); } catch (MemoryAccessException) { }
                if (CarStateService.RimValid(now)) _rim.Add((at, t.Rim));
            }
            if (t.Gas != null && gasLayout != null)
            {
                if (CarStateService.ReadGas(m, physics, t.Wheel, tyre, gasLayout) != null) _gas.Add((tyre + gasLayout.Gas, t.Gas));
                else _gasIssue ??= "the tyre model has it elsewhere now";
            }
            for (var c = 0; c < t.Channels.Length; c++) writes.Add((wheel + _snapshot.TyreChannels[c], t.Channels[c], true));
        }
        try { _game.Memory.RequireWritableDataPages(writes.Select(w => (w.Item1, w.Item2.Length))); }
        catch (MemoryAccessException) { Skipped.Add("tyre temperatures (memory not writable)"); return; }
        _plan.Add(("tyre temperatures", writes));
        // the rims before the gas (a cold rim draws the restored gas's heat: the pressure drop after the pits)
        if (_rim.Count == 4) _plan.Add(("rim temperature", _rim.Select(r => (r.Address, r.Bytes, true)).ToList()));
        else { Skipped.Add("rim temperature (" + (_snapshot.Tyres.Any(x => x.Rim == null) ? "not found at the save" : "not where expected now") + ")"); _rim.Clear(); }
        if (_gas.Count == 4 && _gasIssue == null) _plan.Add(("tyre gas", _gas.Select(g => (g.Address, g.Bytes, true)).ToList()));
        else { Skipped.Add("tyre gas (" + (_gasIssue ?? "incomplete") + ")"); _gas.Clear(); }
    }

    /// <summary>v0.12.3: watches the four tyres' gas for a few seconds after a restore through the pits; when the gas
    /// temperature of a tyre falls clearly away from the restored value (more than 1.5 K - driving changes it by tenths),
    /// the rims and the gas are put back, at most twice. Since the rims are restored too (v0.12.11) this no longer happens
    /// in the logs. Returns lines for the car-state log.</summary>
    public List<string> GuardGas(TimeSpan duration, CancellationToken token)
    {
        var lines = new List<string>();
        if (_gas.Count != 4 || !Restored.Contains("tyre gas"))
        {
            lines.Add("tyre gas not restored" + (Skipped.FirstOrDefault(s => s.StartsWith("tyre gas")) is string why ? ": " + why : ""));
            return lines;
        }
        static string Kpa(byte[] b) => $"{BitConverter.ToDouble(b, 8) / 1000:0.0}";
        bool rimWritten = _rim.Count == 4 && Restored.Contains("rim temperature");
        lines.Add("tyre pressures restored (kPa): " + string.Join(", ", _gas.Select(g => Kpa(g.Bytes))) +
                  (rimWritten ? "; rims " + string.Join(", ", _rim.Select(r => $"{BitConverter.ToDouble(r.Bytes, 0):0} K"))
                              : "; rims not restored" + (Skipped.FirstOrDefault(x => x.StartsWith("rim")) is string rw ? " - " + rw[15..].Trim(' ', '(', ')') : "")));
        var clock = System.Diagnostics.Stopwatch.StartNew();
        int putBack = 0;
        byte[][]? last = null;
        while (clock.Elapsed < duration && !token.IsCancellationRequested && !_game.Process.HasExited)
        {
            byte[][] now;
            try { now = _gas.Select(g => _game.Memory.ReadBytes(g.Address, 24)).ToArray(); }
            catch (MemoryAccessException) { lines.Add("  the tyres can't be read any more (car rebuilt?)"); break; }
            if (now.Any(b => !CarStateService.GasValid(b))) { lines.Add("  the tyres hold something else now - stopped watching"); break; }
            last = now;
            bool off = now.Where((b, i) => BitConverter.ToDouble(_gas[i].Bytes, 0) - BitConverter.ToDouble(b, 0) > 1.5).Any();
            if (off && putBack < 2)
            {
                try
                {
                    if (rimWritten) foreach (var (address, bytes) in _rim) _game.Memory.WriteThermalValues(address, bytes);
                    foreach (var (address, bytes) in _gas) _game.Memory.WriteThermalValues(address, bytes);
                    putBack++;
                    lines.Add($"  {clock.Elapsed.TotalSeconds:0.0} s: the tyres cooled - put back ({putBack})");
                }
                catch (MemoryAccessException e) { lines.Add("  put back failed - " + e.Message); break; }
            }
            Thread.Sleep(50);
        }
        if (last != null) lines.Add($"  after {clock.Elapsed.TotalSeconds:0} s (kPa): " + string.Join(", ", last.Select(Kpa)));
        return lines;
    }

    /// <summary>Doubles that are 0 or of a physical size: a pointer read as a double is a tiny subnormal number.</summary>
    private static bool PlainValues(byte[] bytes)
    {
        for (var i = 0; i + 8 <= bytes.Length; i += 8)
        {
            var v = BitConverter.ToDouble(bytes, i);
            if (!double.IsFinite(v) || (v != 0 && (Math.Abs(v) < 1e-100 || Math.Abs(v) > 1e6))) return false;
        }
        return true;
    }

    public void Apply(Action boundary)
    {
        foreach (var (label, writes) in _plan)
        {
            boundary();
            try
            {
                foreach (var (address, bytes, thermal) in writes)
                        if (thermal) _game.Memory.WriteThermalValues(address, bytes); else _game.Memory.WriteVerified(address, bytes);
                Restored.Add(label);
            }
            catch (MemoryAccessException e) { Skipped.Add(label + " (write failed: " + e.Message + ")"); }
        }
    }

    public void VerifyApplied() { }

    private sealed class Watched
    {
        public required CarQuantity Q; public required double Saved; public required List<GuardWrite> Writes;
        public double Last = double.NaN, Before; public TimeSpan? RewrittenAt; public bool Done;
    }

    /// <summary>Active Reset patch 19 (v0.10.1): after driving resumed, watch the values that hold by themselves (fuel,
    /// virtual energy, battery, water and oil temperature) for a few seconds. A value that is off, or that LMU suddenly
    /// sets again (e.g. the battery right after leaving the garage), is put back once - only where the learned place still
    /// holds LMU's current value, in the same car. A value that falls straight back to where it was is not kept at its
    /// learned places (they are copies): it is reported, so it can be learned again elsewhere.</summary>
    public (List<string> PutBack, List<(string Id, string Label, List<CarSlot> Slots)> NotHolding) Guard(TimeSpan duration, CancellationToken token)
    {
        var putBack = new List<string>();
        var notHolding = new List<(string, string, List<CarSlot>)>();
        var items = _guarded.Where(g => Restored.Contains(g.Q.Label))
            .Select(g => new Watched { Q = g.Q, Saved = g.Saved, Writes = g.Writes }).ToList();
        if (items.Count == 0 || _slot < 0) return (putBack, notHolding);
        var live = new LiveStateReader(_game);
        bool Same() => !_game.Process.HasExited && live.ResolveSlotIndex() == _slot && live.ReadControlOwner(_slot) == 0 &&
                       _game.Memory.ReadUInt64(_vehicle + _vehiclePhysics) == _physics;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            while (clock.Elapsed < duration && items.Any(i => !i.Done) && !token.IsCancellationRequested)
            {
                var now = _telemetry.ReadCar();
                if (now == null || now.VehicleName != _snapshot.Telemetry.VehicleName || !Same()) break;
                foreach (var i in items.Where(x => !x.Done))
                {
                    double v = i.Q.Read(now);
                    if (!double.IsFinite(v)) { i.Done = true; continue; }
                    bool off = Math.Abs(v - i.Saved) > i.Q.VerifyTolerance;
                    if (i.RewrittenAt == null)
                    {
                        bool jump = !double.IsNaN(i.Last) && Math.Abs(v - i.Last) > i.Q.Jump!.Value;
                        if (off && (double.IsNaN(i.Last) || jump))
                        {
                            if (Rewrite(i, v)) { i.RewrittenAt = clock.Elapsed; i.Before = v; }
                            else i.Done = true;
                        }
                    }
                    else if (clock.Elapsed - i.RewrittenAt.Value > TimeSpan.FromSeconds(0.6))
                    {
                        // back near the value before the rewrite: the places are copies of the real value
                        if (off && Math.Abs(v - i.Before) < Math.Abs(v - i.Saved))
                            notHolding.Add((i.Q.Id, i.Q.Label, i.Writes.Select(w => w.Slot).ToList()));
                        else if (!off) putBack.Add(i.Q.Label);
                        i.Done = true;
                    }
                    i.Last = v;
                }
                token.WaitHandle.WaitOne(100);
            }
        }
        catch (Exception e) when (e is MemoryAccessException or GateException or InvalidOperationException) { /* LMU closed or the car changed */ }
        return (putBack, notHolding);
    }

    /// <summary>Writes the saved bytes again, if every place still belongs to this car and still holds LMU's current value.</summary>
    // Active Reset patch 22 (v0.10.1): the car's weight follows its fuel. LMU keeps the fuel body's mass at
    // fuel x density + the rest of that body (Steam 25661166 EE31A2 / EBA433: mass = [fuel+0x448] * [+0x4A8] + [+0x4C8]
    // (+ the other parts), body+0x8 = mass, body+0x58 = 1 / mass), and the exact restore restores it with the fuel. Only
    // the fuel's share changes here: new mass = mass now + (fuel then - fuel now) x density, so ballast and the other
    // parts stay as LMU has them. Everything is checked first (the fuel structure as LMU's own code reads it, and the
    // body's inverse mass matching its mass to the last bits); anything unexpected = nothing written.
    private const int FuelDensity = 0x60, FuelBody = 0x78, FuelBaseMass = 0x80, BodyMass = 0x8, BodyInverseMass = 0x58;

    /// <summary>The mass / inverse-mass writes of the fuel body for the saved fuel, or null (with the reason).</summary>
    private List<(ulong Address, byte[] Bytes)>? FuelMassWrites(ulong physics, List<(CarSlot Slot, byte[] Bytes)> slots, out string why)
    {
        why = "";
        var fuel = slots.FirstOrDefault(x => x.Slot.Region == 1 && x.Slot.Pointer < 0 && x.Slot.Width == 8 &&
                                             Math.Abs(x.Slot.Scale - 1) < 1e-3 && x.Slot.Bias == 0);
        if (fuel.Bytes == null) { why = "the fuel was not learned in the car's physics"; return null; }
        return FuelMassWrites(physics, fuel.Slot.Offset, BitConverter.ToDouble(fuel.Bytes, 0), out why);
    }

    private List<(ulong Address, byte[] Bytes)>? FuelMassWrites(ulong physics, int fuelOffset, double target, out string why)
    {
        why = "the fuel weight looks different in this LMU version";
        try
        {
            var m = _game.Memory;
            double D(ulong address) => BitConverter.ToDouble(m.ReadBytes(address, 8), 0);
            ulong at = physics + (ulong)fuelOffset;
            double now = D(at), density = D(at + FuelDensity), baseMass = D(at + FuelBaseMass);
            ulong body = m.ReadUInt64(at + FuelBody);
            if (body < 0x10000 || body % 8 != 0) return null;
            double mass = D(body + BodyMass), inverse = D(body + BodyInverseMass);
            if (!double.IsFinite(now) || now < 0 || !double.IsFinite(target) || target < 0 ||
                !double.IsFinite(density) || density is < 0.3 or > 1.5 || !double.IsFinite(baseMass) || baseMass < 0 ||
                !double.IsFinite(mass) || mass <= 0 || mass > 1e5 || !double.IsFinite(inverse)) return null;
            // the body is LMU's fuel body as LMU keeps it: inverse = 1 / mass, and mass = fuel x density + base + (rest >= 0)
            if (Math.Abs(inverse - 1 / mass) > 32 * 2.220446049250313e-16 * Math.Abs(1 / mass)) return null;    // as the exact restore checks it
            if (now * density + baseMass > mass * (1 + 1e-9) + 1e-6) return null;
            double next = mass + (target - now) * density;
            if (!double.IsFinite(next) || next <= 0 || next < target * density + baseMass - 1e-6) return null;
            m.RequireWritableDataPage(body + BodyMass, 8);
            m.RequireWritableDataPage(body + BodyInverseMass, 8);
            return [(body + BodyMass, BitConverter.GetBytes(next)), (body + BodyInverseMass, BitConverter.GetBytes(1 / next))];
        }
        catch (MemoryAccessException) { return null; }
    }

    private bool Rewrite(Watched i, double current)
    {
        foreach (var w in i.Writes)
        {
            if (w.PointerAt != 0 && _game.Memory.ReadUInt64(w.PointerAt) != w.PointerValue) return false;
            var bytes = _game.Memory.ReadBytes(w.Address, w.Slot.Width);
            double v = w.Slot.Width == 8 ? BitConverter.ToDouble(bytes, 0) : w.Slot.Width == 1 ? bytes[0] : BitConverter.ToSingle(bytes, 0);
            if (!double.IsFinite(v) || !CarStateLearner.FitsLearned(i.Q, w.Slot, v, current, current)) return false;
        }
        List<(ulong Address, byte[] Bytes)>? mass = null;
        if (i.Q.Id == "fuel" && i.Writes.FirstOrDefault(w => w.Slot.Region == 1 && w.Slot.Pointer < 0 && w.Slot.Width == 8 &&
                                                         Math.Abs(w.Slot.Scale - 1) < 1e-3 && w.Slot.Bias == 0) is { } f)
            mass = FuelMassWrites(_physics, f.Slot.Offset, BitConverter.ToDouble(f.Bytes, 0), out _);
        try
        {
            foreach (var w in i.Writes) _game.Memory.WriteVerified(w.Address, w.Bytes);
            if (mass != null) foreach (var (address, bytes) in mass) _game.Memory.WriteVerified(address, bytes);
        }
        catch (MemoryAccessException) { return false; }
        return true;
    }

    /// <summary>After driving resumed: compare the telemetry with the saved values.</summary>
    public IReadOnlyList<string> CheckTelemetry()
    {
        var problems = new List<string>();
        var now = _telemetry.ReadCar();
        if (now == null) return ["no telemetry to check the car state"];
        foreach (var v in _snapshot.Values.Where(v => Restored.Contains(v.Quantity.Label)))
        {
            if (Math.Abs(v.Quantity.Read(now) - v.Telemetry) > v.Quantity.VerifyTolerance)
                problems.Add($"{v.Quantity.Label} shows {v.Quantity.Read(now):G4} instead of {v.Telemetry:G4}");
            else if (_before != null && Math.Abs(v.Quantity.Read(_before) - v.Telemetry) > 2 * v.Quantity.VerifyTolerance)
                Confirmed.Add(v.Quantity.Label);
        }
        // v0.10.1: LMU reports the battery twice; when both agreed at the save, the second (state of charge) must agree too
        // (right after the garage the battery LMU uses may not follow the learned places - see the battery probe)
        static double Soc(CarTelemetry t) => t.StateOfCharge > 1.5 ? t.StateOfCharge / 100 : t.StateOfCharge;
        if (Restored.Contains("battery charge") && Math.Abs(Soc(_snapshot.Telemetry) - _snapshot.Telemetry.BatteryFraction) <= 0.005 &&
            _snapshot.Telemetry.BatteryFraction > 0 && Math.Abs(Soc(now) - Soc(_snapshot.Telemetry)) > 0.04)
            problems.Add($"battery state of charge shows {Soc(now):G3} instead of {Soc(_snapshot.Telemetry):G3}");
        if (Restored.Contains("tyre temperatures"))
            foreach (var t in _snapshot.Tyres)
                if (Math.Abs(now.CarcassCelsius[t.Wheel] - t.Carcass) > 4)
                    problems.Add($"tyre {t.Wheel + 1} carcass {now.CarcassCelsius[t.Wheel]:F0} °C instead of {t.Carcass:F0} °C");
        return problems;
    }
}
