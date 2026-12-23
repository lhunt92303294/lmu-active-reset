// LMU Active Reset - (c) 2026 anonymous developer.
using System.Diagnostics;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json.Nodes;

namespace LmuActiveReset.Host;

/// <summary>
/// Looks for a newer release on GitHub (the latest full release, pre-releases are ignored) and installs it: the setup
/// is downloaded to the temp folder, checked against the size and SHA-256 GitHub lists for it, started with /update
/// (it waits for this app to close, updates the installed folder with the same options and starts the new version)
/// and this app closes.
/// </summary>
public sealed class Updater
{
    private const string Repo = "lhunt92303294/lmu-active-reset";
    private const string LatestApi = "https://api.github.com/repos/" + Repo + "/releases/latest";
    private const string ReleasesApi = "https://api.github.com/repos/" + Repo + "/releases?per_page=100";
    private const string DownloadPrefix = "https://github.com/" + Repo + "/releases/download/";
    private static readonly TimeSpan Every = TimeSpan.FromHours(6);

    private readonly object _lock = new();
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromMinutes(10) };
    private string _status = "idle";            // idle, checking, current, available, downloading, starting, error
    private string _error = "";
    private string? _version, _notes, _page, _asset, _sha256;
    private long _size, _done;
    private DateTime _checkedAt;
    private Task? _check;
    private string _failStatus = "available";   // the status a failed install returns to
    private (string? Version, long Size)? _failOffer;   // v0.22.8: the offered update, put back when installing another version failed
    private DateTime _retryAt = DateTime.MinValue;      // v0.22.8: after a failed check (no connection yet): again in 30 minutes

    /// <summary>v0.18.0: one release on GitHub, for the Updates page (version history, going back to any version).</summary>
    private sealed record Release(string Version, bool Pre, string Date, string Notes, string Page, string? Asset, long Size, string? Sha);
    private List<Release>? _releases;
    private DateTime _releasesAt;

    /// <summary>Starts the app: the window closes itself when the new setup is running.</summary>
    public Action? CloseApp { get; set; }

    public Updater()
    {
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("LMU-Active-Reset/" + AppInfo.Version);
        _http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
    }

    public Dictionary<string, object?> View()
    {
        lock (_lock)
            return new Dictionary<string, object?>
            {
                ["status"] = _status, ["error"] = _error, ["version"] = _version, ["notes"] = _notes, ["page"] = _page,
                ["size"] = _size, ["done"] = _done,
                ["checked"] = _checkedAt == default ? 0 : (_checkedAt - DateTime.UnixEpoch).TotalSeconds,
            };
    }

    /// <summary>A check when the last one is older than six hours (or forced); never while downloading.</summary>
    public void CheckSoon(bool force)
    {
        lock (_lock)
        {
            if (_status is "downloading" or "starting" or "checking") return;
            if (!force && DateTime.UtcNow < (_status == "error" ? _retryAt : _checkedAt == default ? DateTime.MinValue : _checkedAt + Every)) return;
            _status = "checking";
            _check = Task.Run(CheckAsync);
        }
    }

    private async Task CheckAsync()
    {
        try
        {
            var root = JsonNode.Parse(await _http.GetStringAsync(LatestApi)) as JsonObject ?? throw new InvalidDataException("no release data");
            string tag = J.Str(J.Get(root, "tag_name")).TrimStart('v', 'V');
            JsonObject? asset = null;
            if (root["assets"] is JsonArray assets)
                asset = assets.OfType<JsonObject>().FirstOrDefault(a =>
                    J.Str(J.Get(a, "name")).Contains("Setup", StringComparison.OrdinalIgnoreCase) &&
                    J.Str(J.Get(a, "name")).EndsWith(".exe", StringComparison.OrdinalIgnoreCase));
            bool newer = Version.TryParse(tag, out var latest) && Version.TryParse(AppInfo.Version, out var mine) && latest > mine;
            lock (_lock)
            {
                _checkedAt = DateTime.UtcNow;
                _error = "";
                _version = tag;
                _notes = J.Str(J.Get(root, "body"));
                _page = J.Str(J.Get(root, "html_url"));
                _asset = asset == null ? null : J.Str(J.Get(asset, "browser_download_url"));
                _size = asset == null ? 0 : (long)J.Num(J.Get(asset, "size"));
                string digest = asset == null ? "" : J.Str(J.Get(asset, "digest"));
                _sha256 = digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) ? digest[7..] : null;
                _status = newer && _asset != null && _asset.StartsWith(DownloadPrefix, StringComparison.Ordinal) ? "available" : "current";
            }
        }
        catch (Exception e)
        {
            lock (_lock) { _checkedAt = DateTime.UtcNow; _retryAt = _checkedAt.AddMinutes(25); _status = "error"; _error = "Could not check for updates: " + e.Message; }
        }
    }

    /// <summary>Downloads the new setup, starts it and closes the app.</summary>
    public void Install()
    {
        string url;
        long size;
        string? sha;
        lock (_lock)
        {
            if (_status != "available" || _asset == null) throw new UserError("There is no update to install.");
            (url, size, sha) = (_asset, _size, _sha256);
            _status = "downloading";
            _failStatus = "available";
            _failOffer = null;
            _done = 0;
            _error = "";
        }
        Download(url, size, sha);
    }

    /// <summary>v0.18.0: the releases on GitHub (full releases and pre-releases), newest first; cached for ten minutes.</summary>
    public Dictionary<string, object?> Releases(bool force)
    {
        var list = LoadReleases(force);
        Version.TryParse(AppInfo.Version, out var mine);
        string? latestFull = list.FirstOrDefault(r => !r.Pre)?.Version;
        return new Dictionary<string, object?>
        {
            ["current"] = AppInfo.Version,
            ["releases"] = list.Select(r => new Dictionary<string, object?>
            {
                ["version"] = r.Version, ["prerelease"] = r.Pre, ["date"] = r.Date, ["notes"] = r.Notes, ["page"] = r.Page,
                ["size"] = r.Size, ["installable"] = r.Asset != null, ["installed"] = r.Version == AppInfo.Version,
                ["latest"] = r.Version == latestFull,
                ["newer"] = Version.TryParse(r.Version, out var v) && mine != null && v > mine,
            }).ToList(),
        };
    }

    /// <summary>v0.18.0: downloads the setup of one listed version (newer or older), starts it and closes the app.</summary>
    public void InstallVersion(string version)
    {
        var r = LoadReleases(false).FirstOrDefault(x => x.Version == version.TrimStart('v', 'V'))
                ?? throw new UserError("Version " + version + " is not on the release list.");
        if (r.Asset == null) throw new UserError("Version " + r.Version + " has no setup to install.");
        lock (_lock)
        {
            if (_status is "downloading" or "starting") throw new UserError("A version is already being installed.");
            if (_status is "checking") throw new UserError("Checking for updates - try again in a moment.");
            _failStatus = _status is "available" ? "available" : "current";
            _failOffer = (_version, _size);
            _status = "downloading";
            _version = r.Version;
            _size = r.Size;
            _done = 0;
            _error = "";
        }
        Download(r.Asset, r.Size, r.Sha);
    }

    private List<Release> LoadReleases(bool force)
    {
        lock (_lock)
            if (!force && _releases != null && DateTime.UtcNow - _releasesAt < TimeSpan.FromMinutes(10)) return _releases;
        string json;
        try { json = _http.GetStringAsync(ReleasesApi).GetAwaiter().GetResult(); }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        { throw new UserError("The version list can't be loaded from GitHub: " + e.Message); }
        var list = new List<Release>();
        if (JsonNode.Parse(json) is JsonArray arr)
            foreach (var node in arr.OfType<JsonObject>())
            {
                if (J.Bool(J.Get(node, "draft"))) continue;
                string tag = J.Str(J.Get(node, "tag_name")).TrimStart('v', 'V');
                if (!Version.TryParse(tag, out _)) continue;
                JsonObject? asset = node["assets"] is JsonArray assets
                    ? assets.OfType<JsonObject>().FirstOrDefault(x => J.Str(J.Get(x, "name")).Contains("Setup", StringComparison.OrdinalIgnoreCase) &&
                                                                     J.Str(J.Get(x, "name")).EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                    : null;
                string url = asset == null ? "" : J.Str(J.Get(asset, "browser_download_url"));
                string digest = asset == null ? "" : J.Str(J.Get(asset, "digest"));
                string date = J.Str(J.Get(node, "published_at"));
                list.Add(new Release(tag, J.Bool(J.Get(node, "prerelease")), date.Length >= 10 ? date[..10] : date, J.Str(J.Get(node, "body")),
                    J.Str(J.Get(node, "html_url")),
                    url.StartsWith(DownloadPrefix, StringComparison.Ordinal) ? url : null,      // only setups of this app's releases
                    asset == null ? 0 : (long)J.Num(J.Get(asset, "size")),
                    digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) ? digest[7..] : null));
            }
        list.Sort((x, y) => Version.Parse(y.Version).CompareTo(Version.Parse(x.Version)));
        lock (_lock) { _releases = list; _releasesAt = DateTime.UtcNow; }
        return list;
    }

    private void Download(string url, long size, string? sha)
    {
        _ = Task.Run(async () =>
        {
            try
            {
                string dir = Path.Combine(Path.GetTempPath(), AppInfo.Name + " update");
                Directory.CreateDirectory(dir);
                string file = Path.Combine(dir, AppInfo.Name + " Setup.exe");
                using (var resp = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead))
                {
                    resp.EnsureSuccessStatusCode();
                    await using var src = await resp.Content.ReadAsStreamAsync();
                    await using var dst = File.Create(file);
                    var buf = new byte[1 << 16];
                    int n;
                    while ((n = await src.ReadAsync(buf)) > 0)
                    {
                        await dst.WriteAsync(buf.AsMemory(0, n));
                        lock (_lock) _done += n;
                    }
                }
                var info = new FileInfo(file);
                if (size > 0 && info.Length != size) throw new InvalidDataException("the download is incomplete");
                if (sha != null)
                {
                    await using var s = File.OpenRead(file);
                    string got = Convert.ToHexString(await SHA256.HashDataAsync(s));
                    if (!got.Equals(sha, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("the download is damaged (checksum)");
                }
                lock (_lock) _status = "starting";
                Process.Start(new ProcessStartInfo(file, "/update") { UseShellExecute = true, WorkingDirectory = dir });
                CloseApp?.Invoke();
            }
            catch (Exception e)
            {
                AppInfo.Log("Update: " + e);
                lock (_lock) { if (_failOffer is { } offer) (_version, _size) = offer; _failOffer = null; _status = _failStatus; _error = "The installation failed: " + e.Message; }
            }
        });
    }
}
