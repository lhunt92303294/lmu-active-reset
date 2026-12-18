// Active Reset patch 37 (v0.19.9): LMU's fuel / virtual-energy lap history put back after a restore.
//
// LMU's laps-left estimate divides by an average of the last laps' use, which it keeps per car in two trackers (fuel and
// virtual energy) of the car's strategy record (container + 0x46920, trackers at +0x28 / +0x30):
//   +0x00..+0x74  the fuel (or VE) level, as a fraction, at each crossing of the line (30 floats, by crossing number)
//   +0x78..+0x8C  the use of the last 3 laps (two rings of 3 floats)
//   +0x90 / +0x94 crossing number / count, +0x98 last lap's use, +0xA0 / +0xA4 the average the estimate uses
// A crossing is found by the lap distance wrapping, not by the lap count. After a restore to before the line, every
// crossing adds a "lap" that used next to nothing (the level is back to the checkpoint's), the 3-lap average drops and
// the estimate shows far too many laps until three real laps have pushed it out (seen in lap-probe.log of 0.19.8).
// So the app keeps both trackers (bytes 0x00..0xA8) with each checkpoint and writes them back after every restore,
// whatever the lap count setting is: the next crossing then counts the lap from the checkpoint's lap start, as LMU's
// own lap timing does. Offsets are for LMU V1.5 hotfix 2 (exe 1cfbeb12), read from its code and checked live; on other
// builds nothing is kept or written.
// v0.19.11: also after LMU rebuilt the car since the save (a restore from before the pits) - LMU then has new trackers,
// which started over and counted every crossing after a restore as a lap (VE twice the fuel's laps on the Cadillac).
using System.Globalization;
namespace InactiveReset.Core;

/// <summary>Both trackers at the moment a checkpoint was saved.</summary>
public sealed record LapHistoryMark(ulong Strategy, ulong FuelTracker, ulong EnergyTracker, byte[] Fuel, byte[] Energy,
                                    string Vehicle, double LapDistance, double Et = 0, int LapNumber = 0);

public static class LapHistory
{
    private const int StrategyInContainer = 0x46920, FuelAt = 0x28, EnergyAt = 0x30, Bytes = 0xA8, Index = 0x90;

    /// <summary>The LMU builds whose tracker layout is known (from the code and a live check).</summary>
    public static bool Known(GameSession session) =>
        session.ExecutableSha256.StartsWith("1CFBEB12", StringComparison.OrdinalIgnoreCase);

    private static ulong Ptr(GameSession s, ulong at)
    {
        if (at < 0x10000 || at > 0x7FFF_FFFF_FFFF) return 0;
        var b = new byte[8];
        return s.Memory.TryRead(at, b, out _) ? BitConverter.ToUInt64(b, 0) : 0;
    }

    private static byte[]? Block(GameSession s, ulong at)
    {
        if (at < 0x10000 || at > 0x7FFF_FFFF_FFFF) return null;
        var b = new byte[Bytes];
        if (!s.Memory.TryRead(at, b, out _)) return null;
        int index = BitConverter.ToInt32(b, Index);
        if (index < 0 || index > 29) return null;                       // not a tracker as known
        for (int o = 0; o < 0x90; o += 4)
        {
            float v = BitConverter.ToSingle(b, o);
            if (!float.IsFinite(v) || v < -1.5f || v > 1.5f) return null;   // levels and uses are fractions (-1 = none yet)
        }
        return b;
    }

    private static (ulong Strategy, ulong Fuel, ulong Energy) Pointers(GameSession s)
    {
        int slot = new LiveStateReader(s).ResolveSlotIndex();
        ulong strategy = Ptr(s, s.Offsets.Containers.ContainerAddress(s.ModuleBase, slot) + StrategyInContainer);
        if (strategy == 0) return (0, 0, 0);
        return (strategy, Ptr(s, strategy + FuelAt), Ptr(s, strategy + EnergyAt));
    }

    /// <summary>Both trackers now, or null with why.</summary>
    public static (LapHistoryMark? Mark, string Why) Read(GameSession session, SharedMemoryReader sdk)
    {
        if (!Known(session)) return (null, "not known for this LMU build");
        var car = sdk.ReadCar();
        var scoring = sdk.ReadLapScoring();
        if (car == null || scoring == null) return (null, "no player car");
        var (strategy, fuelAt, energyAt) = Pointers(session);
        var fuel = Block(session, fuelAt);
        var energy = Block(session, energyAt);
        if (fuel == null || energy == null) return (null, "LMU's lap history not readable");
        int lap = new LapValidityController(session).Read(new LiveStateReader(session).ResolveSlotIndex()).LapNumber;
        return (new LapHistoryMark(strategy, fuelAt, energyAt, fuel, energy, car.VehicleName, scoring.LapDistance,
                                   scoring.CurrentEt, lap), "");
    }

    private static string Avg(byte[] b) => BitConverter.ToSingle(b, 0xA0).ToString("0.#####", CultureInfo.InvariantCulture);

    /// <summary>After a restore: both trackers as they were at the save. Returns what was done.</summary>
    public static string Apply(GameSession session, SharedMemoryReader sdk, LapHistoryMark mark)
    {
        if (!session.Memory.CanWrite) throw new MemoryAccessException("this session was attached read-only");
        if (!Known(session)) return "fuel/VE lap history left as it is (not known for this LMU build)";
        var car = sdk.ReadCar();
        var scoring = sdk.ReadLapScoring();
        if (car == null || scoring == null) return "fuel/VE lap history left as it is (no player car)";
        if (car.VehicleName != mark.Vehicle) return "fuel/VE lap history left as it is (another car than at the save)";
        // v0.19.11: LMU makes new trackers when it rebuilds the car (garage, pit visit with the car reset) - the restore
        // "from before the pits" then still belongs in them. Another session is told by its clock and lap count instead.
        int lapNow = new LapValidityController(session).Read(new LiveStateReader(session).ResolveSlotIndex()).LapNumber;
        if (scoring.CurrentEt < mark.Et - 1 || lapNow < mark.LapNumber)
            return "fuel/VE lap history left as it is (another session than at the save)";
        var (strategy, fuelAt, energyAt) = Pointers(session);
        bool rebuilt = strategy != mark.Strategy || fuelAt != mark.FuelTracker || energyAt != mark.EnergyTracker;
        var fuel = Block(session, fuelAt);
        var energy = Block(session, energyAt);
        if (fuel == null || energy == null) return "fuel/VE lap history left as it is (not readable now)";
        // the exact restore reports a moment late: when the car is already across the line since, LMU counted that
        // crossing from the checkpoint's level already - putting the history back would lose the lap
        if (mark.LapDistance - scoring.LapDistance > 500)
            return "fuel/VE lap history left as it is (the car crossed the line right after the restore)";
        if (fuel.AsSpan().SequenceEqual(mark.Fuel) && energy.AsSpan().SequenceEqual(mark.Energy))
            return "fuel/VE lap history unchanged since the save";
        session.Memory.WriteVerified(fuelAt, mark.Fuel);
        session.Memory.WriteVerified(energyAt, mark.Energy);
        return $"fuel/VE lap history put back{(rebuilt ? " (into the history LMU made new when it rebuilt the car)" : "")}: crossings {BitConverter.ToInt32(fuel, Index)} -> {BitConverter.ToInt32(mark.Fuel, Index)}, " +
               $"fuel per lap {Avg(fuel)} -> {Avg(mark.Fuel)}, VE per lap {Avg(energy)} -> {Avg(mark.Energy)}";
    }
}
