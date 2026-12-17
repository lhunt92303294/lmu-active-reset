// Active Reset patch 27 (v0.11.7): lap probe (again; first in v0.11.1-v0.11.2).
//
// After restores LMU's fuel / virtual-energy "laps left" estimate is sometimes off. This probe watches LMU's lap
// bookkeeping, read-only, and writes it to lap-probe.log (part of the Copy log):
//   1. the lap state LMU reports (scoring: laps, sector, lap start, last lap, count flag, in pits) next to the lap state
//      in the game's own memory - whenever any of it changes, and around every save and restore of either engine;
//   2. at every completed lap: what the lap used (fuel, virtual energy, time), and where LMU keeps the fuel and virtual
//      energy the lap / sector started with and what the last lap used (memory that changes at the line to those values
//      and then holds them); around saves and restores what those places hold, and the lap count fix's result.
// Nothing is written to the game.
using System.Globalization;
using System.Text;
namespace InactiveReset.Core;

public sealed partial class CarStateService
{
    private sealed record LapSample(DateTime At, LapScoring Sdk, LapValidityState? Game, double Fuel, double Energy, CarMemory Memory);

    /// <summary>A place that may hold a lap value; Scale / Bias turn the telemetry value into the memory value.</summary>
    private sealed class LapPlace
    {
        public required CarSlot Slot; public double Scale = 1, Bias; public double Value; public int Laps;
    }

    private sealed class LapSearch(string label)
    {
        public readonly string Label = label;
        public List<LapPlace>? Places;      // null until the first completed lap
        public bool Reported;
    }

    private LapSample? _lapLast;
    private DateTime _lapEventAt = DateTime.MinValue, _lapLoudUntil = DateTime.MinValue;
    private string _lapKey = "";
    private readonly List<(DateTime At, double Fuel, double Energy)> _lapStarts = new();
    private readonly LapSearch _fuelStart = new("fuel at the start of the lap"), _energyStart = new("virtual energy at the start of the lap"),
        _fuelUsed = new("fuel used in the last lap"), _energyUsed = new("virtual energy used in the last lap"),
        _fuelSector = new("fuel at the start of the sector"), _energySector = new("virtual energy at the start of the sector");
    private bool _lapHeader, _lapFieldsMissingLogged;
    private const int MaxPlaces = 20000;

    public string LapProbeFile => Path.Combine(_directory, "lap-probe.log");

    private static string F(double v, string format = "0.###") =>
        double.IsFinite(v) ? v.ToString(format, CultureInfo.InvariantCulture) : "-";

    private void ProbeWrite(string text)
    {
        try
        {
            Directory.CreateDirectory(_directory);
            if (File.Exists(LapProbeFile) && new FileInfo(LapProbeFile).Length > 600_000)
            {
                string old = LapProbeFile + ".old";
                if (File.Exists(old)) File.Delete(old);
                File.Move(LapProbeFile, old);
                _lapHeader = false;
            }
            if (!_lapHeader)
            {
                _lapHeader = true;
                File.AppendAllText(LapProbeFile,
                    "# lap probe - sdk = what LMU reports (laps, sector 0-2, lap start ET, time into lap, last lap, count flag 0-2, in pits)\n" +
                    "#              game = LMU's own lap state (lap, sector, count flag, latch for the next lap, lap start ET, pit flag)\n");
            }
            File.AppendAllText(LapProbeFile, text);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* diagnostics only */ }
    }

