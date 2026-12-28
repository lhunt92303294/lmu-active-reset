// Active Reset patches 24-25 (v0.11.1-v0.11.3): LMU's lap count after a restore.
//
// After a restore to before the start/finish line, crossing the line again made LMU count the same lap again (an untimed
// lap in the standings, and a lap that "used" no fuel or virtual energy in LMU's lap history, which spoiled its laps-left
// estimate). Neither reset engine puts the game's lap number back. The lap the checkpoint was saved on is kept with it;
// after a restore the lap number goes back to that lap, and the lap start moves so the time into the lap is what it was
// at the save. LMU then overwrites the same lap history entry instead of adding a new one.
// (v0.11.1-v0.11.2 had a read-only lap probe here that found this; v0.11.3 keeps only the fix and its log.)
using System.Globalization;
using System.Runtime.InteropServices;
namespace InactiveReset.Core;

/// <summary>The player's lap state as LMU reports it (VehicleScoringInfoV01 of the rF2-style SDK header).</summary>
public sealed record LapScoring(
    double CurrentEt, int TotalLaps, int Sector, double LapStartEt, double TimeIntoLap, double LastLapTime, double BestLapTime,
    int CountLapFlag, bool InPits, int Pitstops, double LapDistance);

public sealed partial class SharedMemoryReader
{
    // VehicleScoringInfoV01 (#pragma pack 4): fields after the ones in shared-memory.json (mTotalLaps 100, mIsPlayer 196)
    private const int VehTotalLaps = 100, VehSector = 102, VehBestLap = 144, VehLastLap = 168, VehPitstops = 192, VehInPits = 198,
        VehLapStartEt = 256, VehTimeIntoLap = 464, VehCountLapFlag = 506;

    private int? _currentEt;          // v0.19.15: looked up in the layout once

    /// <summary>The player's lap state from the scoring part of the shared memory, or null without a player car.</summary>
    public LapScoring? ReadLapScoring()
    {
        lock (_readLock)
        {
            ObjectDisposedException.ThrowIf(_view == 0, this);
            CopyPlayerParts(telemetry: false);            // v0.19.15: only the parts read here
            if (ReadByte(_offsets.PlayerHasVehicle) == 0) return null;
            int currentEt = _currentEt ??= _offsets.Layout.GetProperty("scoringInfo").GetProperty("mCurrentET").GetInt32();
            var count = Math.Clamp(ReadInt32(_offsets.ScoringInfo + _offsets.NumVehicles), 0, 104);
            for (var i = 0; i < count; i++)
            {
                var e = _offsets.VehScoringInfo + i * _offsets.VehScoringInfoStride;
                if (ReadByte(e + _offsets.VehIsPlayer) == 0) continue;
                return new LapScoring(
                    CurrentEt: ReadDouble(_offsets.ScoringInfo + currentEt),
                    TotalLaps: (short)(ReadInt32(e + VehTotalLaps) & 0xFFFF),
                    Sector: (sbyte)ReadByte(e + VehSector),
                    LapStartEt: ReadDouble(e + VehLapStartEt),
                    TimeIntoLap: ReadDouble(e + VehTimeIntoLap),
                    LastLapTime: ReadDouble(e + VehLastLap),
                    BestLapTime: ReadDouble(e + VehBestLap),
                    CountLapFlag: ReadByte(e + VehCountLapFlag),
                    InPits: ReadByte(e + VehInPits) != 0,
                    Pitstops: (short)(ReadInt32(e + VehPitstops) & 0xFFFF),
                    LapDistance: ReadDouble(e + _offsets.VehLapDist));
            }
            return null;
        }
    }
}

public sealed partial class CarStateService
{
    /// <summary>One line per lap count correction (part of the Copy log).</summary>
    public string LapLogFile => Path.Combine(_directory, "lap-count.log");

    private void LapWrite(string text)
    {
        try
        {
            Directory.CreateDirectory(_directory);
            if (File.Exists(LapLogFile) && new FileInfo(LapLogFile).Length > 200_000) File.Delete(LapLogFile);
            File.AppendAllText(LapLogFile, text);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* diagnostics only */ }
    }

    /// <summary>A line for the lap count log.</summary>
    public void LapNote(string text)
    {
        lock (_lock)
        {
            LapWrite($"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {text}\n");
            ProbeWrite($"{DateTime.Now:HH:mm:ss.f} >> {text}\n");          // v0.11.7: also in the lap probe, in order
        }
    }

    /// <summary>v0.19.9: LMU's fuel / VE lap history now (for the checkpoint), or null (the reason is logged).</summary>
    public LapHistoryMark? ReadLapHistory()
    {
        lock (_lock)
        {
            try
            {
                var (mark, why) = LapHistory.Read(_session, _telemetry);
                if (mark == null) LapWrite($"{DateTime.Now:yyyy-MM-dd HH:mm:ss} fuel/VE lap history at the save: {why}\n");
                return mark;
            }
            catch (Exception e) when (e is not OutOfMemoryException) { LapWrite($"{DateTime.Now:yyyy-MM-dd HH:mm:ss} fuel/VE lap history at the save not readable: {e.Message}\n"); return null; }
        }
    }

    /// <summary>The game's lap now (for the checkpoint), or null.</summary>
    public LapMark? ReadLapMark()
    {
        lock (_lock)
        {
            try { return LapFix.Read(_session, _telemetry); }
            catch (Exception e) when (e is not OutOfMemoryException) { LapWrite($"{DateTime.Now:yyyy-MM-dd HH:mm:ss} lap at the save not readable: {e.Message}\n"); return null; }
        }
    }
}

