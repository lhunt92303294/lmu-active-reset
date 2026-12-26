// LMU Active Reset - (c) 2026 anonymous developer.
// Uses the reset runtime of Sector by illandiii (MIT licence, see reset-runtime\LICENSE-Sector.txt).
using System.Security.Cryptography;
using System.Text.Json;

namespace LmuActiveReset.Reset;

/// <summary>
/// The bundled Sector reset runtime (embedded Python + reset listener + reset module). The listener writes logs and a
/// per-load copy of the module next to itself, so it runs from a writable copy in %LOCALAPPDATA%.
/// </summary>
public static class ResetRuntime
{
    public const int ModuleRevision = 28;
    public const string SupportedBuild = "Steam build 25661166";

    public static string BundledDir => Path.Combine(AppInfo.AppDir, "reset-runtime");

    /// <summary>SHA-256 of the Le Mans Ultimate.exe that Sector's reset module was made for (Steam build 25661166,
    /// appBuild 14200). Any other executable gets Basic reset.</summary>
    public const string SupportedExeSha256 = "66942337813b301b87d12edfa330f33354a2a4b8cd9b048885cbf77eb6f940cf";

    private static readonly object HashLock = new();
    private static (string Path, long Size, DateTime Written, string Hash)? _hashCache;

    /// <summary>v0.15.6: the SHA-256 of the LMU executable seen last (null before the first check).</summary>
    public static string? CurrentExeHash { get { lock (HashLock) return _hashCache?.Hash; } }

    /// <summary>A build pack: Sector's runtime adapted to another LMU build (reset-runtime\builds\&lt;id&gt;\). Its
    /// files\ folder replaces files of the runtime copy; ar-build.json gives the Python side that build's appBuild.</summary>
    public sealed record BuildPack(string Id, string Name, string ExeSha256, int AppBuild, bool Ready, string Dir, bool OptIn = false,
                                   bool Imported = false, string Note = "", bool Bodywork = false);

