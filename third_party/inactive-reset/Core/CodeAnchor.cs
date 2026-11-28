using System.Buffers.Binary;
using System.Text.Json.Nodes;
namespace InactiveReset.Core;

internal static class CodeAnchor
{
    internal static (ulong Value, int At, int Length) Resolve(byte[] image, JsonObject anchor, string name,
        int origin = 0, int? moduleSize = null)
    {
        var pattern = anchor["pattern"]!.GetValue<string>().Split(' ').Select(t => t == "??" ? (byte?)null : Convert.ToByte(t, 16)).ToArray();
        var prefix = pattern.TakeWhile(b => b is not null).Select(b => b!.Value).ToArray();
        if (prefix.Length == 0) throw new GateException("offset discovery: invalid anchor");
        var match = -1;
        foreach (var range in AutomaticOffsets.ExecutableRanges(image))
        for (var at = range.Start; at <= range.End - pattern.Length; at++)
        {
            var next = image.AsSpan(at, range.End - at).IndexOf(prefix);
            if (next < 0) break;
            at += next;
            if (at > range.End - pattern.Length) break;
            var agrees = true;
            for (var i = 0; i < pattern.Length && agrees; i++) agrees = pattern[i] is null || pattern[i] == image[at + i];
            if (!agrees) continue;
            if (match >= 0) throw new GateException($"offset discovery: ambiguous {name} anchor");
            match = at;
        }
        if (match < 0) throw new GateException($"offset discovery: cannot resolve {name}; this engine code needs an updated resolver");
        if (anchor["kind"]!.GetValue<string>() == "shape") return (0, match, pattern.Length);
        var operand = match + anchor["operand"]!.GetValue<int>();
        var width = anchor["width"]!.GetValue<int>();
        long value = width == 1 ? (anchor["signed"]?.GetValue<bool>() == true ? (sbyte)image[operand] : image[operand])
            : BinaryPrimitives.ReadInt32LittleEndian(image.AsSpan(operand, 4));
        // Active Reset patch 3: a size written as "lea r,[i+i*8]; shl r,n" (9 * 2^n), e.g. bf6adf59's tyre record size
        if (anchor["transform"]?.GetValue<string>() is { } transform)
        {
            if (transform != "lea9shl" || width != 1 || value is < 0 or > 12)
                throw new GateException($"offset discovery: unsupported {name} transform");
            value = 9L << (int)value;
        }
        var isRva = name.EndsWith("Rva", StringComparison.Ordinal);
        if (anchor["kind"]!.GetValue<string>() == "rip") value += origin + match + anchor["next"]!.GetValue<int>();
        if (anchor["baseOperand"] is { } baseOperand && origin + match + anchor["baseNext"]!.GetValue<int>() +
            BinaryPrimitives.ReadInt32LittleEndian(image.AsSpan(match + baseOperand.GetValue<int>(), 4)) != 0)
            throw new GateException("offset discovery: selected indices module-base proof changed");
        if (value <= 0 || value > (isRva ? moduleSize ?? image.Length : 0x50000)) throw new GateException($"offset discovery: invalid {name} operand");
        return ((ulong)value, match, pattern.Length);
    }

    /// <summary>Active Reset patch 3: an anchor may list alternatives ("anyOf") for different LMU builds. Exactly one
    /// alternative must match; two matching alternatives are refused as ambiguous.</summary>
    internal static (ulong Value, int At, int Length, JsonObject Anchor, int Alternative) ResolveAny(byte[] image, JsonObject node, string name)
    {
        if (node["anyOf"] is not JsonArray alternatives)
        {
            var one = Resolve(image, node, name);
            return (one.Value, one.At, one.Length, node, 0);
        }
        (ulong Value, int At, int Length, JsonObject Anchor, int Alternative)? found = null;
        for (var i = 0; i < alternatives.Count; i++)
        {
            var alternative = alternatives[i]!.AsObject();
            (ulong Value, int At, int Length) hit;
            try { hit = Resolve(image, alternative, name); }
            catch (GateException e) when (e.Message.Contains("cannot resolve", StringComparison.Ordinal)) { continue; }
            if (found is not null) throw new GateException($"offset discovery: ambiguous {name} anchor alternatives");
            found = (hit.Value, hit.At, hit.Length, alternative, i);
        }
        return found ?? throw new GateException($"offset discovery: cannot resolve {name}; this engine code needs an updated resolver");
    }
}
