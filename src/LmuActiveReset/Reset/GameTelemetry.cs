// LMU Active Reset - (c) 2026 anonymous developer.
// Uses overlay-reader.exe from Sector by illandiii (MIT licence): a read-only consumer of LMU's official shared-memory SDK.
using System.Diagnostics;
using System.Text.Json;

namespace LmuActiveReset.Reset;

/// <summary>
/// Knows whether the driver is on track. Runs Sector's overlay-reader (bundled in the reset runtime) at a low rate while
/// LMU is running and the status overlay wants it. The reader only reads LMU's official shared memory ("LMU_Data") -
/// it never touches the game process - and stops by itself when LMU or this app closes.
/// </summary>
public sealed class GameTelemetry : IDisposable
{
    private const string Rate = "5";                                    // frames per second; plenty for show / hide
    private static readonly TimeSpan Fresh = TimeSpan.FromSeconds(2);   // older data counts as "unknown"
    private static readonly TimeSpan ShowDelay = TimeSpan.FromMilliseconds(600);   // back on track: wait a moment (no flicker)

    private readonly object _lock = new();
    private Process? _reader;
    private int _readerFor;                 // LMU process id the reader watches
    private DateTime _nextStart = DateTime.MinValue;
    private bool _loggedProblem;

    private DateTime _frameAt = DateTime.MinValue;
    private bool _driving, _paused, _inPits;
    private DateTime _offTrackUntil = DateTime.MinValue;

    /// <summary>Call regularly with the running LMU process (or null). Starts / stops the reader as needed.</summary>
    public void Watch(int? lmuPid, bool wanted)
    {
        lock (_lock)
        {
            bool running = _reader != null && !_reader.HasExited;
            if (!wanted || lmuPid == null)
            {
                if (_reader != null) StopLocked();
                return;
            }
            if (running && _readerFor == lmuPid) return;
            if (_reader != null) StopLocked();
            if (DateTime.UtcNow < _nextStart) return;
            _nextStart = DateTime.UtcNow.AddSeconds(5);         // retry slowly if it exits again
            StartLocked(lmuPid.Value);
        }
    }

    private void StartLocked(int pid)
    {
        string exe;
        try { exe = Path.Combine(ResetRuntime.Workspace(), "bin", "overlay-reader.exe"); }
        catch (Exception e) { LogOnce("telemetry reader: " + e.Message); return; }
        if (!File.Exists(exe)) { LogOnce("telemetry reader missing: " + exe); return; }
        try
        {
            var p = new Process
            {
                StartInfo = new ProcessStartInfo(exe)
                {
                    ArgumentList = { pid.ToString(), Environment.ProcessId.ToString(), Rate },
                    UseShellExecute = false, CreateNoWindow = true,
                    RedirectStandardOutput = true, RedirectStandardInput = true,     // the reader needs a pipe as input
                    StandardOutputEncoding = System.Text.Encoding.UTF8,
                },
                EnableRaisingEvents = true,
            };
            p.OutputDataReceived += (_, e) => { if (e.Data != null) OnLine(e.Data); };
            p.Exited += (_, _) =>
            {
                int code = -1;
                try { code = p.ExitCode; } catch (InvalidOperationException) { /* ignore */ }
                if (code is 3 or 4) LogOnce("telemetry reader: LMU's shared memory is not available (exit " + code + ")");
            };
            p.Start();
            p.BeginOutputReadLine();
            _reader = p;
            _readerFor = pid;
        }
        catch (Exception e) { LogOnce("telemetry reader: " + e.Message); }
    }

    private void StopLocked()
    {
        var p = _reader;
        _reader = null;
        _frameAt = DateTime.MinValue;
        if (p == null) return;
        try
        {
            if (!p.HasExited)
            {
                try { p.StandardInput.Close(); } catch (Exception) { /* closing the pipe ends the reader */ }
                if (!p.WaitForExit(500)) p.Kill();
            }
        }
        catch (Exception) { /* already gone */ }
        finally { p.Dispose(); }
    }

    private void LogOnce(string text)
    {
        if (_loggedProblem) return;
        _loggedProblem = true;
        AppInfo.Log(text);
    }

    /// <summary>One frame of the reader: {"driving":..,"paused":..,"cars":[{"player":true,"pit":..},..]}.</summary>
    private void OnLine(string line)
    {
        try
        {
            using var doc = JsonDocument.Parse(line);
            var root = doc.RootElement;
            bool driving = root.TryGetProperty("driving", out var d) && d.ValueKind == JsonValueKind.True;
            bool paused = root.TryGetProperty("paused", out var pz) && pz.ValueKind == JsonValueKind.True;
            bool pits = false;
            if (root.TryGetProperty("cars", out var cars) && cars.ValueKind == JsonValueKind.Array)
                foreach (var c in cars.EnumerateArray())
                    if (c.TryGetProperty("player", out var pl) && pl.ValueKind == JsonValueKind.True)
                    {
                        pits = c.TryGetProperty("pit", out var pt) && pt.ValueKind == JsonValueKind.True;
                        break;
                    }
            lock (_lock)
            {
                _frameAt = DateTime.UtcNow;
                _driving = driving;
                _paused = paused;
                _inPits = pits;
                if (!driving || paused) _offTrackUntil = DateTime.UtcNow + ShowDelay;   // the pits no longer hide the overlay
            }
        }
        catch (JsonException) { /* a cut-off line: wait for the next one */ }
    }

    /// <summary>"menu" (not driving: menus, garage screen, replay, pause, and a moment after leaving them) or null = driving
    /// (on track or in the pit lane) or unknown. Unknown (no reader, no fresh data) never hides anything.</summary>
    public string? OffTrack()
    {
        lock (_lock)
        {
            var now = DateTime.UtcNow;
            if (now - _frameAt > Fresh) return null;
            if (!_driving || _paused) return "menu";
            return now < _offTrackUntil ? "menu" : null;      // just left the menu
        }
    }

    public void Dispose()
    {
        lock (_lock) StopLocked();
    }
}
