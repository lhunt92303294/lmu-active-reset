// LMU Active Reset - (c) 2026 anonymous developer.
using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace LmuActiveReset.Logger;

/// <summary>How one channel's samples are stored in the .ld file.</summary>
internal enum Storage { Int16, Int32, Float32, Beacon }

/// <summary>One channel to write: its header fields and a source of its samples (in the channel's units).</summary>
internal sealed class LdChannel
{
    public string Name = "", Short = "", Unit = "";
    public int Id, Freq, Count;
    public Storage Storage;
    public int Dec, Mul = 1, Shift;                // value = raw * Mul / 10^Dec + Shift
    public double Min, Max;                        // of the values (for the raw range in the header)
    public double Factor;                          // 10^Dec / Mul (set when first used)
    public Func<IEnumerable<ReadOnlyMemory<double>>> Samples = () => [];
    public short[]? Raw;                           // the beacon channel: raw words as they are

    public int SampleSize => Storage is Storage.Int16 or Storage.Beacon ? 2 : 4;

    /// <summary>The scaling for a stored integer: as many decimals as the range allows, a multiplier above it.</summary>
    public void ChooseScale()
    {
        if (Storage is not (Storage.Int16 or Storage.Int32)) return;
        double limit = Storage == Storage.Int16 ? 32000 : 2_000_000_000;
        // the middle of the range as the shift (a whole number), so the stored numbers only hold the variation
        double mid = double.IsFinite(Min) && double.IsFinite(Max) ? Math.Round((Min + Max) / 2) : 0;
        Shift = (int)Math.Clamp(mid, short.MinValue + 1, short.MaxValue);
        double maxAbs = Math.Max(Math.Abs(Min - Shift), Math.Abs(Max - Shift));
        if (!double.IsFinite(maxAbs)) maxAbs = 0;
        Dec = 0; Mul = 1;
        if (maxAbs > limit) { Mul = (int)Math.Min(30000, Math.Ceiling(maxAbs / limit)); return; }
        int maxDec = Storage == Storage.Int16 ? 6 : 7;
        while (Dec < maxDec && maxAbs * Math.Pow(10, Dec + 1) <= limit) Dec++;
    }
}

/// <summary>Header details of a log.</summary>
internal sealed record LdDetails(DateTime Start, string Driver, string Vehicle, string VehicleClass, string Venue, string Event, string Session, double TrackLength = 0);

/// <summary>Writes a MoTeC i2 log (.ld) and its lap summary (.ldx): the same file layout as the logs of the app's converter.</summary>
internal static class LdWriter
{
    public const int LapBeaconId = 100;
    // v0.19.3: the header is laid out exactly as in the team's logs (the same blocks at the same places, the same fixed
    // values; every one of the team's logs has them): i2 opens those logs with the split beacons as splits. 0.19.2 put
    // their logger fields into the converter's layout, and i2 opened that with nothing in it.
    private const int EventPtr = 1762, VenuePtr = 4918, VehiclePtr = 8020, WeatherPtr = 11336, ChanMetaStart = 13384, ChanHeadSize = 124;

    public static long Write(string path, LdDetails d, IReadOnlyList<LdChannel> chans)
    {
        int n = chans.Count;
        long dataStart = ChanMetaStart + (long)n * ChanHeadSize;
        long total = dataStart + chans.Sum(c => (long)c.Count * c.SampleSize);
        if (total > int.MaxValue) throw new UserError("This run is too long for one MoTeC file - use a lower data rate or fewer channel groups.");

        var head = new byte[dataStart];
        U32(head, 0, 0x40); U32(head, 8, ChanMetaStart); U32(head, 12, dataStart); U32(head, 36, EventPtr);
        U16(head, 64, 0); U16(head, 66, 0x4240); U16(head, 68, 0xF); U32(head, 70, 0x2EE7);
        Str(head, "ADL", 74, 8);
        U16(head, 82, 200); U16(head, 84, 0x80); U32(head, 86, 78);    // (78 in every one of the team's logs, whatever their channels)
        U16(head, 90, LapBeaconId); U16(head, 92, 1);                    // the lap beacon's id: other beacons are splits
        Str(head, d.Start.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture), 94, 16);
        Str(head, d.Start.ToString("HH:mm:ss", CultureInfo.InvariantCulture), 126, 16);
        Str(head, d.Driver, 158, 64);
        Str(head, d.Venue, 350, 64);
        U32(head, 1502, 0xD20822);
        head[1644] = 99;
        // event (left empty, as in the team's logs): its venue and weather blocks
        U16(head, EventPtr + 1152, VenuePtr);
        U16(head, EventPtr + 1156, WeatherPtr);
        // venue: name, lap length (mm), vehicle block
        Str(head, d.Venue, VenuePtr, 64);
        if (d.TrackLength > 0) U32(head, VenuePtr + 66, (long)Math.Round(d.TrackLength * 1000));
        U16(head, VenuePtr + 1098, VehiclePtr);
        // vehicle: class, car, and the fixed value of the team's logs
        Str(head, d.VehicleClass, VehiclePtr, 64);
        Str(head, d.Vehicle, VehiclePtr + 64, 64);
        U16(head, VehiclePtr + 284, 2850);

