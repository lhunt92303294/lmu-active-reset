// LMU Active Reset - (c) 2026 anonymous developer.
using InactiveReset.Core;

namespace LmuActiveReset.Reset;

/// <summary>
/// v0.16.0: no restore of a car that lost a wheel or a part, or that has damage the restore can't undo. Restoring a car
/// with a wheel off wrote an attached wheel's state into a car whose wheel was gone: the force feedback went wild and LMU
/// crashed. Watches LMU's own telemetry (shared memory: mDetached, the wheels' mDetached, mDentSeverity, mFlat) about
/// ten times a second and keeps the reason in a file the reset listener reads before every restore (ar_pit.py
/// app_damage); the app's own restores (through the pits, position restore) ask <see cref="Check"/>.
/// </summary>
public sealed class DamageGuard : IDisposable
{
    private readonly object _lock = new();
    private readonly Func<string?> _layout;
    private readonly Func<bool> _bodywork;
    private Timer? _timer;
    private SharedMemoryReader? _reader;
    private string? _flag;
    private string? _written;
    private DateTime _retryAt = DateTime.MinValue;
    private CarTelemetry? _last;
    private byte[] _dentsAtSave = new byte[8];
    private bool[] _flatAtSave = new bool[4];
    private string? _vehicle;
    private readonly SessionClock _clock = new();

    /// <summary>v0.24.2: LMU's session was restarted (called from the watch's own thread).</summary>
    public Action? SessionRestarted { get; set; }

    /// <param name="layout">LMU's shared-memory layout file (null while it isn't there yet).</param>
    /// <param name="bodywork">Does the exact restore in use undo bodywork damage (Sector's build)?</param>
    public DamageGuard(Func<string?> layout, Func<bool> bodywork)
    {
        _layout = layout;
        _bodywork = bodywork;
        // v0.16.4: always watching while the app runs - the lap record (LapRecord) needs every lap, whatever the engine
        _timer = new Timer(_ => Tick(), null, 1000, 100);
    }

    /// <summary>For the Copy log: what the listener is told now (null = nothing blocks the restore).</summary>
    public string? Current { get { lock (_lock) return _written; } }

    /// <summary>The file the listener reads (AR_DAMAGE_FLAG).</summary>
    public static string FlagPath(string session) => Path.Combine(session, "ar-damage");

    public void Start(string session)
    {
        lock (_lock)
        {
            _flag = FlagPath(session);
            _written = null;
            ResetBaseline();
        }
    }

    /// <summary>The listener stopped: no flag file any more (the watch itself goes on for the lap record).</summary>
    public void Stop()
    {
        lock (_lock)
        {
            WriteFlag(null);
            _flag = null;
        }
    }

    /// <summary>A checkpoint was saved: the damage the car has now is part of it.</summary>
    public void MarkSave()
    {
        lock (_lock)
        {
            var t = ReadNow() ?? _last;
            _dentsAtSave = t != null ? (byte[])t.Dents.Clone() : new byte[8];
            _flatAtSave = t != null ? (bool[])t.Flat.Clone() : new bool[4];
            _vehicle = t?.VehicleName;
        }
    }

    /// <summary>No checkpoint of the current car (another car or session, a loaded saved checkpoint): compare with an
    /// undamaged car.</summary>
    public void ResetBaseline()
    {
        lock (_lock) { _dentsAtSave = new byte[8]; _flatAtSave = new bool[4]; _vehicle = null; }
    }

    /// <summary>Why the car can't be restored now, or null. <paramref name="exact"/>: Sector's exact restore (it restores
    /// punctures, and bodywork on a build with the bodywork port); otherwise the position restore, which undoes no damage.</summary>
    /// <param name="undamaged">v0.22.8: compare with an undamaged car (a saved checkpoint), not with the last save.</param>
    public string? Check(bool exact, bool undamaged = false)
    {
        lock (_lock) return Reason(ReadNow() ?? _last, exact, undamaged);
    }

    private string? Reason(CarTelemetry? t, bool exact, bool undamaged = false)
    {
        if (t == null) return null;
        string? what = null;
        if (t.WheelDetached.Any(d => d)) what = "a wheel has come off";
        else if (t.Detached) what = "a part of the car has come off";
        else
        {
            bool sameCar = !undamaged && (_vehicle == null || _vehicle == t.VehicleName);
            bool newDent = Enumerable.Range(0, 8).Any(i => t.Dents[i] > (sameCar ? _dentsAtSave[i] : 0));
            bool newFlat = Enumerable.Range(0, 4).Any(i => t.Flat[i] && !(sameCar && _flatAtSave[i]));
            if (newDent && !(exact && _bodywork())) what = "the car was damaged since the save";
            else if (newFlat && !exact) what = "a tyre went flat since the save";
        }
        return what == null ? null
            : "Restore rejected: " + what + " - the restore can't undo that. Repair the car in the pits (or restart the session), then save again.";
    }

    private void Tick()
    {
        if (!Monitor.TryEnter(_lock)) return;
        try
        {
            var t = ReadNow();
            if (t != null) LapRecord.Observe(t);
            if (t != null && _clock.Observe(t.ElapsedTime)) Task.Run(() => SessionRestarted?.Invoke());
            if (_flag == null) return;
            WriteFlag(Reason(t, exact: true));
        }
        catch (Exception e) when (e is not OutOfMemoryException) { AppInfo.Log("Damage check: " + e.Message); }
        finally { Monitor.Exit(_lock); }
    }

    private CarTelemetry? ReadNow()
    {
        try
        {
            if (_reader == null)
            {
                if (DateTime.UtcNow < _retryAt) return null;
                string? layout = _layout();
                if (layout == null || !File.Exists(layout)) { _retryAt = DateTime.UtcNow.AddSeconds(5); return null; }
                _reader = new SharedMemoryReader(SharedMemoryOffsets.Load(layout));
            }
            _last = _reader.ReadCar();
            return _last;
        }
        catch (Exception e) when (e is SharedMemoryException or IOException or InvalidOperationException or ObjectDisposedException
                                      or System.Text.Json.JsonException or KeyNotFoundException or ArgumentException)
        {
            _reader?.Dispose();
            _reader = null;
            _last = null;
            _retryAt = DateTime.UtcNow.AddSeconds(2);
            return null;
        }
    }

    private void WriteFlag(string? reason)
    {
        if (_flag == null || reason == _written) return;
        try
        {
            if (reason != null)
            {
                File.WriteAllText(_flag + ".tmp", reason);
                File.Move(_flag + ".tmp", _flag, true);
                AppInfo.Log("Damage check: " + reason);
            }
            else if (File.Exists(_flag)) File.Delete(_flag);
            _written = reason;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _timer?.Dispose();
            _timer = null;
            WriteFlag(null);
            _flag = null;
            _reader?.Dispose();
            _reader = null;
        }
    }
}
