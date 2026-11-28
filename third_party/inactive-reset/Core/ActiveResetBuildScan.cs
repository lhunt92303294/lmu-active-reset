// Active Reset patch 2 (v0.7.5): read-only build scan for LMU builds whose reset code the resolver cannot recognise.
// For every motion anchor that does not match exactly once, it searches short masked fingerprints of the surrounding
// code (taken from a known LMU build, discovery-scan-signatures.json) in the running game's own mapped image, lets every
// hit vote for where that code now starts, and reports the best candidates with a small window of code bytes, so a new
// anchor can be written and checked. It never writes and never changes what the resolver accepts.
using System.Text;
using System.Text.Json.Nodes;
namespace InactiveReset.Core;

public static class BuildScan
{
    private const int Context = 160, MaxCandidates = 3, MaxHitsPerSignature = 8;

    public static string Run(GameSession session)
    {
        var image = session.Memory.CaptureMappedModule(session.Process);
        var ranges = AutomaticOffsets.ExecutableRanges(image);
        JsonObject scan;
        using (var s = typeof(BuildScan).Assembly.GetManifestResourceStream("InactiveReset.Core.discovery-scan-signatures.json")!)
            scan = JsonNode.Parse(s)!.AsObject();
        var sb = new StringBuilder();
        sb.AppendLine($"build {session.ExecutableSha256[..8]}  image 0x{image.Length:X}  reference {scan["reference"]}");
        var current = new Dictionary<(string, int), JsonObject>();
        foreach (var f in MotionLayout.Seeds) { var i = 0; foreach (var a in f.Value!.AsArray()) current[(f.Key, i++)] = a!.AsObject(); }
        foreach (var c in MotionLayout.Contracts) current[(c.Key, 0)] = c.Value!.AsObject();

        int ok = 0;
        foreach (var node in scan["anchors"]!.AsArray())
        {
            var a = node!.AsObject();
            string field = a["field"]!.GetValue<string>();
            int index = a["anchor"]!.GetValue<int>(), window = a["window"]!.GetValue<int>();
            if (!current.TryGetValue((field, index), out var anchor)) continue;
            var exact = new List<int>();
            foreach (var alternative in anchor["anyOf"] is JsonArray list ? list.Select(n => n!.AsObject()) : new[] { anchor })
                exact.AddRange(Find(image, ranges, Parse(alternative["pattern"]!.GetValue<string>()), 3));
            if (exact.Count == 1) { ok++; continue; }

            var votes = new Dictionary<int, int>();
            int usable = 0;
            foreach (var sig in a["sigs"]!.AsArray())
            {
                var hits = Find(image, ranges, Parse(sig!["p"]!.GetValue<string>()), MaxHitsPerSignature + 1);
                if (hits.Count == 0 || hits.Count > MaxHitsPerSignature) continue;
                usable++;
                int at = sig["at"]!.GetValue<int>();
                foreach (var h in hits) { int start = h - at; votes[start] = votes.TryGetValue(start, out var v) ? v + 1 : 1; }
            }
            int total = a["sigs"]!.AsArray().Count;
            sb.AppendLine($"[{field}#{index}] exact {exact.Count}{(exact.Count > 0 ? " @" + string.Join(",", exact.Select(x => $"0x{x:X}")) : "")}  fingerprints {usable}/{total}");
            foreach (var cand in votes.Where(v => v.Value >= 2).OrderByDescending(v => v.Value).ThenBy(v => v.Key).Take(MaxCandidates))
            {
                int from = Math.Max(0, cand.Key - Context), to = Math.Min(image.Length, cand.Key + window + Context);
                sb.AppendLine($"  cand 0x{cand.Key:X} votes {cand.Value} window 0x{from:X}");
                sb.AppendLine("  " + Convert.ToHexString(image.AsSpan(from, to - from)));
            }
        }
        sb.AppendLine($"anchors matching exactly: {ok}");
        return sb.ToString();
    }

    private static byte?[] Parse(string pattern) =>
        pattern.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(t => t == "??" ? (byte?)null : Convert.ToByte(t, 16)).ToArray();

    private static List<int> Find(byte[] image, IReadOnlyList<(int Start, int End)> ranges, byte?[] pattern, int limit)
    {
        var found = new List<int>();
        var prefix = pattern.TakeWhile(b => b is not null).Select(b => b!.Value).ToArray();
        if (prefix.Length == 0) return found;
        foreach (var range in ranges)
            for (var at = range.Start; at <= range.End - pattern.Length; at++)
            {
                var next = image.AsSpan(at, range.End - at).IndexOf(prefix);
                if (next < 0) break;
                at += next;
                if (at > range.End - pattern.Length) break;
                var agrees = true;
                for (var i = 0; i < pattern.Length && agrees; i++) agrees = pattern[i] is null || pattern[i] == image[at + i];
                if (!agrees) continue;
                found.Add(at);
                if (found.Count >= limit) return found;
            }
        return found;
    }
}
