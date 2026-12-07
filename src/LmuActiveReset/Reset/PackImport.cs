// LMU Active Reset - (c) 2026 anonymous developer.
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace LmuActiveReset.Reset;

/// <summary>
/// v0.15.0: imports extra build packs from an encrypted file made by the release workflow ("Build the extras": the
/// file extras-&lt;version&gt;.bin, or the artifact .zip that holds it). Format "ARX1": magic (4), salt (16), PBKDF2-SHA256
/// iterations (int32), nonce (12), tag (16), AES-256-GCM ciphertext (the magic is the associated data). The plain text is
/// a zip: manifest.json {app_version, ok, packs}, build-log.txt and packs\&lt;id&gt;\ (build.json, files\, car-seeds.json).
/// The packs go to ResetRuntime.ImportedDir and are only used with the app version they were made for.
/// </summary>
public static class PackImport
{
    private static readonly byte[] Magic = Encoding.ASCII.GetBytes("ARX1");
    private const long MaxFile = 300L * 1024 * 1024;

    /// <summary>v0.15.1: the build pack file that comes with the app (made by the release build), and its marker.</summary>
    public static string BundledFile => Path.Combine(ResetRuntime.BundledDir, "extras.bin");
    private static string BundledMarker => Path.Combine(ResetRuntime.ImportedDir, ".bundled-" + AppInfo.Version);