    /// <summary>v0.15.0: build packs imported by the user (Restore -> Build packs), next to the app's data. They are made
    /// for one app version (build.json "app_version") and only used with that version.</summary>
    public static string ImportedDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppInfo.Name, "build-packs");

    /// <summary>v0.14.0: use the Active Reset build of Sector's module on Sector's own LMU build (opt-in pack, needed
    /// for the exact restore after the pits) instead of Sector's original module.</summary>
    public static volatile bool PreferOwnModule;

    /// <summary>The pack in use for the LMU process seen last (null = Sector's own build).</summary>
    public static BuildPack? SelectedPack { get; private set; }

    public static List<BuildPack> Packs()
    {
        var list = new List<BuildPack>();
        foreach (var (dir, imported) in new[] { (Path.Combine(BundledDir, "builds"), false), (ImportedDir, true) })
        {
            if (!Directory.Exists(dir)) continue;
            foreach (string d in Directory.GetDirectories(dir).OrderBy(x => x, StringComparer.Ordinal))
            {
                if (list.Any(p => string.Equals(p.Id, Path.GetFileName(d), StringComparison.OrdinalIgnoreCase))) continue;   // the app's own pack wins
                if (ReadPack(d, imported) is { } pack) list.Add(pack);
            }
        }
        return list;
    }

    /// <summary>One build pack folder (build.json), or null when it is unreadable.</summary>
    public static BuildPack? ReadPack(string d, bool imported)
    {
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(d, "build.json")));
            var r = doc.RootElement;
            string sha = r.GetProperty("exe_sha256").GetString() ?? "";
            bool ready = r.GetProperty("ready").GetBoolean() && System.Text.RegularExpressions.Regex.IsMatch(sha, "^[0-9a-f]{64}$")
                         && File.Exists(Path.Combine(d, "files", "bin", ModuleName));
            bool optIn = r.TryGetProperty("opt_in", out var oi) && oi.ValueKind == JsonValueKind.True;
            string note = "";
            if (imported)
            {
                // an imported pack carries the module and runtime files of the app version it was made with
                string made = r.TryGetProperty("app_version", out var av) ? av.GetString() ?? "" : "";
                if (made != AppInfo.Version) { ready = false; note = made.Length == 0 ? "no app version" : $"made for app {made}: import the file of {AppInfo.Version}"; }
                optIn = false;
            }
            return new BuildPack(Path.GetFileName(d), r.GetProperty("name").GetString() ?? Path.GetFileName(d), sha,
                r.GetProperty("app_build").GetInt32(), ready, d, optIn, imported, note,
                // v0.16.0: older packs don't say - taken as without, so damage blocks the restore there
                r.TryGetProperty("bodywork", out var bw) && bw.ValueKind == JsonValueKind.True);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or KeyNotFoundException or InvalidOperationException)
        {
            AppInfo.Log($"Build pack {Path.GetFileName(d)} is unreadable: {e.Message}");
            return null;
        }
    }

    /// <summary>Is there a Sector module for this exact LMU build (Sector's own build or a ready build pack)? Hashed
    /// once per executable version (about 30 MB). An unreadable file counts as Sector's own build: the listener then
    /// checks the build itself, as before.</summary>
    public static bool IsSectorBuild(string? exe)
    {
        if (string.IsNullOrEmpty(exe)) { Select(null); return true; }
        try
        {
            var fi = new FileInfo(exe);
            string? hash = null;
            lock (HashLock)
                if (_hashCache is { } c && c.Path == fi.FullName && c.Size == fi.Length && c.Written == fi.LastWriteTimeUtc)
                    hash = c.Hash;
            bool fresh = hash == null;
            if (hash == null)
            {
                using (var fs = new FileStream(fi.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    hash = Convert.ToHexString(SHA256.HashData(fs)).ToLowerInvariant();
                lock (HashLock) _hashCache = (fi.FullName, fi.Length, fi.LastWriteTimeUtc, hash);
            }
            BuildPack? pack = hash == SupportedExeSha256
                ? (PreferOwnModule ? Packs().FirstOrDefault(p => p.Ready && p.OptIn && p.ExeSha256 == hash) : null)
                : Packs().FirstOrDefault(p => p.Ready && !p.OptIn && p.ExeSha256 == hash);
            bool ok = hash == SupportedExeSha256 || pack != null;
            if (fresh || pack?.Id != SelectedPack?.Id)
            {
                if (pack != null) AppInfo.Log($"LMU build {hash[..8]}: Sector with build pack {pack.Id} ({pack.Name}).");
                else if (!ok) AppInfo.Log($"LMU build {hash[..8]} has no Sector module (Sector's build {SupportedExeSha256[..8]}"
                                          + $"{string.Concat(Packs().Select(p => $", pack {p.Id}{(p.Ready ? "" : " not ready")}"))}): Basic reset.");
                else if (PreferOwnModule) AppInfo.Log("Sector's build: the Active Reset module is not in this app (pack sector-ar missing) - Sector's original module.");
            }
            Select(pack);
            return ok;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Select(null);
            return true;
        }
    }

    private static void Select(BuildPack? pack)
    {
        lock (CopyLock)
        {
            if (SelectedPack?.Id == pack?.Id) return;
            SelectedPack = pack;
            _workspace = null;
        }
    }

    public static string ModuleName => $"lmu-physical-reset-v{ModuleRevision}-25661166.dll";

    /// <summary>Why the runtime cannot be used, or null when it is complete.</summary>
    public static string? Problem(string dir)
    {
        foreach (string rel in new[] { "python\\python.exe", "scripts\\sector.py", "release-manifest.json", "bin\\" + ModuleName,
                     $"compatibility\\steam-25661166-physical-reset-v{ModuleRevision}.json", "src\\python\\sector\\desktop\\reset_keymap.json",
                     PatchFile, "src\\python\\sector\\ar_sessions.py" })
            if (!File.Exists(Path.Combine(dir, rel)))
                return $"The reset runtime is incomplete ({rel} is missing). Rebuild the app or copy the reset-runtime folder again.";
        return null;
    }

    /// <summary>LMU Active Reset's changes to the runtime (see the file); part of the copy's folder name, so a changed
    /// runtime never reuses an older copy.</summary>
    public const string PatchFile = "ACTIVE-RESET-PATCHES.txt";

    private static readonly object CopyLock = new();
    private static string? _workspace;

    /// <summary>Writable copy of the runtime, one folder per runtime release (the hash of its manifest).</summary>
    public static string Workspace()
    {
        lock (CopyLock)
        {
            if (_workspace != null && Directory.Exists(_workspace)) return _workspace;   // reset to null when the pack changes
            string src = BundledDir;
            string? problem = Problem(src);
            if (problem != null) throw new InvalidOperationException(problem);
            var pack = SelectedPack;
            var id = new List<byte>(File.ReadAllBytes(Path.Combine(src, "release-manifest.json")));
            id.AddRange(File.ReadAllBytes(Path.Combine(src, PatchFile)));
            string packFiles = pack == null ? "" : Path.Combine(pack.Dir, "files");
            if (pack != null)
            {
                id.AddRange(File.ReadAllBytes(Path.Combine(pack.Dir, "build.json")));
                foreach (string f in Directory.GetFiles(packFiles, "*", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.Ordinal))
                {
                    id.AddRange(System.Text.Encoding.UTF8.GetBytes(Path.GetRelativePath(packFiles, f)));
                    id.AddRange(SHA256.HashData(File.ReadAllBytes(f)));
                }
            }
            string release = Convert.ToHexString(SHA256.HashData(id.ToArray())).ToLowerInvariant()[..16];
            string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppInfo.Name,
                "reset-runtime", pack == null ? $"sector-1.0.0-{release}" : $"sector-1.0.0-{pack.Id}-{release}");
            if (!Directory.Exists(root) || Problem(root) != null)
            {
                string staging = root + "-" + Environment.ProcessId + ".tmp";
                if (Directory.Exists(staging)) Directory.Delete(staging, true);
                CopyDir(src, staging);
                string builds = Path.Combine(staging, "builds");
                if (Directory.Exists(builds)) Directory.Delete(builds, true);   // a copy only needs its own pack's files
                if (pack != null)
                {
                    CopyDir(packFiles, staging);
                    File.WriteAllText(Path.Combine(staging, "ar-build.json"),
                        $"{{\"pack\": \"{pack.Id}\", \"app_build\": {pack.AppBuild}}}\n");
                }
                if (Directory.Exists(root)) Directory.Delete(root, true);
                Directory.Move(staging, root);
            }
            _workspace = root;
            try { Directory.SetLastWriteTimeUtc(root, DateTime.UtcNow); }        // last used (CleanUp keeps the newest)
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            if (!_cleaned)
            {
                _cleaned = true;
                _ = Task.Run(() => CleanUp(root));
            }
            return root;
        }
    }

    private static bool _cleaned;
    private const int KeepCopies = 3;

    /// <summary>v0.22.8: removes what earlier versions left behind: runtime copies (about 25 MB each; the copy in use and
    /// the last two used before it stay), and in the copy in use the listener's session folders, logs and module copies
    /// older than two weeks. A module that LMU still has loaded can't be renamed or deleted, so it is left alone.</summary>
    private static void CleanUp(string root)
    {
        static void Try(Action a) { try { a(); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } }
        int copies = 0;
        Try(() =>
        {
            var parent = new DirectoryInfo(Path.GetDirectoryName(root)!);
            foreach (var d in parent.GetDirectories("*.old"))
                Try(() => d.Delete(true));
            var old = parent.GetDirectories("sector-1.0.0-*").Where(d => !d.Name.EndsWith(".tmp", StringComparison.Ordinal) && !d.Name.EndsWith(".old", StringComparison.Ordinal)
                                                                        && !string.Equals(d.FullName, root, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(d => d.LastWriteTimeUtc).Skip(KeepCopies - 1).ToList();
            foreach (var d in old)
                Try(() =>
                {
                    // v0.22.11: LMU may still hold a module of this copy (the app was updated while it ran), and the listener
                    // checks that module's files. Opening it for writing fails while it is loaded, so the copy stays.
                    foreach (string f in Directory.GetFiles(Path.Combine(d.FullName, "bin"), "lmu-*.dll"))
                        using (File.Open(f, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
                    string gone = d.FullName + ".old";
                    Directory.Move(d.FullName, gone);        // fails as a whole while something in it is in use
                    copies++;
                    Directory.Delete(gone, true);
                });
        });
        var before = DateTime.UtcNow.AddDays(-14);
        Try(() =>
        {
            string gui = Path.Combine(root, "work", "gui");
            if (Directory.Exists(gui))
                foreach (var d in new DirectoryInfo(gui).GetDirectories().Where(d => d.LastWriteTimeUtc < before)) Try(() => d.Delete(true));
        });
        Try(() =>
        {
            string logs = Path.Combine(root, "logs");
            if (Directory.Exists(logs))
                foreach (var f in new DirectoryInfo(logs).GetFiles().Where(f => f.LastWriteTimeUtc < before)) Try(f.Delete);
        });
        Try(() =>
        {
            // the listener loads its own copy of the module each time it connects (name + 32 hex digits)
            foreach (var f in new DirectoryInfo(Path.Combine(root, "bin")).GetFiles("lmu-physical-reset-*.dll")
                         .Where(f => f.LastWriteTimeUtc < before && System.Text.RegularExpressions.Regex.IsMatch(f.Name, "-[0-9a-f]{32}\\.dll$"))) Try(f.Delete);
        });
        if (copies > 0) AppInfo.Log($"Removed {copies} old copies of the reset runtime.");
        // folders of two finished tests (v0.20.4, v0.20.5)
        foreach (string dir in new[] { "layouts", "launcher-probe" })
            Try(() => { string d = Path.Combine(BasicReset.Root, "car-state", dir); if (Directory.Exists(d)) Directory.Delete(d, true); });
    }

    private static void CopyDir(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (string d in Directory.GetDirectories(from, "*", SearchOption.AllDirectories))
            Directory.CreateDirectory(Path.Combine(to, Path.GetRelativePath(from, d)));
        foreach (string f in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
            File.Copy(f, Path.Combine(to, Path.GetRelativePath(from, f)), true);
    }

    public sealed record Key(string Name, int VirtualKey, string Label);

    private static List<Key>? _keys;

    /// <summary>The keys the reset listener accepts (single keys, no modifiers).</summary>
    public static List<Key> Keys()
    {
        if (_keys != null) return _keys;
        var outp = new List<Key>();
        try
        {
            string path = Path.Combine(BundledDir, "src", "python", "sector", "desktop", "reset_keymap.json");
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            foreach (var e in doc.RootElement.EnumerateArray())
                outp.Add(new Key(e.GetProperty("name").GetString() ?? "", e.GetProperty("virtual_key").GetInt32(),
                    e.TryGetProperty("label", out var l) ? l.GetString() ?? "" : ""));
        }
        catch (Exception e) when (e is IOException or JsonException or KeyNotFoundException or InvalidOperationException)
        {
            for (int i = 1; i <= 12; i++) outp.Add(new Key("F" + i, 111 + i, "F" + i));
        }
        _keys = outp;
        return outp;
    }

    public static Key? FindKey(string? name) =>
        name == null ? null : Keys().FirstOrDefault(k => string.Equals(k.Name, name, StringComparison.OrdinalIgnoreCase));
}
