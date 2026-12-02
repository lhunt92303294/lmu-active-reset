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

    /// <summary>Writes that put the saved thermal model into this tyre (also a rebuilt or new one), as three blocks: the
    /// tread node pool and the inner and outer cells, each read now and overlaid with the saved fields only. Null (why)
    /// when the tyre's cells are not where Sector's reader expects them.</summary>
    public List<(ulong Address, byte[] Bytes)>? Plan(ProcessMemory m, ulong tyre, out string why)
    {
        try
        {
            if (Data.Length != Size) { why = "the saved model is incomplete"; return null; }
            var map = Locate(m, tyre, out why);
            if (map == null) return null;
            var (pool, inner, outer) = ReadBlocks(m, map);
            for (int row = 0; row < Rows; row++)
            {
                int idx = map.Index[row], o = row * RowBytes;
                for (int k = 0; k < 7; k++, o += NodeBytes)
                {
                    int n = idx * Block + k * NodeStride;
                    if (!Plausible(pool, n)) { why = "a tread node of this tyre holds something else"; return null; }
                    Buffer.BlockCopy(Data, o, pool, n, Layers);
                    Buffer.BlockCopy(Data, o + Layers, pool, n + 0x28, 16);
                    Buffer.BlockCopy(Data, o + Layers + 16, pool, n + 0x40, Coefficients);
                    Buffer.BlockCopy(Data, o + Layers + 16 + Coefficients, pool, n + 0x100, 8);
                }
                foreach (var cells in new[] { inner, outer })
                {
                    int c = idx * CellStride;
                    if (!Plausible(cells, c)) { why = "an inner / outer cell of this tyre holds something else"; return null; }
                    Buffer.BlockCopy(Data, o, cells, c, Layers);
                    Buffer.BlockCopy(Data, o + Layers, cells, c + 0x40, Coefficients);
                    o += CellBytes;
                }
            }
            return [(map.Pool, pool), (map.Inner, inner), (map.Outer, outer)];
        }
        catch (Exception e) when (e is MemoryAccessException or GateException) { why = "not readable: " + e.Message; return null; }
    }
}
