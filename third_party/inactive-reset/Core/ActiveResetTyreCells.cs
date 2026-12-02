// Active Reset patch 30 (v0.12.5): the tyre's full thermal model, as Sector's exact restore keeps it.
//
// After the pits the tyre gas (patch 29) was restored but fell back within a second whenever the tyres had cooled in
// the pits (or were new): the position restore only put back part of the tyre's thermal model (its own node list), so
// the hot gas lost its heat to the parts that stayed cold. Sector's exact restore writes, for each tyre, 72 angular rows
// x 9 cells: seven tread nodes (layers, coefficients, tread history) and the inner and outer cell (layers, coefficients)
// - restore_thermal_plan.c / vehicle_state_reader.cpp of LMU Steam build 25661166. This copies exactly those fields, by
// row (not by address), so they also fit a rebuilt or new tyre model. Only where every pointer of the tyre's cell table
// is where Sector's reader expects it; otherwise nothing is taken or written.
namespace InactiveReset.Core;

internal sealed class TyreCells
{
    // v0.12.5 wrote whole blocks of the tread node pool inside the position restore's physics pause and put back contact
    // flags the restore had just cleared ("contact reset flag changed"): the reset failed and the force feedback went wild.
    // Since v0.12.7 only Sector's exact fields are written (Plan), only with the switch on (Restore -> Options), and only
    // the fields that share no memory with the position restore's tyre contact records (ContactCheck, every time).

    /// <summary>The position restore's tyre contact data for one wheel (DirectPosePlan): the contact object's cache end
    /// (8 bytes) and, in each of its records, the two contact flags (1 byte each) it resets.</summary>
    public sealed record Contact(ulong CacheEnd, ulong Records, int Count, ulong Stride, ulong Flag0, ulong Flag1)
    {
        /// <summary>True when [address, address + length) covers a contact flag or the cache end. One record more than
        /// now counts as well (LMU may add one during the pause).</summary>
        public bool Touches(ulong address, int length)
        {
            ulong end = address + (ulong)length;
            if (address < CacheEnd + 8 && CacheEnd < end) return true;
            if (Records == 0 || Stride == 0) return false;
            ulong listEnd = Records + (ulong)(Count + 1) * Stride;
            if (end <= Records || address >= listEnd) return false;
            ulong first = address <= Records ? 0 : (address - Records) / Stride;
            ulong last = (Math.Min(end, listEnd) - 1 - Records) / Stride;
            for (ulong i = first; i <= last; i++)
                foreach (var f in new[] { Flag0, Flag1 })
                {
                    ulong flag = Records + i * Stride + f;
                    if (flag >= address && flag < end) return true;
                }
            return false;
        }
    }

    /// <summary>v0.12.7: where the position restore's tyre contact data is for this wheel (contact object at physics +
    /// wheel * WheelStride + WheelTyre), with a line for the log. Null = the layout is not known here (nothing may be
    /// written then).</summary>
    public static (Contact? Contact, string Text) ContactRanges(GameSession game, ulong physics, int wheel, ulong thermalTyre)
    {
        try
        {
            var l = game.Offsets.Motion;
            if (l == null) return (null, "contact layout unknown on this LMU build");
            var m = game.Memory;
            ulong contact = m.ReadUInt64(physics + (ulong)wheel * l.WheelStride + l.WheelTyre);
            if (contact == 0) return (null, "no tyre contact object");
            int count = m.ReadInt32(contact + l.TyreCount);
            ulong records = m.ReadUInt64(contact + l.TyreRecords);
            if (count is < 0 or > 4096) return (null, $"contact record count {count}");
            if (l.TyreRecordStride == 0 || l.TyreFlag0 >= l.TyreRecordStride || l.TyreFlag1 >= l.TyreRecordStride) return (null, "contact layout not plausible");
            return (new Contact(contact + l.TyreCacheEnd, records, count, l.TyreRecordStride, l.TyreFlag0, l.TyreFlag1),
                $"contact object 0x{contact:X}{(contact == thermalTyre ? " (= the thermal tyre)" : "")}, {count} records at 0x{records:X} (stride 0x{l.TyreRecordStride:X}, flags +0x{l.TyreFlag0:X} / +0x{l.TyreFlag1:X})");
        }
        catch (Exception e) when (e is MemoryAccessException or GateException or KeyNotFoundException) { return (null, "contact layout not readable: " + e.Message); }
    }