    /// <summary>v0.15.1: installs the build packs that come with this app version, once per version (the key is given to
    /// the program by the release build). Quiet: problems only go to the app log. True when packs were installed.</summary>
    public static bool InstallBundled()
    {
        try
        {
            if (!File.Exists(BundledFile)) return false;
            string? key = typeof(PackImport).Assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyMetadataAttribute), false)
                .OfType<System.Reflection.AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == "ExtrasKey")?.Value;
            if (string.IsNullOrEmpty(key)) { AppInfo.Log("Bundled build packs: this program has no key for them."); return false; }
            string stamp = new FileInfo(BundledFile).Length + " " + File.GetLastWriteTimeUtc(BundledFile).Ticks;
            if (File.Exists(BundledMarker) && File.ReadAllText(BundledMarker) == stamp) return false;
            var ids = Import(BundledFile, key);
            foreach (string id in ids) File.WriteAllText(Path.Combine(ResetRuntime.ImportedDir, id, ".bundled"), AppInfo.Version);
            RemoveOutdated();
            File.WriteAllText(BundledMarker, stamp);
            foreach (string old in Directory.GetFiles(ResetRuntime.ImportedDir, ".bundled-*"))
                if (old != BundledMarker) File.Delete(old);
            AppInfo.Log($"Bundled build packs installed: {ids.Count}.");
            return true;
        }
        catch (Exception e) when (e is UserError or IOException or UnauthorizedAccessException)
        {
            AppInfo.Log("Bundled build packs: " + e.Message);
            return false;
        }
    }

    /// <summary>The build log of the last imported file (also for the Copy log).</summary>
    public static string LastLogPath => Path.Combine(ResetRuntime.ImportedDir, "last-import-build-log.txt");

    /// <summary>Imports the packs of the file; returns their ids. Throws UserError with a plain reason.</summary>
    public static List<string> Import(string path, string key)
    {
        if (string.IsNullOrWhiteSpace(key)) throw new UserError("Enter the key that goes with the file.");
        var fi = new FileInfo(path);
        if (!fi.Exists) throw new UserError("That file does not exist.");
        if (fi.Length > MaxFile) throw new UserError("That file is too big to be a build pack file.");
        byte[] data = File.ReadAllBytes(fi.FullName);
        if (data.Length > 4 && data[0] == (byte)'P' && data[1] == (byte)'K') data = FromZip(data);   // the artifact download
        byte[] plain = Decrypt(data, key.Trim());

        string temp = Path.Combine(Path.GetTempPath(), "lmu-ar-import-" + Guid.NewGuid().ToString("N"));
        try
        {
            Extract(plain, temp);
            Directory.CreateDirectory(ResetRuntime.ImportedDir);
            string log = Path.Combine(temp, "build-log.txt");
            if (File.Exists(log)) File.Copy(log, LastLogPath, true);
            using var manifest = JsonDocument.Parse(File.ReadAllText(Path.Combine(temp, "manifest.json")));
            var m = manifest.RootElement;
            string made = m.GetProperty("app_version").GetString() ?? "";
            if (!(m.TryGetProperty("ok", out var ok) && ok.ValueKind == JsonValueKind.True))
                throw new UserError("This file holds no working build pack: its build failed. The build log is in the Copy log - send it.");
            if (made != AppInfo.Version)
                throw new UserError($"This file was made for LMU Active Reset {made}, this is {AppInfo.Version}. Import the file of this version.");
            string packsDir = Path.Combine(temp, "packs");
            var dirs = Directory.Exists(packsDir) ? Directory.GetDirectories(packsDir) : Array.Empty<string>();
            if (dirs.Length == 0) throw new UserError("This file holds no build pack.");
            var ids = new List<string>();
            foreach (string d in dirs)
            {
                string id = Path.GetFileName(d);
                if (!Regex.IsMatch(id, "^[a-z0-9][a-z0-9.-]{2,40}$") || id == "sector-ar") throw new UserError($"This file holds a pack with an unusable name ({id}).");
                var pack = ResetRuntime.ReadPack(d, imported: true);
                if (pack is not { Ready: true }) throw new UserError($"The pack {id} in this file is not complete{(pack?.Note is { Length: > 0 } n ? " (" + n + ")" : "")}.");
                ids.Add(id);
            }
            foreach (string d in dirs)
            {
                string target = Path.Combine(ResetRuntime.ImportedDir, Path.GetFileName(d));
                if (Directory.Exists(target)) Directory.Delete(target, true);
                CopyDir(d, target);
            }
            AppInfo.Log($"Imported build packs {string.Join(", ", ids)} (made with app {made}).");
            return ids;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or KeyNotFoundException or InvalidOperationException or InvalidDataException)
        {
            throw new UserError("The build packs could not be imported: " + e.Message);
        }
        finally
        {
            try { if (Directory.Exists(temp)) Directory.Delete(temp, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    /// <summary>Removes the imported packs that this app version cannot use (made for another version).</summary>
    public static int RemoveOutdated()
    {
        int n = 0;
        if (!Directory.Exists(ResetRuntime.ImportedDir)) return 0;
        foreach (string d in Directory.GetDirectories(ResetRuntime.ImportedDir))
            if (ResetRuntime.ReadPack(d, imported: true) is not { Ready: true })
                try { Directory.Delete(d, true); n++; } catch (IOException) { } catch (UnauthorizedAccessException) { }
        return n;
    }

    private static byte[] FromZip(byte[] data)
    {
        try
        {
            using var zip = new ZipArchive(new MemoryStream(data), ZipArchiveMode.Read);
            var entries = zip.Entries.Where(e => e.FullName.EndsWith(".bin", StringComparison.OrdinalIgnoreCase)).ToList();
            if (entries.Count != 1) throw new UserError("This .zip does not hold one build pack file (.bin).");
            if (entries[0].Length > MaxFile) throw new UserError("That file is too big to be a build pack file.");
            using var s = entries[0].Open();
            var m = new MemoryStream();
            s.CopyTo(m);
            return m.ToArray();
        }
        catch (InvalidDataException) { throw new UserError("This .zip could not be read."); }
    }

    private static byte[] Decrypt(byte[] data, string key)
    {
        const int head = 4 + 16 + 4 + 12 + 16;
        if (data.Length <= head || !data.AsSpan(0, 4).SequenceEqual(Magic)) throw new UserError("This is not a build pack file.");
        byte[] salt = data[4..20];
        int iterations = BitConverter.ToInt32(data, 20);
        byte[] nonce = data[24..36], tag = data[36..52], cipher = data[52..];
        if (iterations < 100_000 || iterations > 5_000_000) throw new UserError("This is not a build pack file.");
        byte[] k = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(key), salt, iterations, HashAlgorithmName.SHA256, 32);
        byte[] plain = new byte[cipher.Length];
        try
        {
            using var gcm = new AesGcm(k, 16);
            gcm.Decrypt(nonce, cipher, tag, plain, Magic);
        }
        catch (AuthenticationTagMismatchException) { throw new UserError("The key does not fit this file (or the file is damaged)."); }
        return plain;
    }

    private static void Extract(byte[] plain, string temp)
    {
        string root = Path.GetFullPath(temp) + Path.DirectorySeparatorChar;
        using var zip = new ZipArchive(new MemoryStream(plain), ZipArchiveMode.Read);
        foreach (var e in zip.Entries)
        {
            string full = Path.GetFullPath(Path.Combine(root, e.FullName.Replace('/', Path.DirectorySeparatorChar)));
            if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new UserError("This file holds an unsafe path.");
            if (e.FullName.EndsWith('/') || e.FullName.EndsWith('\\')) { Directory.CreateDirectory(full); continue; }
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            e.ExtractToFile(full, true);
        }
    }

    private static void CopyDir(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (string d in Directory.GetDirectories(from, "*", SearchOption.AllDirectories))
            Directory.CreateDirectory(Path.Combine(to, Path.GetRelativePath(from, d)));
        foreach (string f in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
            File.Copy(f, Path.Combine(to, Path.GetRelativePath(from, f)), true);
    }
}