        long cur = dataStart;
        for (int i = 0; i < n; i++)
        {
            var c = chans[i];
            int off = ChanMetaStart + i * ChanHeadSize;
            U32(head, off, i == 0 ? 0 : ChanMetaStart + (i - 1) * ChanHeadSize);
            U32(head, off + 4, i == n - 1 ? 0 : ChanMetaStart + (i + 1) * ChanHeadSize);
            U32(head, off + 8, cur);
            U32(head, off + 12, c.Count);
            U16(head, off + 16, c.Id);
            U16(head, off + 18, c.Storage switch { Storage.Float32 => 0x07, Storage.Int32 => 0x05, Storage.Beacon => 0x00, _ => 0x03 });
            U16(head, off + 20, c.SampleSize);
            U16(head, off + 22, c.Freq);
            BinaryPrimitives.WriteInt16LittleEndian(head.AsSpan(off + 24, 2), (short)c.Shift);
            U16(head, off + 26, c.Mul);
            U16(head, off + 28, 1);                // scale
            BinaryPrimitives.WriteInt16LittleEndian(head.AsSpan(off + 30, 2), (short)c.Dec);
            Str(head, c.Name, off + 32, 32);
            Str(head, c.Short, off + 64, 8);
            Str(head, c.Unit, off + 72, 12);
            if (c.Raw is { Length: > 0 } raw)
            {
                BinaryPrimitives.WriteInt32LittleEndian(head.AsSpan(off + 84, 4), raw.Max());
                BinaryPrimitives.WriteInt32LittleEndian(head.AsSpan(off + 88, 4), raw.Min());
            }
            else if (c.Storage is Storage.Int16 or Storage.Int32 && c.Count > 0)
            {
                BinaryPrimitives.WriteInt32LittleEndian(head.AsSpan(off + 84, 4), (int)RawOf(c, c.Max));
                BinaryPrimitives.WriteInt32LittleEndian(head.AsSpan(off + 88, 4), (int)RawOf(c, c.Min));
            }
            cur += (long)c.Count * c.SampleSize;
        }

        string tmp = path + ".part";
        using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20))
        {
            fs.Write(head);
            var buf = new byte[1 << 16];
            foreach (var c in chans)
            {
                if (c.Raw != null)
                {
                    var bytes = new byte[c.Count * 2];
                    for (int i = 0; i < c.Count; i++) BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(i * 2), i < c.Raw.Length ? c.Raw[i] : (short)0);
                    fs.Write(bytes);
                    continue;
                }
                int written = 0, size = c.SampleSize, at = 0;
                foreach (var block in c.Samples())
                {
                    var span = block.Span;
                    for (int i = 0; i < span.Length && written < c.Count; i++, written++)
                    {
                        if (at + size > buf.Length) { fs.Write(buf, 0, at); at = 0; }
                        Put(buf.AsSpan(at, size), c, span[i]);
                        at += size;
                    }
                }
                for (; written < c.Count; written++)       // never short: pad with the last kind of value (0)
                {
                    if (at + size > buf.Length) { fs.Write(buf, 0, at); at = 0; }
                    Put(buf.AsSpan(at, size), c, 0);
                    at += size;
                }
                if (at > 0) fs.Write(buf, 0, at);
            }
        }
        File.Move(tmp, path, overwrite: true);
        return total;
    }

    private static double RawOf(LdChannel c, double v)
    {
        if (c.Factor == 0) c.Factor = Math.Pow(10, c.Dec) / c.Mul;
        double r = Math.Round((v - c.Shift) * c.Factor);
        double lim = c.Storage == Storage.Int16 ? short.MaxValue : int.MaxValue;
        return double.IsFinite(r) ? Math.Clamp(r, -lim, lim) : 0;
    }

    private static void Put(Span<byte> dst, LdChannel c, double v)
    {
        switch (c.Storage)
        {
            case Storage.Float32: BinaryPrimitives.WriteSingleLittleEndian(dst, double.IsFinite(v) ? (float)v : 0); break;
            case Storage.Int32: BinaryPrimitives.WriteInt32LittleEndian(dst, (int)RawOf(c, v)); break;
            default: BinaryPrimitives.WriteInt16LittleEndian(dst, (short)RawOf(c, v)); break;
        }
    }

    /// <summary>The lap summary next to the log (i2 shows it in its file list).</summary>
    public static void WriteLdx(string path, int totalLaps, double? fastest, int fastestLap)
    {
        string time = fastest is { } f ? FormatLap(f) : "";
        File.WriteAllText(path, string.Join('\n',
            "<?xml version=\"1.0\"?>", "<LDXFile Locale=\"English_US.1252\" DefaultLocale=\"C\" Version=\"1.6\">",
            " <Layers>", "  <Details>", $"   <String Id=\"Total Laps\" Value=\"{totalLaps}\"/>",
            $"   <String Id=\"Fastest Time\" Value=\"{time}\"/>", $"   <String Id=\"Fastest Lap\" Value=\"{fastestLap}\"/>",
            "  </Details>", " </Layers>", "</LDXFile>"));
    }

    public static string FormatLap(double seconds)
    {
        long ms = (long)Math.Round(seconds * 1000);
        return string.Create(CultureInfo.InvariantCulture, $"{ms / 60000}:{ms / 1000 % 60:00}.{ms % 1000:000}");
    }

    private static void U16(byte[] b, int o, int v) => BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(o, 2), unchecked((ushort)v));
    private static void U32(byte[] b, int o, long v) => BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(o, 4), unchecked((uint)v));

    /// <summary>A text field: the low 7 bits of each character, cut to the field's length.</summary>
    private static void Str(byte[] b, string? s, int o, int max)
    {
        s ??= "";
        var ascii = Encoding.ASCII.GetBytes(s.Normalize(NormalizationForm.FormD).Where(ch => ch < 128).ToArray());
        for (int i = 0; i < Math.Min(ascii.Length, max - 1); i++) b[o + i] = ascii[i];
    }
}
