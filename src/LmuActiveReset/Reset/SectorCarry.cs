// LMU Active Reset - (c) 2026 anonymous developer.
using System.IO.MemoryMappedFiles;

namespace LmuActiveReset.Reset;

/// <summary>
/// v0.14.0: the checkpoint the Active Reset build of Sector's module carries across a car rebuild (pits / garage). The
/// module copies every saved checkpoint into the LMU process's section "Local\AR_SectorCarry_&lt;pid&gt;"
/// (third_party\sector-native\src\native\restore\sector_carry.h); the app arms it for one restore, the next module copy
/// adopts it and restores everything except the suspension joints. Header layout (128 bytes): magic u32 @0, version u32
/// @4, sequence i64 @8, ready i32 @16, armed i32 @20, armed_tick u64 @24, result u64 @32, detail u64 @40, pid u32 @48,
/// data size u64 @56, adoptions u64 @64, pit state: lap-count address u64 @72, state address u64 @80, result u64 @88,
/// detail u64 @96 (sector_pit::Result, restore\pit_state.h).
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
            if (view.ReadUInt32(0) != Magic || view.ReadUInt32(4) != LayoutVersion || view.ReadUInt32(48) != (uint)pid) return null;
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
                if (head.ReadUInt32(0) != Magic || head.ReadUInt32(4) != LayoutVersion || head.ReadUInt32(48) != (uint)pid) return null;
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

    /// <summary>v0.15.6: the layout version this app's module writes (sector_carry.h "version").</summary>
    public const uint LayoutVersion = 5;

    /// <summary>v0.15.6: the carried checkpoint's bytes (sector_carry::Data) and its sequence, when complete.</summary>
    public static (long Sequence, byte[] Data)? ReadData(int pid)
    {
        if (!OperatingSystem.IsWindows() || pid <= 0) return null;
        try
        {
            using var map = MemoryMappedFile.OpenExisting(Name(pid), MemoryMappedFileRights.Read);
            long size, seq;
            using (var head = map.CreateViewAccessor(0, 128, MemoryMappedFileAccess.Read))
            {
                if (head.ReadUInt32(0) != Magic || head.ReadUInt32(4) != LayoutVersion || head.ReadUInt32(48) != (uint)pid ||
                    head.ReadInt32(16) != 1) return null;
                size = head.ReadInt64(56);
                seq = head.ReadInt64(8);
            }
            if (size <= 0 || size > 64L * 1024 * 1024) return null;
            var data = new byte[size];
            using (var v = map.CreateViewAccessor(128, size, MemoryMappedFileAccess.Read)) v.ReadArray(0, data, 0, data.Length);
            using (var head = map.CreateViewAccessor(0, 128, MemoryMappedFileAccess.Read))
                if (head.ReadInt64(8) != seq || head.ReadInt32(16) != 1) return null;     // a save wrote it meanwhile
            return (seq, data);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return null; }
    }

    private static readonly List<MemoryMappedFile> Created = new();

    /// <summary>v0.15.6: puts a kept checkpoint (sector_carry::Data of this module layout) into LMU's carry section, so the
    /// next armed restore adopts it like a checkpoint from before the pits. Creates the section when the module has not yet
    /// (kept open by the app, with room for the module's own layout). Returns its sequence, or null with a reason.</summary>
    public static long? Load(int pid, byte[] data, out string why)
    {
        why = "";
        if (!OperatingSystem.IsWindows() || pid <= 0) { why = "LMU is not running"; return null; }
        try
        {
            MemoryMappedFile map;
            bool created = false;
            try { map = MemoryMappedFile.OpenExisting(Name(pid), MemoryMappedFileRights.ReadWrite); }
            catch (FileNotFoundException)
            {
                map = MemoryMappedFile.CreateOrOpen(Name(pid), 128 + data.Length + 4L * 1024 * 1024, MemoryMappedFileAccess.ReadWrite);
                created = true;
            }
            try
            {
                using var head = map.CreateViewAccessor(0, 128, MemoryMappedFileAccess.ReadWrite);
                bool ours = head.ReadUInt32(0) == Magic && head.ReadUInt32(48) == (uint)pid;
                if (ours && (head.ReadUInt32(4) != LayoutVersion || head.ReadInt64(56) != data.Length))
                {
                    why = "it was kept with another version of the app's Sector module";
                    return null;
                }
                long seq = (ours ? head.ReadInt64(8) : 0) + 1;
                head.Write(20, 0);                       // not armed
                head.Write(16, 0);                       // not complete while it is written
                using (var v = map.CreateViewAccessor(128, data.Length, MemoryMappedFileAccess.ReadWrite)) v.WriteArray(0, data, 0, data.Length);
                head.Write(56, (ulong)data.Length);
                head.Write(48, (uint)pid);
                head.Write(4, LayoutVersion);
                head.Write(0, Magic);
                head.Write(8, seq);
                head.Write(32, 0UL);
                head.Write(40, 0UL);
                head.Write(16, 1);
                if (created) { lock (Created) Created.Add(map); map = null!; }   // must outlive this call until the module opens it
                return seq;
            }
            finally { map?.Dispose(); }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            why = "LMU's memory section could not be written (" + e.Message + ")";
            return null;
        }
    }

    /// <summary>Arms one restore of the carried checkpoint (the module accepts it for 15 s).</summary>
    /// <param name="pitCount">v0.23.1: where LMU's lap-count state is (proves the car), 0 = leave the pit state alone.</param>
    /// <param name="pitState">Where LMU's pit state of the car is, 0 = leave it alone.</param>
    public static bool Arm(int pid, long sequence, ulong pitCount = 0, ulong pitState = 0) => With(pid, v =>
    {
        if (v.ReadInt32(16) != 1 || v.ReadInt64(8) != sequence) return null;
        v.Write(72, pitCount);
        v.Write(80, pitState);
        v.Write(88, 0UL);
        v.Write(96, 0UL);
        v.Write(32, 0UL);
        v.Write(40, 0UL);
        v.Write(24, (ulong)Environment.TickCount64);
        v.Write(20, 1);
        return new object();
    }) != null;

    public static void Disarm(int pid) => With(pid, v => { v.Write(20, 0); return new object(); });

    /// <summary>v0.23.1: what the module did with LMU's "in the pits" state (sector_pit::Result), in plain words.</summary>
    public static string PitText(int pid)
    {
        string text = "not known";
        With(pid, v =>
        {
            ulong detail = v.ReadUInt64(96);
            string was = $"state {detail & 0xff}, flag {detail >> 8 & 0xff}";
            text = v.ReadUInt64(88) switch
            {
                0 => "not looked at",
                1 => "left alone",
                2 => "was already clear",
                3 => $"cleared with the restore (was {was})",
                4 => "left alone: the place found does not belong to this car",
                5 => $"left alone: unexpected values ({was})",
                6 => "left alone: not readable",
                _ => "left alone",
            };
            return new object();
        });
        return text;
    }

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
        40 => $"Sector's preparation refused it ({PrepareText(detail)})",
        41 => $"the car's configuration differs: {ConfigText(detail)}",
        50 => detail switch { 2 => "the aero setup differs (wing / radiator)", 3 => "contacts or lap state not ready", 4 => "the tyre contact settings differ", 1 => "the tyre model could not be planned", _ => $"planning refused ({detail})" },
        60 => $"the rebuilt car could not be read (cause {detail})",
        _ => $"result {result} ({detail})",
    };

    /// <summary>v0.15.8: the stage of Sector's preparation that refused (900s), or an engine check number.</summary>
    private static string PrepareText(ulong d) => d switch
    {
        901 => "check 901: the checkpoint itself",
        902 => "check 902: the rebuilt car's state",
        903 => "check 903: taken as a new checkpoint (clock or configuration went back)",
        904 => "check 904: planning",
        905 => "check 905: binding",
        906 => "check 906: the car changed while preparing",
        911 => "check 911: tyre thermal history",
        912 => "check 912: wheel phase",
        913 => "check 913: brakes",
        914 => "check 914: driveline cache",
        915 => "check 915: driveline outputs",
        916 => "check 916: powertrain control",
        917 => "check 917: gear shift timing",
        _ => $"check {d}",
    };
}