    /// <summary>The fields that touch no contact flag and not the cache end, and how many were left out.</summary>
    public static (List<(ulong Address, byte[] Bytes)> Safe, int Touching) Separate(List<(ulong Address, byte[] Bytes)> fields, Contact contact)
    {
        var safe = new List<(ulong, byte[])>(fields.Count);
        int touching = 0;
        foreach (var f in fields)
            if (contact.Touches(f.Address, f.Bytes.Length)) touching++; else safe.Add(f);
        return (safe, touching);
    }

    private const ulong PoolOffset = 0x318, InnerOffset = 0xA10, OuterOffset = 0xA18, TableOffset = 0xA28, DescriptorOffset = 0x10;
    private const int DescriptorStride = 0x60, NodeStride = 0x110, Block = 7 * NodeStride, CellStride = 0x60, Rows = 72;
    private const int Layers = 40, Coefficients = 32;                 // 5 layers; 4 coefficients (LMU_THERMAL_COEFFICIENTS)
    private const int NodeBytes = Layers + 16 + Coefficients + 8;     // layers | tread history +0x28 (16) | coefficients | +0x100 (8)
    private const int CellBytes = Layers + Coefficients;
    public const int RowBytes = 7 * NodeBytes + 2 * CellBytes;
    public const int Size = Rows * RowBytes;

    /// <summary>72 rows of RowBytes, in Sector's canonical row order (sector * 9 + descriptor).</summary>
    public required byte[] Data { get; init; }

    private sealed record Map(ulong Pool, ulong Inner, ulong Outer, int[] Index);

    private static Map? Locate(ProcessMemory m, ulong tyre, out string why)
    {
        why = "";
        ulong pool = m.ReadUInt64(tyre + PoolOffset), inner = m.ReadUInt64(tyre + InnerOffset),
            outer = m.ReadUInt64(tyre + OuterOffset), table = m.ReadUInt64(tyre + TableOffset);
        foreach (var r in new[] { pool, inner, outer, table })
            if (r < 0x10000 || r >= 0x800000000000UL) { why = "a cell table is missing"; return null; }
        var index = new int[Rows];
        var seen = new HashSet<int>();
        for (int sector = 0; sector < 8; sector++)
        {
            var d = m.ReadBytes(tyre + DescriptorOffset + (ulong)(sector * DescriptorStride), 18);
            for (int j = 0; j < 9; j++)
            {
                int idx = BitConverter.ToUInt16(d, j * 2);
                if (idx >= 256 || !seen.Add(idx)) { why = "the cell rows are not as expected"; return null; }
                index[sector * 9 + j] = idx;
                // the row's nine cells: exactly the seven tread nodes and the inner and outer cell Sector expects
                var p = m.ReadBytes(table + (ulong)idx * 72, 72);
                var pointers = Enumerable.Range(0, 9).Select(k => BitConverter.ToUInt64(p, k * 8)).ToList();
                var expected = Enumerable.Range(0, 7).Select(k => pool + (ulong)(idx * Block + k * NodeStride))
                    .Append(inner + (ulong)(idx * CellStride)).Append(outer + (ulong)(idx * CellStride));
                if (expected.Any(e => pointers.Count(x => x == e) != 1)) { why = "the cell table does not match Sector's layout"; return null; }
            }
        }
        return new Map(pool, inner, outer, index);
    }

    /// <summary>A cell at this offset: five layer temperatures (K) and four finite coefficients at +0x40.</summary>
    private static bool Plausible(byte[] b, int at)
    {
        for (int i = 0; i < 5; i++)
        {
            double t = BitConverter.ToDouble(b, at + i * 8);
            if (!(t > 150 && t < 900)) return false;
        }
        for (int i = 0; i < 4; i++)
            if (!double.IsFinite(BitConverter.ToDouble(b, at + 0x40 + i * 8))) return false;
        return true;
    }

    private static (byte[] Pool, byte[] Inner, byte[] Outer) ReadBlocks(ProcessMemory m, Map map)
    {
        int count = map.Index.Max() + 1;
        return (m.ReadBytes(map.Pool, count * Block), m.ReadBytes(map.Inner, count * CellStride), m.ReadBytes(map.Outer, count * CellStride));
    }

