// LMU Active Reset - (c) 2026 anonymous developer.
using System.Diagnostics;

namespace LmuActiveReset.Reset;

/// <summary>
/// The pit test (v0.12.0-test, read-only): runs sector\research\ar_pit_probe.py, which keeps Sector's snapshot observer
/// in LMU and compares the car's full physics state at every save, after LMU rebuilt the car (pits / garage) and after
/// every restore. Only with the pit test switched on and only on the LMU build Sector's module was made for; Sector's
/// own exact restore is off meanwhile (both hook the same function), so saves and restores use the position restore.
/// </summary>
public sealed class PitProbe
{
    private readonly object _lock = new();
    private Process? _process;
    private int _pid;
    private DateTime _startedAt;

    /// <summary>The pit test's report (written by the runner; part of the Copy log).</summary>
    public static string LogFile => Path.Combine(BasicReset.Root, "car-state", "pit-test.log");

    public bool Running { get { lock (_lock) return _process is { HasExited: false }; } }

    /// <summary>The runner's process id (0 = none): it runs from the reset runtime too, and must not count as a second
    /// listener (GameProcesses.OtherResetTool).</summary>
    public static volatile int CurrentPid;

    /// <summary>Runs the probe for this LMU process (does nothing while it already runs for it).</summary>
    public void Ensure(int pid)
    {
        lock (_lock)
        {
            if (_process is { HasExited: false } && _pid == pid) return;
            if (_pid == pid && DateTime.UtcNow - _startedAt < TimeSpan.FromSeconds(30)) return;   // it ended: not again at once
            StopLocked();
            string root = ResetRuntime.Workspace();
            string python = Path.Combine(root, "python", "python.exe");
            if (!File.Exists(Path.Combine(root, "bin", "lmu-snapshot-observer-25661166-v28.dll"))) return;
            Directory.CreateDirectory(Path.GetDirectoryName(LogFile)!);
            var psi = new ProcessStartInfo(python)
            {
                WorkingDirectory = root,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = new System.Text.UTF8Encoding(false),
                StandardErrorEncoding = new System.Text.UTF8Encoding(false),
            };
            foreach (string a in new[] { Path.Combine(root, "scripts", "sector.py"), "research.ar_pit_probe", "--pid", pid.ToString(System.Globalization.CultureInfo.InvariantCulture), "--log", LogFile })
                psi.ArgumentList.Add(a);
            psi.Environment["PYTHONUTF8"] = "1";
            psi.Environment["PYTHONDONTWRITEBYTECODE"] = "1";
            var p = new Process { StartInfo = psi };
            p.OutputDataReceived += (_, _) => { };
            p.ErrorDataReceived += (_, e) => { if (!string.IsNullOrWhiteSpace(e.Data)) AppInfo.Log("Pit test: " + e.Data); };
            try
            {
                p.Start();
                p.BeginOutputReadLine();
                p.BeginErrorReadLine();
                _process = p;
                _pid = pid;
                _startedAt = DateTime.UtcNow;
                CurrentPid = p.Id;
            }
            catch (Exception e) when (e is not OutOfMemoryException) { AppInfo.Log("Pit test: " + e.Message); p.Dispose(); }
        }
    }

    /// <summary>"save" or "restore": the runner compares the car's state at that moment.</summary>
    public void Send(string command)
    {
        lock (_lock)
        {
            if (_process is not { HasExited: false } p) return;
            try { p.StandardInput.WriteLine(command); p.StandardInput.Flush(); }
            catch (Exception e) when (e is IOException or InvalidOperationException) { /* the runner ended */ }
        }
    }

    /// <summary>Stops the runner and waits (max. 4 s) so the observer's hook is off before Sector's own can go on.</summary>
    public void Stop() { lock (_lock) StopLocked(); }

    private void StopLocked()
    {
        var p = _process;
        _process = null;
        if (p == null) return;
        CurrentPid = 0;
        try
        {
            if (!p.HasExited)
            {
                try { p.StandardInput.WriteLine("quit"); p.StandardInput.Flush(); } catch (Exception e) when (e is IOException or InvalidOperationException) { }
                if (!p.WaitForExit(2500)) p.Kill();
                // the observer disables its hook within 2 s of the last heartbeat
                Thread.Sleep(1500);
            }
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        finally { p.Dispose(); }
    }
}
