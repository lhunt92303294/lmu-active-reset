// Active Reset patch 36 (v0.19.8): fuel / virtual-energy estimate probe.
//
// LMU's laps-left estimate goes wrong after a lap is completed after the save and the car is restored to before the
// line. Reading LMU V1.5 hotfix 2 showed where LMU keeps the numbers behind it:
//   - the vehicle's line-crossing bookkeeping (lap distance last update, fuel at the last crossing, fuel used in the
//     last lap - a crossing is found by the lap distance wrapping, not by the lap counter);
//   - the per-car strategy record (container + 0x46920) with a fuel and a virtual-energy per-lap tracker (strategy->0x28,
//     strategy->0x30): a short per-lap history, its index and count, and the per-lap values the estimate uses.
// This probe only reads. It writes those values to lap-probe.log at every save and restore, whenever the lap distance
// wraps, and whenever a tracker changes - to see which of them a restore leaves wrong, before restoring them.
// Offsets are for LMU V1.5 hotfix 2 (exe 1cfbeb12) only; on other builds it says so once and does nothing.
using System.Globalization;
using System.Text;
namespace InactiveReset.Core;

public sealed partial class CarStateService
{
    private const int StrategyInContainer = 0x46920, FuelTracker = 0x28, EnergyTracker = 0x30, TrackerBytes = 0xC0;
    private const int VehLineBlock = 0x1CF38, VehLineBytes = 0x18, VehFuel = 0x16580, VehEnergy = 0x165A8;
    private string? _estLastFuel, _estLastEnergy;
    private bool _estUnknownLogged;
    private double _estLastDist = double.NaN;

    private bool EstimateKnown()
    {
        if (_session.ExecutableSha256.StartsWith("1CFBEB12", StringComparison.OrdinalIgnoreCase)) return true;
        if (!_estUnknownLogged)
        {
            _estUnknownLogged = true;
            ProbeWrite($"{DateTime.Now:HH:mm:ss} estimate probe: not known for this LMU build ({_session.ExecutableSha256[..Math.Min(8, _session.ExecutableSha256.Length)]}) - off\n");
        }
        return false;
    }

    private byte[]? TryBytes(ulong address, int count)
    {
        if (address < 0x10000 || address > 0x7FFF_FFFF_FFFF) return null;
        var b = new byte[count];
        return _session.Memory.TryRead(address, b, out _) ? b : null;
    }

    private static string Floats(byte[] b, int from, int to)
    {
        var sb = new StringBuilder();
        for (int o = from; o + 4 <= to && o + 4 <= b.Length; o += 4)
        {
            float v = BitConverter.ToSingle(b, o);
            sb.Append(' ').Append(float.IsFinite(v) && Math.Abs(v) < 1e9 ? v.ToString("0.#####", CultureInfo.InvariantCulture) : "x");
        }
        return sb.ToString();
    }

    private static string Tracker(byte[] t) =>
        $"history{Floats(t, 0, 0x90)} | index {BitConverter.ToInt32(t, 0x90)} count {BitConverter.ToInt32(t, 0x94)} |" +
        $" 0x98..0xBC{Floats(t, 0x98, TrackerBytes)}";

    /// <summary>The strategy record and both trackers now; null pieces when not readable. LMU's container is the vehicle
    /// minus 8 in the code read; the app's container (from the offsets) is tried first, then that one.</summary>
    private (ulong Strategy, byte[]? StrategyBytes, byte[]? Fuel, byte[]? Energy) ReadTrackers(int slot, ulong vehicle)
    {
        var c = _session.Offsets.Containers;
        (ulong, byte[]?, byte[]?, byte[]?) best = (0, null, null, null);
        foreach (ulong container in new[] { c.ContainerAddress(_session.ModuleBase, slot), vehicle - 8 }.Distinct())
        {
            var p = TryBytes(container + StrategyInContainer, 8);
            ulong strategy = p == null ? 0 : BitConverter.ToUInt64(p, 0);
            var s = TryBytes(strategy, 0x190);
            if (s == null) { if (best.Item1 == 0) best = (strategy, null, null, null); continue; }
            ulong fuel = BitConverter.ToUInt64(s, FuelTracker), energy = BitConverter.ToUInt64(s, EnergyTracker);
            var f = TryBytes(fuel, TrackerBytes);
            var e = TryBytes(energy, TrackerBytes);
            if (f != null || e != null) return (strategy, s, f, e);
            best = (strategy, s, null, null);
        }
        return best;
    }