    /// <summary>The tyre's thermal model now, or null (why) when its cells are not where Sector's reader expects them.</summary>
    public static TyreCells? Read(ProcessMemory m, ulong tyre, out string why)
    {
        try
        {
            var map = Locate(m, tyre, out why);
            if (map == null) return null;
            var (pool, inner, outer) = ReadBlocks(m, map);
            var data = new byte[Size];
            for (int row = 0; row < Rows; row++)
            {
                int idx = map.Index[row], o = row * RowBytes;
                for (int k = 0; k < 7; k++, o += NodeBytes)
                {
                    int n = idx * Block + k * NodeStride;
                    if (!Plausible(pool, n) || !double.IsFinite(BitConverter.ToDouble(pool, n + 0x100))) { why = "a tread node holds something else"; return null; }
                    Buffer.BlockCopy(pool, n, data, o, Layers);
                    Buffer.BlockCopy(pool, n + 0x28, data, o + Layers, 16);
                    Buffer.BlockCopy(pool, n + 0x40, data, o + Layers + 16, Coefficients);
                    Buffer.BlockCopy(pool, n + 0x100, data, o + Layers + 16 + Coefficients, 8);
                }
                foreach (var cells in new[] { inner, outer })
                {
                    int c = idx * CellStride;
                    if (!Plausible(cells, c)) { why = "an inner / outer cell holds something else"; return null; }
                    Buffer.BlockCopy(cells, c, data, o, Layers);
                    Buffer.BlockCopy(cells, c + 0x40, data, o + Layers, Coefficients);
                    o += CellBytes;
                }
            }
            return new TyreCells { Data = data };
        }
        catch (Exception e) when (e is MemoryAccessException or GateException) { why = "not readable: " + e.Message; return null; }
    }

    /// <summary>The exact fields that put the saved thermal model into this tyre (also a rebuilt or new one): per tread
    /// node its layers + tread history, coefficients and +0x100, per inner / outer cell its layers and coefficients -
    /// nothing else (v0.12.5 wrote whole blocks and so also put back stale contact flags the position restore had just
    /// set: "contact reset flag changed"). Ranges = the blocks to check for writable pages. Null (why) when the tyre's
    /// cells are not where Sector's reader expects them.</summary>
    public (List<(ulong Address, byte[] Bytes)> Fields, List<(ulong Address, int Length)> Ranges)? Plan(ProcessMemory m, ulong tyre, out string why)
    {
        try
        {
            if (Data.Length != Size) { why = "the saved model is incomplete"; return null; }
            var map = Locate(m, tyre, out why);
            if (map == null) return null;
            var (pool, inner, outer) = ReadBlocks(m, map);
            var fields = new List<(ulong, byte[])>(Rows * 25);
            byte[] Slice(int at, int n) { var b = new byte[n]; Buffer.BlockCopy(Data, at, b, 0, n); return b; }
            for (int row = 0; row < Rows; row++)
            {
                int idx = map.Index[row], o = row * RowBytes;
                for (int k = 0; k < 7; k++, o += NodeBytes)
                {
                    int n = idx * Block + k * NodeStride;
                    if (!Plausible(pool, n)) { why = "a tread node of this tyre holds something else"; return null; }
                    ulong node = map.Pool + (ulong)n;
                    fields.Add((node, Slice(o, Layers + 16)));                          // +0x00 layers, +0x28 tread history
                    fields.Add((node + 0x40, Slice(o + Layers + 16, Coefficients)));
                    fields.Add((node + 0x100, Slice(o + Layers + 16 + Coefficients, 8)));
                }
                foreach (var (cells, at) in new[] { (inner, map.Inner), (outer, map.Outer) })
                {
                    int c = idx * CellStride;
                    if (!Plausible(cells, c)) { why = "an inner / outer cell of this tyre holds something else"; return null; }
                    fields.Add((at + (ulong)c, Slice(o, Layers)));
                    fields.Add((at + (ulong)c + 0x40, Slice(o + Layers, Coefficients)));
                    o += CellBytes;
                }
            }
            return (fields, [(map.Pool, pool.Length), (map.Inner, inner.Length), (map.Outer, outer.Length)]);
        }
        catch (Exception e) when (e is MemoryAccessException or GateException) { why = "not readable: " + e.Message; return null; }
    }
}
