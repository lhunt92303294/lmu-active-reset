// LMU Active Reset - (c) 2026 anonymous developer.
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace LmuActiveReset.Reset;

/// <summary>
/// v0.15.6: Sector's exact checkpoint next to a saved checkpoint (&lt;name&gt;.sector). It is the carried checkpoint of the
/// app's Sector module (sector_carry::Data, the same bytes the exact restore after the pits uses), so a saved checkpoint
/// can be restored exactly in a later session: same LMU version, same module layout, same car and track. File: one JSON
/// line (what it was made with, and the SHA-256 of the data), a newline, then the data.
/// </summary>
public static class SectorSaved
{
    private const string Format = "lmu-active-reset/sector-checkpoint";

    public sealed record Info(int CarryLayout, long DataSize, string ExeSha256, string App, string Track, string Car, string Sha256);

    public static void Write(string path, byte[] data, string exeSha256, string track, string car)
    {
        var head = new Dictionary<string, object>
        {
            ["format"] = Format, ["version"] = 1, ["carry_layout"] = (int)SectorCarry.LayoutVersion, ["data_size"] = data.LongLength,
            ["exe_sha256"] = exeSha256, ["app"] = AppInfo.Version, ["track"] = track, ["car"] = car,
            ["sha256"] = Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant(),
        };
        string tmp = path + ".tmp";
        using (var f = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            var line = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(head) + "\n");
            f.Write(line);
            f.Write(data);
        }
        File.Move(tmp, path, true);
    }

    /// <summary>v0.19.6: the LMU version (executable SHA-256) the file was kept on, or null when it can't be read.</summary>
    public static string? ExeOf(string path)
    {
        try
        {
            using var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var head = new byte[4096];
            int n = f.Read(head, 0, head.Length);
            int nl = Array.IndexOf(head, (byte)'\n', 0, n);
            if (nl <= 0) return null;
            using var doc = JsonDocument.Parse(head.AsMemory(0, nl));
            return doc.RootElement.TryGetProperty("exe_sha256", out var e) ? e.GetString() : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException) { return null; }
    }

    /// <summary>The file's data when it fits the LMU version and module running now; otherwise null and why.</summary>
    public static byte[]? Read(string path, string? exeSha256, out string why)
    {
        why = "";
        try
        {
            byte[] all = File.ReadAllBytes(path);
            int nl = Array.IndexOf(all, (byte)'\n');
            if (nl <= 0 || nl > 4096) { why = "the file is damaged"; return null; }
            using var doc = JsonDocument.Parse(all.AsMemory(0, nl));
            var r = doc.RootElement;
            if (r.GetProperty("format").GetString() != Format || r.GetProperty("version").GetInt32() != 1) { why = "unknown file"; return null; }
            if (r.GetProperty("carry_layout").GetInt32() != (int)SectorCarry.LayoutVersion)
            { why = $"it was kept with an app version whose Sector module stores checkpoints differently (app {r.GetProperty("app").GetString()})"; return null; }
            if (exeSha256 == null || !string.Equals(r.GetProperty("exe_sha256").GetString(), exeSha256, StringComparison.OrdinalIgnoreCase))
            { why = "it was kept on another LMU version"; return null; }
            long size = r.GetProperty("data_size").GetInt64();
            if (size != all.Length - nl - 1) { why = "the file is incomplete"; return null; }
            byte[] data = all[(nl + 1)..];
            if (Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant() != r.GetProperty("sha256").GetString()) { why = "the file is damaged"; return null; }
            return data;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            why = "the file can't be read (" + e.Message + ")";
            return null;
        }
    }
}
