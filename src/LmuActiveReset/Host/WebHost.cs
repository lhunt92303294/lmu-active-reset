// LMU Active Reset - (c) 2026 anonymous developer.
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using LmuActiveReset.Reset;

namespace LmuActiveReset.Host;

/// <summary>
/// Serves the web front end and its JSON API straight into the WebView2 window: every request to
/// https://app.activereset/ is answered here, so no local web server or network port is used.
/// The heavy work runs on a background thread; only the reply is handed back on the UI thread.
/// </summary>
public sealed class WebHost
{
    public const string Origin = "https://app.activereset";

    private readonly CoreWebView2 _core;
    private readonly Dispatcher _ui;
    private readonly string _token;
    private readonly string _webDir;
    private readonly AppState _state;
    private readonly Api _api;

    /// <summary>The Active Reset part (started with the window, idle until it is switched on).</summary>
    public ResetController Reset { get; }

    /// <summary>v0.19.0: the telemetry logger (MoTeC logs of every run).</summary>
    public global::LmuActiveReset.Logger.TelemetryLogger Logger { get; } = new();

    /// <summary>The update checker (GitHub releases).</summary>
    public Updater Updates { get; } = new();

    public WebHost(CoreWebView2 core, Dispatcher ui)
    {
        _core = core;
        _ui = ui;
        _token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(24)).Replace('+', '-').Replace('/', '_').TrimEnd('=');
        _webDir = Path.Combine(AppInfo.AppDir, "web");
        _state = new AppState(Updates);
        Reset = new ResetController();
        _api = new Api(_state, Reset, Updates, Logger);
        core.AddWebResourceRequestedFilter(Origin + "/*", CoreWebView2WebResourceContext.All);
        core.WebResourceRequested += OnRequest;
    }

    private sealed record Reply(int Status, byte[] Body, string ContentType, Dictionary<string, string>? Extra = null);

    private void OnRequest(object? sender, CoreWebView2WebResourceRequestedEventArgs a)
    {
        CoreWebView2Deferral deferral = a.GetDeferral();
        Uri uri;
        string method;
        byte[] body;
        string? token;
        try
        {
            uri = new Uri(a.Request.Uri);
            method = a.Request.Method.ToUpperInvariant();
            body = ReadAll(a.Request.Content);
            token = a.Request.Headers.Contains("X-Token") ? a.Request.Headers.GetHeader("X-Token") : null;
        }
        catch (Exception e)
        {
            AppInfo.Log("Request: " + e);
            Respond(a, deferral, Json(400, new Dictionary<string, object?> { ["error"] = "Bad request" }));
            return;
        }
        Task.Run(() =>
        {
            try { return Handle(method, uri, body, token); }
            catch (Exception e)
            {
                AppInfo.Log($"{method} {uri.AbsolutePath}: {e}");
                return Json(500, new Dictionary<string, object?> { ["error"] = "Internal error: " + e.Message });
            }
        }).ContinueWith(t => { _ui.InvokeAsync(() => Respond(a, deferral, t.Result)); });
    }

    private void Respond(CoreWebView2WebResourceRequestedEventArgs a, CoreWebView2Deferral deferral, Reply r)
    {
        try
        {
            var headers = new StringBuilder();
            headers.Append("Content-Type: ").Append(r.ContentType).Append("\r\n");
            headers.Append("Cache-Control: no-store\r\n");
            if (r.Extra != null)
                foreach (var kv in r.Extra) headers.Append(kv.Key).Append(": ").Append(kv.Value).Append("\r\n");
            a.Response = _core.Environment.CreateWebResourceResponse(new MemoryStream(r.Body), r.Status,
                r.Status == 200 ? "OK" : "Error", headers.ToString().TrimEnd());
        }
        catch (Exception e) { AppInfo.Log("Respond: " + e); }
        finally { deferral.Complete(); }
    }

    private static byte[] ReadAll(Stream? s)
    {
        if (s == null) return Array.Empty<byte>();
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        return ms.ToArray();
    }

    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = false };

    private static Reply Json(int status, object? payload) =>
        new(status, JsonSerializer.SerializeToUtf8Bytes<object?>(payload, JsonOpts), "application/json");

    private static Reply Fail(int status, string msg) => Json(status, new Dictionary<string, object?> { ["error"] = msg });

    private static Dictionary<string, string> Query(Uri u)
    {
        var q = new Dictionary<string, string>();
        foreach (var part in u.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            int i = part.IndexOf('=');
            string k = Uri.UnescapeDataString((i < 0 ? part : part[..i]).Replace('+', ' '));
            string v = i < 0 ? "" : Uri.UnescapeDataString(part[(i + 1)..].Replace('+', ' '));
            q.TryAdd(k, v);
        }
        return q;
    }

    private Reply Handle(string method, Uri uri, byte[] body, string? token)
    {
        string path = Uri.UnescapeDataString(uri.AbsolutePath);
        var q = Query(uri);

        if (method == "POST" && path == "/api/bye") return Json(200, new Dictionary<string, object?>());
        if (path.StartsWith("/api/", StringComparison.Ordinal))
        {
            if (token != _token) return Fail(403, "Forbidden");
            string name = path[5..];
            JsonObject obj = new();
            if (method == "POST" && body.Length > 0)
            {
                try { obj = JsonNode.Parse(body) as JsonObject ?? new JsonObject(); }
                catch (JsonException) { return Fail(400, "Bad request body"); }
            }
            try { return Json(200, _api.Call(name, obj)); }
            catch (BusyError e) { return Fail(409, e.Message); }
            catch (UnknownEndpoint) { return Fail(404, "Unknown endpoint"); }
            catch (UserError e) { return Fail(400, e.Message); }
            catch (ArgumentException e) { return Fail(400, e.Message); }
            catch (KeyNotFoundException e) { return Fail(400, e.Message); }
            catch (Exception e)
            {
                AppInfo.Log($"API {name}: {e}");
                return Fail(500, "Internal error: " + e.Message);
            }
        }
        if (method != "GET") return Fail(404, "Not found");

        if (path is "/" or "/index.html")
        {
            string html = File.ReadAllText(Path.Combine(_webDir, "index.html"), Encoding.UTF8).Replace("__TOKEN__", _token);
            return new Reply(200, Encoding.UTF8.GetBytes(html), "text/html; charset=utf-8");
        }
        string rel = path.TrimStart('/').Replace('/', Path.DirectorySeparatorChar);
        string root = Path.GetFullPath(_webDir);
        string full = Path.GetFullPath(Path.Combine(root, rel));
        if (!full.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) || !File.Exists(full))
            return Fail(404, "Not found");
        return new Reply(200, File.ReadAllBytes(full), MimeType(full));
    }

    private static string MimeType(string file) => Path.GetExtension(file).ToLowerInvariant() switch
    {
        ".html" => "text/html; charset=utf-8",
        ".js" => "application/javascript; charset=utf-8",
        ".css" => "text/css; charset=utf-8",
        ".png" => "image/png",
        ".svg" => "image/svg+xml; charset=utf-8",
        ".ico" => "image/x-icon",
        ".json" => "application/json; charset=utf-8",
        ".woff2" => "font/woff2",
        ".mp3" => "audio/mpeg",
        ".wav" => "audio/wav",
        _ => "application/octet-stream",
    };
}

public sealed class UnknownEndpoint : Exception { }
