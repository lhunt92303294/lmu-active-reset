// LMU Active Reset - (c) 2026 anonymous developer.
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace LmuActiveReset.Host;

/// <summary>Lenient readers for values sent by the front end (they behave like Python's str() / bool() / float()).</summary>
public static class J
{
    public static string Str(JsonNode? n, string dflt = "")
    {
        if (n == null) return dflt;
        if (n is JsonValue v)
        {
            if (v.TryGetValue(out string? s)) return s ?? dflt;
            if (v.TryGetValue(out bool b)) return b ? "True" : "False";
            return v.ToJsonString();
        }
        return n.ToJsonString();
    }

    public static bool Bool(JsonNode? n, bool dflt = false)
    {
        if (n == null) return dflt;
        if (n is JsonValue v)
        {
            if (v.TryGetValue(out bool b)) return b;
            if (v.TryGetValue(out double d)) return d != 0;
            if (v.TryGetValue(out string? s)) return !string.IsNullOrEmpty(s);
        }
        if (n is JsonArray a) return a.Count > 0;
        if (n is JsonObject o) return o.Count > 0;
        return dflt;
    }

    public static double Num(JsonNode? n)
    {
        if (n is JsonValue v)
        {
            if (v.TryGetValue(out double d)) return d;
            if (v.TryGetValue(out bool b)) return b ? 1 : 0;
            if (v.TryGetValue(out string? s) && double.TryParse(s?.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out d)) return d;
        }
        throw new FormatException("not a number");
    }

    public static List<string> StrList(JsonNode? n)
    {
        var outp = new List<string>();
        if (n is JsonArray a)
            foreach (var x in a)
                if (x != null) outp.Add(Str(x));
        return outp;
    }

    public static bool Has(JsonObject o, string key) => o.ContainsKey(key);

    public static JsonObject? Obj(JsonNode? n) => n as JsonObject;

    public static JsonNode? Get(JsonObject o, string key) => o.TryGetPropertyValue(key, out var v) ? v : null;

    public static JsonObject LoadFile(string path)
    {
        try
        {
            if (File.Exists(path)) return JsonNode.Parse(File.ReadAllText(path)) as JsonObject ?? new JsonObject();
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { }
        return new JsonObject();
    }

    public static void SaveFile(string path, JsonObject o)
    {
        try { File.WriteAllText(path, o.ToJsonString(new JsonSerializerOptions { WriteIndented = true })); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Plain object (dictionary / list / string / number) -> JsonNode, for storing in the config file.</summary>
    public static JsonNode? ToNode(object? v) => JsonSerializer.SerializeToNode(v);
}