/// <summary>The game's lap at the moment a checkpoint was saved.</summary>
public sealed record LapMark(int LapNumber, double LapStartEt, double Et, string Vehicle, double LapDistance, bool? InPits = null);

public static class LapFix
{
    /// <summary>The player's lap now, or null when it can't be read on this LMU build.</summary>
    public static LapMark? Read(GameSession session, SharedMemoryReader sdk)
    {
        var scoring = sdk.ReadLapScoring();
        var car = sdk.ReadCar();
        if (scoring == null || car == null) return null;
        var slot = new LiveStateReader(session).ResolveSlotIndex();
        var game = new LapValidityController(session).Read(slot);
        return new LapMark(game.LapNumber, game.LapStartEt, scoring.CurrentEt, car.VehicleName, scoring.LapDistance, game.PitFlag);
    }

    /// <summary>What LapFix.Before changed, to put it back when the restore does not happen.</summary>
    public sealed record LapUndo(ulong LapAddress, ulong StartAddress, int Lap, double Start);

    /// <summary>Active Reset patch 32 (v0.15.7): before a position restore, the lap number goes back to the checkpoint's lap
    /// (and the time into the lap with it). A position restore takes about 2 s, and a checkpoint just before the
    /// start/finish line is often across it by the time the restore is done. Lowering the lap number after LMU started a
    /// new lap leaves LMU's own record of that lap with an old start: its lap timer then jumped to many minutes. Done
    /// before the restore, LMU starts the next lap itself when the car crosses the line. Returns what was done.</summary>
    public static (string Text, LapUndo? Undo) Before(GameSession session, SharedMemoryReader sdk, LapMark mark)
    {
        if (!session.Memory.CanWrite) throw new MemoryAccessException("this session was attached read-only");
        var now = Read(session, sdk) ?? throw new GateException("no player car");
        if (now.Vehicle != mark.Vehicle) return ("lap count before the restore: left as it is (another car than at the save)", null);
        if (now.LapNumber <= mark.LapNumber || now.LapNumber - mark.LapNumber > 50)
            return ($"lap count before the restore: left as it is (lap {now.LapNumber} now, {mark.LapNumber} at the save)", null);
        double start = now.Et - (mark.Et - mark.LapStartEt);
        if (mark.LapStartEt <= 0 || !double.IsFinite(start) || start < 0) start = now.LapStartEt;
        var slot = new LiveStateReader(session).ResolveSlotIndex();
        ulong lapAt = session.Offsets.Containers.FieldAddress(session.ModuleBase, slot, "lapNumber");
        ulong startAt = session.Offsets.Containers.FieldAddress(session.ModuleBase, slot, "lapStartEt");
        var undo = new LapUndo(lapAt, startAt, now.LapNumber, now.LapStartEt);
        session.Memory.WriteVerified(lapAt, BitConverter.GetBytes(mark.LapNumber));
        session.Memory.WriteVerified(startAt, BitConverter.GetBytes(start));
        return ($"lap count put back before the restore: lap {now.LapNumber} -> {mark.LapNumber}, lap start " +
                $"{now.LapStartEt.ToString("0.00", CultureInfo.InvariantCulture)} -> {start.ToString("0.00", CultureInfo.InvariantCulture)}", undo);
    }

    /// <summary>The restore did not happen: LMU's lap number and lap start as they were before LapFix.Before.</summary>
    public static void Undo(GameSession session, LapUndo undo)
    {
        session.Memory.WriteVerified(undo.LapAddress, BitConverter.GetBytes(undo.Lap));
        session.Memory.WriteVerified(undo.StartAddress, BitConverter.GetBytes(undo.Start));
    }

    /// <summary>Put the lap number back to the checkpoint's lap and keep the time into the lap. Returns what was done.</summary>
    public static string Apply(GameSession session, SharedMemoryReader sdk, LapMark mark)
    {
        if (!session.Memory.CanWrite) throw new MemoryAccessException("this session was attached read-only");
        var now = Read(session, sdk) ?? throw new GateException("no player car");
        if (now.Vehicle != mark.Vehicle) return "lap count left as it is (another car than at the save)";
        if (now.LapNumber < mark.LapNumber || now.LapNumber - mark.LapNumber > 50)
            return $"lap count left as it is (lap {now.LapNumber} now, {mark.LapNumber} at the save - another session?)";
        // the exact restore reports its restore a moment late: if the car crossed the line since, that lap is real
        int target = mark.LapNumber;
        double start = now.Et - (mark.Et - mark.LapStartEt);
        if (mark.LapDistance - now.LapDistance > 500) { target = mark.LapNumber + 1; start = now.LapStartEt; }
        if (now.LapNumber < target) return $"lap count left as it is (lap {now.LapNumber})";
        if (mark.LapStartEt <= 0 || !double.IsFinite(start) || start < 0) start = now.LapStartEt;   // no lap started yet at the save
        var slot = new LiveStateReader(session).ResolveSlotIndex();
        ulong Address(string field) => session.Offsets.Containers.FieldAddress(session.ModuleBase, slot, field);
        bool lapChanged = now.LapNumber != target;
        if (lapChanged) session.Memory.WriteVerified(Address("lapNumber"), BitConverter.GetBytes(target));
        if (Math.Abs(start - now.LapStartEt) > 0.001) session.Memory.WriteVerified(Address("lapStartEt"), BitConverter.GetBytes(start));
        return (lapChanged ? $"lap count put back: lap {now.LapNumber} -> {target}" : $"lap count unchanged (lap {target})") +
               $", lap start {now.LapStartEt.ToString("0.00", CultureInfo.InvariantCulture)} -> {start.ToString("0.00", CultureInfo.InvariantCulture)}";
    }
}