    /// <summary>Everything at once (a save, a restore, the lap distance wrapping).</summary>
    private void EstimateDump(string when)
    {
        if (!EstimateKnown()) return;
        try
        {
            var (vehicle, _) = Car();
            int slot = new LiveStateReader(_session).ResolveSlotIndex();
            var c = _session.Offsets.Containers;
            var sb = new StringBuilder($"{DateTime.Now:HH:mm:ss.f}    estimate {when}:");
            // the vehicle's own line bookkeeping, and fuel / VE there (to check the offsets against the telemetry)
            var v = TryBytes(vehicle + VehLineBlock, VehLineBytes);
            var f = TryBytes(vehicle + VehFuel, 8);
            var e = TryBytes(vehicle + VehEnergy, 8);
            var back = TryBytes(vehicle, 8);
            sb.Append($" vehicle delta 0x{c.VehicleDelta:X} back {(back != null && BitConverter.ToUInt64(back, 0) == vehicle - c.VehicleDelta ? "ok" : "differs")}");
            sb.Append($" | fuel {(f == null ? "?" : BitConverter.ToDouble(f, 0).ToString("0.000", CultureInfo.InvariantCulture))}");
            sb.Append($" ve {(e == null ? "?" : BitConverter.ToDouble(e, 0).ToString("0.0000", CultureInfo.InvariantCulture))}");
            sb.Append(v == null ? " | line ?" : $" | line 0x1CF38..0x1CF4C (dist prev at 0x1CF3C, fuel at line 0x1CF48, used 0x1CF4C):{Floats(v, 0, VehLineBytes)}");
            var (strategy, s, fuel, energy) = ReadTrackers(slot, vehicle);
            if (s == null) sb.Append($" | strategy not readable (0x{strategy:X})");
            else
                sb.Append($" | strategy 8/C{Floats(s, 0x8, 0x10)} 38/3C{Floats(s, 0x38, 0x40)} 178..188{Floats(s, 0x178, 0x18C)}");
            ProbeWrite(sb.Append('\n').ToString());
            if (fuel != null) ProbeWrite($"{DateTime.Now:HH:mm:ss.f}      fuel tracker: {Tracker(fuel)}\n");
            if (energy != null) ProbeWrite($"{DateTime.Now:HH:mm:ss.f}      VE tracker:   {Tracker(energy)}\n");
            _estLastFuel = fuel == null ? null : Convert.ToHexString(fuel);
            _estLastEnergy = energy == null ? null : Convert.ToHexString(energy);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { ProbeWrite($"{DateTime.Now:HH:mm:ss.f}    estimate {when}: not readable ({ex.Message})\n"); }
    }

    /// <summary>One probe step: the lap distance wrapped, or a tracker changed since the last look.</summary>
    private void EstimateStep(double lapDistance)
    {
        if (!EstimateKnown()) return;
        bool wrapped = double.IsFinite(_estLastDist) && _estLastDist > lapDistance + 200;
        _estLastDist = lapDistance;
        if (wrapped) { EstimateDump("lap distance wrapped (line crossed)"); return; }
        try
        {
            int slot = new LiveStateReader(_session).ResolveSlotIndex();
            var (vehicle, _) = Car();
            var (_, _, fuel, energy) = ReadTrackers(slot, vehicle);
            string? fh = fuel == null ? null : Convert.ToHexString(fuel), eh = energy == null ? null : Convert.ToHexString(energy);
            if (fh != _estLastFuel || eh != _estLastEnergy) EstimateDump("a tracker changed");
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { /* diagnostics only */ }
    }
}
