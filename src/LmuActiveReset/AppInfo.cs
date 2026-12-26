// LMU Active Reset - (c) 2026 anonymous developer.
using System.Diagnostics;

namespace LmuActiveReset;

/// <summary>App name, version, folders and the error log.</summary>
public static class AppInfo
{
    public const string Name = "LMU Active Reset", ShortName = "Active Reset", Id = "LmuActiveReset";
    public const string Version = "0.22.10";

    /// <summary>Only one copy runs at a time (two copies would each start a reset listener).</summary>
    public const string MutexName = @"Local\" + Id + ".SingleInstance";

    public const string Author = "Anonymous developer";

    /// <summary>Folder of the .exe (web front end, reset runtime and licence files sit next to it).</summary>
    public static string AppDir => AppContext.BaseDirectory;

    private static string? _configDir;

    /// <summary>%APPDATA%\LMU Active Reset (settings, sounds, error.log).</summary>
    public static string ConfigDir
    {
        get
        {
            if (_configDir != null) return _configDir;
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            string d = Path.Combine(appData, Name);
            try
            {
                Directory.CreateDirectory(d);
            }
            catch { d = Path.GetTempPath(); }
            _configDir = d;
            return d;
        }
    }

    private static readonly object LogLock = new();

    public static void Log(string text)
    {
        try
        {
            lock (LogLock)
            {
                string file = Path.Combine(ConfigDir, "error.log");
                // v0.22.8: a full log (2 MB) becomes error.old.log and a new one starts
                if (File.Exists(file) && new FileInfo(file).Length > 2_000_000) File.Move(file, Path.Combine(ConfigDir, "error.old.log"), true);
                File.AppendAllText(file, $"--- {DateTime.Now:yyyy-MM-dd HH:mm:ss}\n{text}\n");
            }
        }
        catch { /* ignore */ }
    }

    /// <summary>Open a file or folder with the default program; reveal = select the file in Explorer.</summary>
    public static void OpenPath(string path, bool reveal = false)
    {
        try
        {
            if (reveal && File.Exists(path))
                Process.Start(new ProcessStartInfo("explorer.exe", "/select,\"" + Path.GetFullPath(path) + "\"") { UseShellExecute = true });
            else
                Process.Start(new ProcessStartInfo(reveal ? (Path.GetDirectoryName(path) ?? path) : path) { UseShellExecute = true });
        }
        catch (Exception e) { Log("Open " + path + ": " + e.Message); }
    }
}
