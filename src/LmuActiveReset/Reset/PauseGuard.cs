// LMU Active Reset - (c) 2026 anonymous developer.
using System.Diagnostics;
using System.Globalization;
using System.IO.MemoryMappedFiles;
using InactiveReset.Core;

namespace LmuActiveReset.Reset;

/// <summary>
/// v0.24.0: makes sure the pause after a restore (<see cref="ResumeHold"/>) always ends. The app starts a second, windowless
/// copy of itself that only watches: when the app is gone (crash, force-closed) or hangs during a countdown, it switches
/// LMU's physics on again. It touches that one byte only, only while the app says the pause is its own, and it ends with
/// the app or with LMU. Both share "Local\AR_PauseGuard_&lt;LMU pid&gt;_&lt;app pid&gt;".
/// </summary>
public static class PauseGuard
{
    private const string Switch = "--pause-guard";
    private const uint Magic = 0x44474150;                       // "PAGD"
    private const int Size = 64, OwnedAt = 8, ReadyAt = 12, BeatAt = 16;
    private const long HungMs = 3000;

    private static string Name(int lmu, int app) => $"Local\\AR_PauseGuard_{lmu}_{app}";

    /// <summary>The app's side: starts the watcher and tells it when the pause is ours.</summary>
    public sealed class Link : IDisposable
    {
        private readonly MemoryMappedFile _map;
        private readonly MemoryMappedViewAccessor _view;
        private readonly Process? _process;

        public Link(int lmu, ulong address)
        {
            int app = Environment.ProcessId;
            _map = MemoryMappedFile.CreateOrOpen(Name(lmu, app), Size);
            _view = _map.CreateViewAccessor(0, Size);
            _view.Write(OwnedAt, 0);
            _view.Write(ReadyAt, 0);
            Beat();
            _view.Write(0, Magic);
            string exe = Environment.ProcessPath ?? throw new InvalidOperationException("the app's own path is unknown");
            var psi = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true };
            foreach (string a in new[] { Switch, lmu.ToString(CultureInfo.InvariantCulture), app.ToString(CultureInfo.InvariantCulture), address.ToString(CultureInfo.InvariantCulture) })
                psi.ArgumentList.Add(a);
            _process = Process.Start(psi);
        }

        public bool Ready
        {
            get
            {
                try { return _process is { HasExited: false } && _view.ReadInt32(ReadyAt) == 1; }
                catch (Exception e) when (e is InvalidOperationException or ObjectDisposedException) { return false; }
            }
        }

        public void Beat() => _view.Write(BeatAt, Environment.TickCount64);

        public void Own(bool on)
        {
            Beat();
            _view.Write(OwnedAt, on ? 1 : 0);
        }

        public void Dispose()
        {
            _view.Write(ReadyAt, -1);                             // asks the watcher to end
            _view.Dispose();
            _map.Dispose();
            _process?.Dispose();
        }
    }

    /// <summary>True when this process was started as the watcher; returns when its work is over.</summary>
    public static bool RunIfAsked(string[] args)
    {
        if (args.Length != 4 || args[0] != Switch) return false;
        try
        {
            if (int.TryParse(args[1], NumberStyles.None, CultureInfo.InvariantCulture, out int lmu) &&
                int.TryParse(args[2], NumberStyles.None, CultureInfo.InvariantCulture, out int app) &&
                ulong.TryParse(args[3], NumberStyles.None, CultureInfo.InvariantCulture, out ulong address))
                Watch(lmu, app, address);
        }
        catch (Exception e) { AppInfo.Log("Pause guard: " + e.Message); }
        return true;
    }

    private static void Watch(int lmu, int app, ulong address)
    {
        using var map = MemoryMappedFile.OpenExisting(Name(lmu, app));
        using var view = map.CreateViewAccessor(0, Size);
        if (view.ReadUInt32(0) != Magic) return;
        using var game = Process.GetProcessById(lmu);
        using var owner = Process.GetProcessById(app);
        if (game.ProcessName != GameSession.ProcessName) return;
        using var memory = ProcessMemory.OpenWrite(lmu);
        memory.RequireWritableDataPage(address, 1);
        if (view.ReadInt32(ReadyAt) != 0) return;
        view.Write(ReadyAt, 1);
        while (!game.HasExited)
        {
            bool gone = owner.WaitForExit(100);
            bool mine = view.ReadInt32(OwnedAt) == 1;
            bool asked = view.ReadInt32(ReadyAt) != 1;
            if (mine && (gone || asked || Environment.TickCount64 - view.ReadInt64(BeatAt) > HungMs))
            {
                if (memory.ReadByte(address) == 1) memory.WriteVerified(address, new byte[] { 0 });
                view.Write(OwnedAt, 0);
                AppInfo.Log("Pause guard: the app " + (gone ? "closed" : asked ? "stopped" : "did not answer") + " during the pause after a restore - LMU runs again.");
            }
            if (gone || asked) return;
        }
    }
}
