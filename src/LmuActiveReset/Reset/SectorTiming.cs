// LMU Active Reset - (c) 2026 anonymous developer.
using System.IO.MemoryMappedFiles;

namespace LmuActiveReset.Reset;

/// <summary>
/// v0.22.8: how long the last save, preparation and restore of the exact engine held LMU's physics (milliseconds), written
/// by the app's build of Sector's module into "Local\AR_ResetTiming_&lt;pid&gt;" (reset_timing.h). Diagnostics only.
/// </summary>
public static class SectorTiming
{
    private const uint Magic = 0x4D495441;

    public sealed record State(long Sequence, bool Fast, double SaveMs, double PrepareMs, double RestoreMs, double RestoreWriteMs, long Fields);

    /// <summary>The last times, or null when the module (Sector's original one) doesn't write them.</summary>
    public static State? Read(int pid)
    {
        if (!OperatingSystem.IsWindows() || pid <= 0) return null;
        try
        {
            using var map = MemoryMappedFile.OpenExisting($"Local\\AR_ResetTiming_{pid}", MemoryMappedFileRights.Read);
            using var v = map.CreateViewAccessor(0, 128, MemoryMappedFileAccess.Read);
            if (v.ReadUInt32(0) != Magic || v.ReadUInt32(4) != 1) return null;
            for (int i = 0; i < 5; i++)
            {
                long before = v.ReadInt64(8);
                var s = new State(before, v.ReadUInt64(16) == 1, v.ReadDouble(24), v.ReadDouble(32), v.ReadDouble(40), v.ReadDouble(48), v.ReadInt64(56));
                if ((before & 1) == 0 && v.ReadInt64(8) == before) return s;
                Thread.Sleep(1);
            }
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return null; }
    }
}
