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

    /// <summary>v0.19.12: a copy of a tracker without the "laps" that used next to nothing - crossings right after a
    /// restore, kept from before this fix or from a history that could not be put back - and with the average the
    /// estimate uses worked out again over the laps that are left (LMU: the mean of the set entries of the 3-lap ring).
    /// A lap counts as next to nothing below 0.2 % of the tank (or VE) or a quarter of the biggest lap in the ring.</summary>
    public static (byte[] Clean, int Dropped) Clean(byte[] tracker)
    {
        var t = (byte[])tracker.Clone();
        float F(int i) => BitConverter.ToSingle(t, i * 4);
        void Set(int i, float v) => BitConverter.TryWriteBytes(t.AsSpan(i * 4, 4), v);
        float max = 0;
        for (int i = 30; i <= 32; i++) max = Math.Max(max, F(i));
        int dropped = 0;
        for (int i = 30; i <= 32; i++)
        {
            float v = F(i);
            if (v <= 0 || (v >= 0.002f && v >= 0.25f * max)) continue;
            Set(i, -1f);
            if (F(i + 3) == v) Set(i + 3, -1f);                  // the second ring holds the same laps
            dropped++;
        }
        if (dropped == 0) return (t, 0);
        float sum = 0; int n = 0;
        for (int i = 30; i <= 32; i++) if (F(i) > 0) { sum += F(i); n++; }
        // v0.20.2: no lap left in the ring - the older laps LMU keeps in the second ring stand in for the average
        if (n == 0)
            for (int i = 33; i <= 35; i++) if (F(i) >= 0.002f) { sum += F(i); n++; }
        float avg = n > 0 ? sum / n : 0f;
        BitConverter.TryWriteBytes(t.AsSpan(0xA0, 4), avg);
        BitConverter.TryWriteBytes(t.AsSpan(0xA4, 4), n > 0 ? avg : -1f);
        float last = BitConverter.ToSingle(t, 0x98);
        if (last > 0 && (last < 0.002f || last < 0.25f * max)) BitConverter.TryWriteBytes(t.AsSpan(0x98, 4), n > 0 ? avg : -1f);
        return (t, dropped);
    }

    /// <summary>v0.20.2: the fuel tracker and its crossing number now (null when not readable), to see a crossing happen.</summary>
    public static (ulong Tracker, int Crossing)? Crossing(GameSession session)
    {
        if (!Known(session)) return null;
        var (_, fuelAt, _) = Pointers(session);
        var fuel = Block(session, fuelAt);
        return fuel == null ? null : (fuelAt, BitConverter.ToInt32(fuel, Index));
    }

    /// <summary>
    /// v0.20.2: right after a crossing that followed a restore: takes the "lap" that used next to nothing out of LMU's
    /// live trackers again (see Clean). This also covers a checkpoint saved without a history (before LMU's first
    /// crossing, when its trackers don't exist yet), which therefore can't be put back: the car then crosses the line
    /// with the checkpoint's fuel, LMU counts a lap of almost no use and the laps-left estimate jumps to tens of laps.
    /// Returns what was done, or null when there was nothing to clean.
    /// </summary>
    public static string? Repair(GameSession session)
    {
        if (!session.Memory.CanWrite || !Known(session)) return null;
        var (_, fuelAt, energyAt) = Pointers(session);
        var fuel = Block(session, fuelAt);
        var energy = Block(session, energyAt);
        if (fuel == null || energy == null) return null;
        var (fuelClean, fd) = Clean(fuel);
        var (energyClean, ed) = Clean(energy);
        if (fd + ed == 0) return null;
        if (fd > 0) session.Memory.WriteVerified(fuelAt, fuelClean);
        if (ed > 0) session.Memory.WriteVerified(energyAt, energyClean);
        return $"fuel/VE lap history: left out {fd} fuel and {ed} VE lap{(fd + ed == 1 ? "" : "s")} that used next to nothing after the restore " +
               $"(fuel per lap {Avg(fuel)} -> {Avg(fuelClean)}, VE per lap {Avg(energy)} -> {Avg(energyClean)})";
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
        // v0.19.12: never put back "laps" that used next to nothing (a checkpoint saved while they were in the history)
        var (fuelMark, fuelDropped) = Clean(mark.Fuel);
        var (energyMark, energyDropped) = Clean(mark.Energy);
        string cleaned = fuelDropped + energyDropped == 0 ? ""
            : $" (left out {fuelDropped} fuel and {energyDropped} VE lap{(fuelDropped + energyDropped == 1 ? "" : "s")} that used next to nothing)";
        if (fuel.AsSpan().SequenceEqual(fuelMark) && energy.AsSpan().SequenceEqual(energyMark))
            return "fuel/VE lap history unchanged since the save";
        session.Memory.WriteVerified(fuelAt, fuelMark);
        session.Memory.WriteVerified(energyAt, energyMark);
        return $"fuel/VE lap history put back{(rebuilt ? " (into the history LMU made new when it rebuilt the car)" : "")}{cleaned}: crossings {BitConverter.ToInt32(fuel, Index)} -> {BitConverter.ToInt32(fuelMark, Index)}, " +
               $"fuel per lap {Avg(fuel)} -> {Avg(fuelMark)}, VE per lap {Avg(energy)} -> {Avg(energyMark)}";
    }
}
