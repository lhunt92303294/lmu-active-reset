// LMU Active Reset - (c) 2026 anonymous developer.
using System.IO.MemoryMappedFiles;

namespace LmuActiveReset.Reset;

/// <summary>
/// v0.14.0: the checkpoint the Active Reset build of Sector's module carries across a car rebuild (pits / garage). The
/// module copies every saved checkpoint into the LMU process's section "Local\AR_SectorCarry_&lt;pid&gt;"
/// (third_party\sector-native\src\native\restore\sector_carry.h); the app arms it for one restore, the next module copy
/// adopts it and restores everything except the suspension joints. Header layout (128 bytes): magic u32 @0, version u32
/// @4, sequence i64 @8, ready i32 @16, armed i32 @20, armed_tick u64 @24, result u64 @32, detail u64 @40, pid u32 @48,
/// data size u64 @56, adoptions u64 @64.
/// </summary>
public static class SectorCarry
{
    private const uint Magic = 0x59524341;

    public sealed record State(long Sequence, bool Ready, ulong Result, ulong Detail, ulong Adoptions);

    private static string Name(int pid) => $"Local\\AR_SectorCarry_{pid}";

    private static T? With<T>(int pid, Func<MemoryMappedViewAccessor, T?> body) where T : class
    {
        if (!OperatingSystem.IsWindows() || pid <= 0) return null;
        try
        {
            using var map = MemoryMappedFile.OpenExisting(Name(pid), MemoryMappedFileRights.ReadWrite);
            using var view = map.CreateViewAccessor(0, 128, MemoryMappedFileAccess.ReadWrite);
            if (view.ReadUInt32(0) != Magic || view.ReadUInt32(4) != 5 || view.ReadUInt32(48) != (uint)pid) return null;
            return body(view);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or FileNotFoundException or ArgumentException) { return null; }
    }

    /// <summary>The section's state, or null when the module (the Active Reset build) has not created it.</summary>
    public static State? Read(int pid) => With(pid, v => new State(v.ReadInt64(8), v.ReadInt32(16) == 1, v.ReadUInt64(32), v.ReadUInt64(40), v.ReadUInt64(64)));

    /// <summary>v0.14.7: what the module compared at the last adoption (sector_carry::Diag, after the header and the data).</summary>
    public sealed record Diag(ulong ConfigDiff, bool AeroChanged, double[] DiscSaved, double[] DiscNow, double[] Term4b8Saved,
                              double[] Term4b8Now, double[] RimSaved, double[] RimNow, double[] PressureSaved, double[] PressureNow);

    public static Diag? ReadDiag(int pid)
    {
        if (!OperatingSystem.IsWindows() || pid <= 0) return null;
        try
        {
            using var map = MemoryMappedFile.OpenExisting(Name(pid), MemoryMappedFileRights.Read);
            long dataSize;
            using (var head = map.CreateViewAccessor(0, 128, MemoryMappedFileAccess.Read))
            {
                if (head.ReadUInt32(0) != Magic || head.ReadUInt32(4) != 5 || head.ReadUInt32(48) != (uint)pid) return null;
                dataSize = head.ReadInt64(56);
            }
            using var v = map.CreateViewAccessor(128 + dataSize, 16 + 8 * 4 * 8, MemoryMappedFileAccess.Read);
            double[] Four(long at) { var a = new double[4]; for (int i = 0; i < 4; i++) a[i] = v.ReadDouble(at + 8 * i); return a; }
            return new Diag(v.ReadUInt64(0), v.ReadUInt64(8) != 0, Four(16), Four(48), Four(80), Four(112), Four(144), Four(176), Four(208), Four(240));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return null; }
    }

    /// <summary>The parts of the car's configuration that differ (sector_carry::Diag config_diff bits).</summary>
    public static string ConfigText(ulong bits)
    {
        if (bits == 0) return "none";
        var names = new[] { "fuel type", "engine", "wheel inertia (base)", "wheel inertia (factor)", "engine channels",
                            "powertrain control tables", "gear count", "shift timing" };
        return string.Join(", ", names.Where((_, i) => (bits & (1UL << i)) != 0));
    }

    /// <summary>Arms one restore of the carried checkpoint (the module accepts it for 15 s).</summary>
    public static bool Arm(int pid, long sequence) => With(pid, v =>
    {
        if (v.ReadInt32(16) != 1 || v.ReadInt64(8) != sequence) return null;
        v.Write(32, 0UL);
        v.Write(40, 0UL);
        v.Write(24, (ulong)Environment.TickCount64);
        v.Write(20, 1);
        return new object();
    }) != null;

    public static void Disarm(int pid) => With(pid, v => { v.Write(20, 0); return new object(); });

    /// <summary>Plain words for the module's result (sector_carry::Result).</summary>
    public static string Describe(ulong result, ulong detail) => result switch
    {
        0 => "the module did not try (no restore request reached it)",
        1 => "taken over, then refused while planning",
        2 => $"planned ({detail} values)",
        10 => "not armed when the module looked",
        11 => "armed too long ago",
        20 => detail switch { 1 => "a wheel is detached", 2 => "a tyre is flat", 3 => "the aero setup changed and the car's aero is damaged", _ => $"a wheel is deformed (wheel {detail - 10})" },
        30 => $"the tyres differ from the checkpoint ({new[] { "FL", "FR", "RL", "RR" }[(int)Math.Min(detail, 3)]}: another compound or tyre model)",
        40 => $"Sector's preparation refused it (check {detail})",
        41 => $"the car's configuration differs: {ConfigText(detail)}",
        50 => detail switch { 2 => "the aero setup differs (wing / radiator)", 3 => "contacts or lap state not ready", 4 => "the tyre contact settings differ", 1 => "the tyre model could not be planned", _ => $"planning refused ({detail})" },
        60 => $"the rebuilt car could not be read (cause {detail})",
        _ => $"result {result} ({detail})",
    };
}