    private LapValidityState? ReadGameLap(int slot)
    {
        try { return new LapValidityController(_session).Read(slot); }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            if (!_lapFieldsMissingLogged)
            {
                _lapFieldsMissingLogged = true;
                ProbeWrite($"{DateTime.Now:HH:mm:ss} the game's lap state can't be read on this LMU build ({e.Message}) - only the reported values are logged\n");
            }
            return null;
        }
    }

    private static string Describe(LapSample s) =>
        $"ET {F(s.Sdk.CurrentEt, "0.00")} | sdk lap {s.Sdk.TotalLaps} sec {s.Sdk.Sector} start {F(s.Sdk.LapStartEt, "0.00")} into {F(s.Sdk.TimeIntoLap, "0.00")} " +
        $"last {F(s.Sdk.LastLapTime, "0.000")} count {s.Sdk.CountLapFlag} pits {(s.Sdk.InPits ? 1 : 0)} dist {F(s.Sdk.LapDistance, "0")} | " +
        (s.Game is { } g
            ? $"game lap {g.LapNumber} sec {g.Sector} count {g.CountLapFlag} next {(g.LapCountsNext ? 1 : 0)} start {F(g.LapStartEt, "0.00")} pitflag {(g.PitFlag ? 1 : 0)} pitstate {g.PitState}"
            : "game -") +
        $" | fuel {F(s.Fuel, "0.000")} ve {F(s.Energy, "0.0000")}";

    private static string Key(LapSample s) =>
        $"{s.Sdk.TotalLaps}|{s.Sdk.Sector}|{F(s.Sdk.LapStartEt, "0.0")}|{s.Sdk.CountLapFlag}|{s.Sdk.InPits}|" +
        (s.Game is { } g ? $"{g.LapNumber}|{g.Sector}|{g.CountLapFlag}|{g.LapCountsNext}|{F(g.LapStartEt, "0.0")}|{g.PitFlag}" : "-");

    /// <summary>A save or restore of either engine: log the lap state now, and every sample of the next few seconds.</summary>
    public void LapEvent(string what)
    {
        lock (_lock)
        {
            try
            {
                var sdk = _telemetry.ReadLapScoring();
                var car = _telemetry.ReadCar();
                var slot = new LiveStateReader(_session).ResolveSlotIndex();
                var game = ReadGameLap(slot);
                string line = sdk == null ? "no player car" :
                    Describe(new LapSample(DateTime.UtcNow, sdk, game, car?.Fuel ?? double.NaN, car?.VirtualEnergy ?? double.NaN, null!));
                ProbeWrite($"{DateTime.Now:HH:mm:ss.f} >> {what}: {line}\n");
            }
            catch (Exception e) when (e is not OutOfMemoryException) { ProbeWrite($"{DateTime.Now:HH:mm:ss.f} >> {what}: (not readable: {e.Message})\n"); }
            try
            {
                // v0.11.7: what the places found so far hold right now (does a restore put the lap's start values back?)
                var (vehicle, physics) = Car();
                var memory = CarMemory.Read(_session.Memory, vehicle, physics);
                DumpLapObject(memory, "at the " + what.Split(' ')[0]);
                EstimateDump("at the " + what);          // v0.19.8: the fuel / VE estimate
                foreach (var s in Searches().Append(_fuelSector).Append(_energySector))
                {
                    var proven = s.Places?.Where(p => p.Laps >= 2).Take(6).ToList();
                    if (proven is not { Count: > 0 }) continue;
                    ProbeWrite($"{DateTime.Now:HH:mm:ss.f}    {s.Label} now: " + string.Join(", ", proven.Select(p =>
                        p.Slot.Describe() + " = " + (memory.TryValue(p.Slot, out var v) ? F((v - p.Bias) / p.Scale, "0.####") : "?"))) + "\n");
                }
            }
            catch (Exception e) when (e is not OutOfMemoryException) { /* diagnostics only */ }
            _lapEventAt = DateTime.UtcNow;
            _lapLoudUntil = DateTime.UtcNow.AddSeconds(4);
        }
    }

    /// <summary>One probe step, with the memory read of this learning step (called under _lock).</summary>
    private void ProbeLaps(CarStateLearner learner, CarMemory memory, CarTelemetry now)
    {
        var sdk = _telemetry.ReadLapScoring();
        if (sdk == null) { _lapLast = null; return; }
        var slot = new LiveStateReader(_session).ResolveSlotIndex();
        var sample = new LapSample(DateTime.UtcNow, sdk, ReadGameLap(slot), now.Fuel, now.VirtualEnergy, memory);
        var last = _lapLast;
        _lapLast = sample;
        string key = Key(sample);
        bool loud = sample.At <= _lapLoudUntil;
        if (key != _lapKey || loud) ProbeWrite($"{DateTime.Now:HH:mm:ss.f}    {Describe(sample)}\n");
        _lapKey = key;
        try { EstimateStep(sample.Sdk.LapDistance); }          // v0.19.8: the fuel / VE estimate
        catch (Exception e) when (e is not OutOfMemoryException) { /* diagnostics only */ }
        if (last == null || (sample.At - last.At).TotalSeconds > 5) return;          // a gap (menu, garage): start again

        // an event between the two samples: lap values may jump for reasons other than a lap - don't learn from it
        bool eventBetween = _lapEventAt >= last.At.AddSeconds(-1) && _lapEventAt <= sample.At;
        // a lap counted while the lap distance wrapped from the end of the lap to its start: the line was really crossed
        bool lapDone = (sample.Sdk.TotalLaps == last.Sdk.TotalLaps + 1 ||
                        (sample.Game != null && last.Game != null && sample.Game.LapNumber == last.Game.LapNumber + 1)) &&
                       last.Sdk.LapDistance > sample.Sdk.LapDistance + 200;
        // v0.11.2: no place held the lap's starting fuel for a whole lap - maybe LMU keeps it per sector
        static int Sec(LapSample s) => s.Game?.Sector ?? s.Sdk.Sector;
        if (!eventBetween && Sec(sample) != Sec(last))
        {
            double lo = Math.Min(last.Fuel, sample.Fuel) - 0.03, hi = Math.Max(last.Fuel, sample.Fuel) + 0.03;
            double vlo = Math.Min(last.Energy, sample.Energy) - 0.002, vhi = Math.Max(last.Energy, sample.Energy) + 0.002;
            Crossed(_fuelSector, last.Memory, memory, lo, hi, Forms(learner, "fuel", now.FuelCapacity), bias: true);
            Crossed(_energySector, last.Memory, memory, vlo, vhi, Forms(learner, "energy", 0), bias: true);
            Report(_fuelSector);
            Report(_energySector);
        }
        else if (!eventBetween) { Hold(_fuelSector, memory); Hold(_energySector, memory); }
        if (!lapDone)
        {
            if (!eventBetween) foreach (var s in Searches()) Hold(s, memory);
            return;
        }
        if (eventBetween)
        {
            ProbeWrite($"{DateTime.Now:HH:mm:ss.f}    lap counted right at a save / restore - not used for the search\n");
            return;
        }

        // the line was crossed between the two samples: the lap-start values were set from values in this range
        double fuelLo = Math.Min(last.Fuel, sample.Fuel) - 0.03, fuelHi = Math.Max(last.Fuel, sample.Fuel) + 0.03;
        double veLo = Math.Min(last.Energy, sample.Energy) - 0.002, veHi = Math.Max(last.Energy, sample.Energy) + 0.002;
        var fuelForms = Forms(learner, "fuel", now.FuelCapacity);
        var veForms = Forms(learner, "energy", 0);
        Crossed(_fuelStart, last.Memory, memory, fuelLo, fuelHi, fuelForms, bias: true);
        Crossed(_energyStart, last.Memory, memory, veLo, veHi, veForms, bias: true);
        if (_lapStarts.Count > 0)
        {
            var (_, prevFuel, prevVe) = _lapStarts[^1];
            double fuelUsed = prevFuel - (fuelLo + fuelHi) / 2, veUsed = prevVe - (veLo + veHi) / 2;
            if (fuelUsed > 0.05) Crossed(_fuelUsed, last.Memory, memory, fuelUsed - 0.12, fuelUsed + 0.12, fuelForms, bias: false);
            if (veUsed > 0.002) Crossed(_energyUsed, last.Memory, memory, veUsed - 0.006, veUsed + 0.006, veForms, bias: false);
            ProbeWrite($"{DateTime.Now:HH:mm:ss.f}    lap completed: used about {F(fuelUsed, "0.000")} fuel and {F(veUsed, "0.0000")} virtual energy" +
                $" in {F((sample.At - _lapStarts[^1].At).TotalSeconds, "0.0")} s (LMU's last lap {F(sample.Sdk.LastLapTime, "0.000")})\n");
        }
        Dump(memory);
        DumpLapObject(memory, "at the line");
        _lapStarts.Add((sample.At, (fuelLo + fuelHi) / 2, (veLo + veHi) / 2));
        if (_lapStarts.Count > 20) _lapStarts.RemoveAt(0);
        foreach (var s in Searches()) Report(s);
    }

    /// <summary>v0.11.2: the part of the vehicle data where values of the last lap changed at the line, as it is after a lap.</summary>
    private void Dump(CarMemory memory)
    {
        const int from = 0x1AF80, to = 0x1B200;
        var sb = new StringBuilder($"{DateTime.Now:HH:mm:ss.f}    dump vehicle+0x{from:X}..0x{to:X} (f32):");
        for (int o = from; o < to; o += 4)
            sb.Append(memory.TryValue(new CarSlot(0, -1, o, 4, 1, 0), out var v) ? " " + F(v, "0.####") : " ?");
        ProbeWrite(sb.Append('\n').ToString());
    }

    /// <summary>v0.15.9: the physics around the fuel (+0x448) and the energy store (+0x4F8..+0x528), at the line and around
    /// saves and restores. The exact restore restores the energy store and the virtual energy "laps left" stays right; the
    /// fuel's comes out far too long after restores - LMU's lap record for the fuel is looked for next to the fuel.
    /// (v0.15.8 dumped vehicle-&gt;[0x358] instead: a table of constants, its "fuel used in the last lap" match was chance.)</summary>
    private void DumpLapObject(CarMemory memory, string when)
    {
        const int from = 0x400, to = 0x600;
        var sb = new StringBuilder($"{DateTime.Now:HH:mm:ss.f}    physics+0x{from:X}..0x{to:X} {when} (f64):");
        bool any = false;
        for (int o = from; o < to; o += 8)
        {
            bool ok = memory.TryValue(new CarSlot(1, -1, o, 8, 1, 0), out var v);
            any |= ok;
            sb.Append(ok ? " " + (double.IsFinite(v) && Math.Abs(v) < 1e12 ? F(v, "0.#####") : "x") : " ?");
        }
        if (any) ProbeWrite(sb.Append('\n').ToString());
    }

    private IEnumerable<LapSearch> Searches() { yield return _fuelStart; yield return _energyStart; yield return _fuelUsed; yield return _energyUsed; }

    /// <summary>How the telemetry value may look in memory: as reported, as the learned live value does, as a fraction.</summary>
    private static List<(double Scale, double Bias)> Forms(CarStateLearner learner, string id, double capacity)
    {
        var forms = new List<(double, double)> { (1, 0) };
        if (learner.Learned(id) is { Count: > 0 } live)
            foreach (var s in live)
                if (!forms.Any(f => Math.Abs(f.Item1 - s.Scale) < 1e-9 && Math.Abs(f.Item2 - s.Bias) < 1e-9)) forms.Add((s.Scale, s.Bias));
        if (capacity > 1) forms.Add((1 / capacity, 0));
        if (id == "energy") forms.Add((100, 0));
        return forms;
    }

    /// <summary>A lap was completed: keep the places that changed to a value in [lo, hi] now (first time: find them).</summary>
    private void Crossed(LapSearch search, CarMemory before, CarMemory after, double lo, double hi, List<(double Scale, double Bias)> forms, bool bias)
    {
        if (search.Places == null)
        {
            var found = new List<LapPlace>();
            foreach (var (slot, was, value) in CarMemory.Pairs(before, after))
            {
                if (found.Count >= MaxPlaces) break;
                if (!double.IsFinite(was) || !double.IsFinite(value) || Math.Abs(value - was) < 1e-7 || value == 0) continue;
                foreach (var (scale, b0) in forms)
                {
                    double b = bias ? b0 : 0, a = scale * lo + b, z = scale * hi + b;
                    if (value >= Math.Min(a, z) && value <= Math.Max(a, z))
                    {
                        found.Add(new LapPlace { Slot = slot, Scale = scale, Bias = b, Value = value, Laps = 1 });
                        break;
                    }
                }
            }
            search.Places = found;
            return;
        }
        var kept = new List<LapPlace>();
        foreach (var p in search.Places)
        {
            if (!after.TryValue(p.Slot, out var value)) continue;
            double a = p.Scale * lo + p.Bias, z = p.Scale * hi + p.Bias;
            if (Math.Abs(value - p.Value) < 1e-7 || value < Math.Min(a, z) || value > Math.Max(a, z)) continue;
            p.Value = value;
            p.Laps++;
            kept.Add(p);
        }
        search.Places = kept;
    }

    /// <summary>During a lap the values the lap started with stay as they are: drop the places that change.</summary>
    private static void Hold(LapSearch search, CarMemory memory)
    {
        if (search.Places == null || search.Places.Count == 0) return;
        search.Places.RemoveAll(p => !memory.TryValue(p.Slot, out var v) || Math.Abs(v - p.Value) > Math.Max(1e-6, Math.Abs(p.Value) * 1e-6));
    }

    private void Report(LapSearch search)
    {
        if (search.Places == null) return;
        var proven = search.Places.Where(p => p.Laps >= 2).ToList();
        var sb = new StringBuilder();
        sb.Append($"{DateTime.Now:HH:mm:ss.f}    {search.Label}: ");
        if (search.Places.Count == 0)
        {
            sb.Append("no place left - starting again at the next lap");
            search.Places = null;
        }
        else if (proven.Count == 0)
        {
            sb.Append($"{search.Places.Count} possible places, need another lap");
            // v0.15.9: name them (few enough): a place that keeps coming back lap after lap shows in the Copy log
            if (search.Places.Count <= 24)
                sb.Append(": " + string.Join(", ", search.Places.Select(p => p.Slot.Describe() + (p.Scale != 1 || p.Bias != 0 ? $" (x{F(p.Scale, "0.######")}{(p.Bias != 0 ? " +" + F(p.Bias) : "")})" : "") + " = " + F(p.Value, "0.####"))));
        }
        else
        {
            sb.Append($"{proven.Count} place(s) held it for {proven.Max(p => p.Laps)} laps: ");
            sb.Append(string.Join(", ", proven.Take(16).Select(p => p.Slot.Describe() + (p.Scale != 1 || p.Bias != 0 ? $" (x{F(p.Scale, "0.######")}{(p.Bias != 0 ? " +" + F(p.Bias) : "")})" : "") + " = " + F(p.Value, "0.####"))));
            if (proven.Count > 16) sb.Append($", +{proven.Count - 16} more");
            search.Reported = true;
        }
        ProbeWrite(sb.Append('\n').ToString());
    }
}
