// LMU Active Reset - (c) 2026 anonymous developer.
using System.Diagnostics;
using System.IO.MemoryMappedFiles;
using InactiveReset.Core;
using LmuActiveReset.Logger;

namespace LmuActiveReset.Reset;

/// <summary>
/// v0.24.0: the pause after a restore. The car is back at the checkpoint, LMU's physics wait for a few seconds (countdown on
/// the overlay, with sounds), then the driving goes on. Uses LMU's own physics-pause switch, the one the position restore
/// already uses while it writes - no pause menu. Nothing of the restore itself changes:
///  - exact restore: the module counts its completed restores in the timing section (reset_timing.h); this class sees the
///    count go up and switches the physics off from outside;
///  - position restore: DirectReset is still in its own pause when everything is written and checked, and stays in it.
/// It never takes over a pause of the driver, and <see cref="PauseGuard"/> ends the pause when the app can't any more.
/// </summary>
public sealed class ResumeHold : IDisposable
{
    public const int MaxSeconds = 10;
    private const int CompletedAt = 64;                          // reset_timing.h: restores_completed

    private readonly Func<bool> _allowed;                        // false while Easy Anti-Cheat was seen
    private readonly Func<bool?> _menuOpen;                      // LMU's pause menu; null = no answer
    private readonly Action<string> _play;                       // "countdown" / "go"
    private readonly Action<bool> _changed;                      // true = started, false = over
    private readonly object _lock = new();
    private Armed? _armed;
    private bool _arming;
    private DateTime _retryAt = DateTime.MinValue;
    private int _seconds, _running;
    private volatile bool _skip, _menu, _disposed;
    private long _startedTicks;

    private sealed class Armed : IDisposable
    {
        public required GameSession Session;
        public required ulong Address;
        public required PauseGuard.Link Guard;
        public required int Pid;
        public volatile bool Stop, InUse;
        public Thread? Watcher;

        public void Dispose()
        {
            Stop = true;
            if (Watcher != null && Watcher != Thread.CurrentThread) Watcher.Join(3000);
            for (int i = 0; i < 300 && InUse; i++) Thread.Sleep(10);         // a position restore still in its pause: it ends it now
            Guard.Dispose();
            Session.Dispose();
        }
    }

    public ResumeHold(Func<bool> allowed, Func<bool?> menuOpen, Action<string> play, Action<bool> changed)
    {
        _allowed = allowed;
        _menuOpen = menuOpen;
        _play = play;
        _changed = changed;
    }

    /// <summary>The length of the pause in seconds, 0 = off.</summary>
    public int Seconds { get => Volatile.Read(ref _seconds); set => Volatile.Write(ref _seconds, Clamp(value)); }
    public static int Clamp(int s) => Math.Clamp(s, 0, MaxSeconds);

    public bool Active => Volatile.Read(ref _running) == 1;
    public bool MenuOpen => Active && _menu;
    public DateTime StartedAt { get; private set; } = DateTime.MinValue;
    public DateTime EndedAt { get; private set; } = DateTime.MinValue;
    public string? Problem { get; private set; }
    /// <summary>For the Copy log: exact restores seen since the app started, and what the last pause did.</summary>
    public int Seen { get; private set; }
    public string LastResult { get; private set; } = "none yet";
    public bool Ready { get { lock (_lock) return _armed is { Guard.Ready: true }; } }

    /// <summary>Seconds left, or null when no pause runs.</summary>
    public double? Remaining =>
        Active ? Math.Max(0, Seconds - Stopwatch.GetElapsedTime(Interlocked.Read(ref _startedTicks)).TotalSeconds) : null;

    /// <summary>Drive on now. A press right at the start still belongs to the restore itself.</summary>
    public void Skip()
    {
        if (Active && Stopwatch.GetElapsedTime(Interlocked.Read(ref _startedTicks)).TotalMilliseconds > 300) _skip = true;
    }

    // ------------------------------------------------------------------ getting ready
    /// <summary>Called regularly while the reset is connected: finds LMU's switch once per LMU process, in the background.</summary>
    public void Arm(int pid)
    {
        lock (_lock)
        {
            if (_disposed || _arming || DateTime.UtcNow < _retryAt) return;
            if (_armed is { } a && a.Pid == pid) return;
            _arming = true;
        }
        Task.Run(() =>
        {
            Armed? made = null;
            string? problem = null;
            try { made = Prepare(pid); }
            catch (Exception e) when (e is not OutOfMemoryException) { problem = e.Message; }
            Armed? old = null;
            lock (_lock)
            {
                _arming = false;
                if (problem != null && problem != Problem) AppInfo.Log("Pause after a restore: not available - " + problem);
                Problem = problem;
                if (made == null) _retryAt = DateTime.UtcNow.AddSeconds(15);
                else if (_disposed || Seconds == 0) old = made;
                else { old = _armed; _armed = made; }
            }
            old?.Dispose();
        });
    }

    private Armed Prepare(int pid)
    {
        return Prepare(GameSession.Attach(BasicReset.OffsetsFolder, forWriting: true), pid);
    }

    private Armed Prepare(GameSession session, int pid)
    {
        try
        {
            if (session.Process.Id != pid) throw new GateException("another LMU process is running");
            // v0.24.1: only the switch itself. The position restore's full layout can't be found while the exact restore's
            // module is active in LMU (its hooks change the code that layout is recognised by), so the pause never got ready
            ulong address = session.FindPauseFlag();
            if (session.Memory.ReadByte(address) > 1) throw new GateException("LMU's physics switch has an unexpected value");
            var a = new Armed { Session = session, Address = address, Pid = pid, Guard = new PauseGuard.Link(pid, address) };
            a.Watcher = new Thread(() => WatchExact(a)) { IsBackground = true, Name = "pause after a restore", Priority = ThreadPriority.AboveNormal };
            a.Watcher.Start();
            return a;
        }
        catch { session.Dispose(); throw; }
    }

    public void Disarm()
    {
        Armed? old;
        lock (_lock) { old = _armed; _armed = null; Problem = null; _retryAt = DateTime.MinValue; }
        old?.Dispose();
    }

    public void Dispose()
    {
        _disposed = true;
        Disarm();
    }

    // ------------------------------------------------------------------ exact restore
    private void WatchExact(Armed a)
    {
        MemoryMappedFile? map = null;
        MemoryMappedViewAccessor? view = null;
        using var timer = new MillisecondTimer();
        long last = 0;
        try
        {
            while (!a.Stop)
            {
                if (view == null)
                {
                    try
                    {
                        map = MemoryMappedFile.OpenExisting($"Local\\AR_ResetTiming_{a.Pid}", MemoryMappedFileRights.Read);
                        view = map.CreateViewAccessor(0, 128, MemoryMappedFileAccess.Read);
                        last = view.ReadInt64(CompletedAt);
                    }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                    {
                        map?.Dispose();
                        map = null;
                        Thread.Sleep(200);                        // the module isn't loaded yet, or it is Sector's original one
                        continue;
                    }
                }
                timer.Wait();
                long now = view.ReadInt64(CompletedAt);
                if (now == last) continue;
                last = now;
                Seen++;
                if (Seconds > 0 && _allowed()) Run(a, take: true);
            }
        }
        catch (Exception e) when (e is not OutOfMemoryException) { AppInfo.Log("Pause after a restore: " + e.Message); }
        finally { view?.Dispose(); map?.Dispose(); }
    }

    // ------------------------------------------------------------------ position restore
    /// <summary>Called by DirectReset when everything is written and checked and its own pause is still on. Returns when the
    /// driving goes on. Never throws: a problem only means no (or a shorter) pause.</summary>
    public void InsideRestore()
    {
        if (Seconds == 0 || !_allowed()) return;
        Armed? a;
        lock (_lock) a = _armed;
        if (a == null) { Note("not ready yet, no pause this time"); return; }
        try { Run(a, take: false); }
        catch (Exception e) when (e is not OutOfMemoryException) { AppInfo.Log("Pause after a restore: " + e.Message); }
    }

    // ------------------------------------------------------------------ the pause
    private void Run(Armed a, bool take)
    {
        if (!a.Guard.Ready) { Note("its safety check is not running, no pause this time"); return; }
        if (Interlocked.CompareExchange(ref _running, 1, 0) != 0) return;
        bool told = false, mine = false;
        string end = "over";
        a.InUse = true;
        try
        {
            _skip = _menu = false;
            Interlocked.Exchange(ref _startedTicks, Stopwatch.GetTimestamp());
            byte flag = a.Session.Memory.ReadByte(a.Address);
            if (flag != (take ? 0 : 1)) { end = "not started, LMU's physics were " + (take ? "already paused" : "running"); return; }
            mine = true;
            a.Guard.Own(true);
            if (take) a.Session.Memory.WriteVerified(a.Address, new byte[] { 1 });
            StartedAt = DateTime.UtcNow;
            told = true;
            Tell(true);
            int shown = 0;
            Task<bool?>? menu = null;
            long menuAt = 0;
            while (true)
            {
                a.Guard.Beat();
                if (a.Stop) { end = "ended by the app"; break; }
                if (a.Session.Process.HasExited) { end = "LMU closed"; break; }
                if (a.Session.Memory.ReadByte(a.Address) != 1) { end = "ended by LMU"; break; }
                // LMU's pause menu opened meanwhile: wait until it is closed, never drive on behind it
                if (menu == null && Environment.TickCount64 - menuAt > 200) { menuAt = Environment.TickCount64; menu = Task.Run(_menuOpen); }
                if (menu is { IsCompleted: true }) { _menu = menu is { IsCompletedSuccessfully: true, Result: true }; menu = null; }
                double left = Remaining ?? 0;
                if (!_menu && (_skip || left <= 0)) { end = _skip ? "ended early by the driver" : "over"; break; }
                int number = (int)Math.Ceiling(left);
                if (number != shown && number > 0) { shown = number; Sound("countdown"); }
                Thread.Sleep(4);
            }
        }
        finally
        {
            if (mine) Release(a);
            a.InUse = false;
            EndedAt = DateTime.UtcNow;
            Volatile.Write(ref _running, 0);
            if (told)
            {
                if (end is "over" or "ended early by the driver") Sound("go");
                Tell(false);
            }
            Note(FormattableString.Invariant($"{(take ? "exact" : "position")}, {end}{(told ? $", {(EndedAt - StartedAt).TotalSeconds:0.00} s" : "")}"));
        }
    }

    /// <summary>Switches LMU's physics on again, only when the guard's note says the pause is ours.</summary>
    private static void Release(Armed a)
    {
        for (int i = 0; i < 50; i++)
        {
            try
            {
                if (a.Session.Process.HasExited) break;
                if (a.Session.Memory.ReadByte(a.Address) == 1) a.Session.Memory.WriteVerified(a.Address, new byte[] { 0 });
                a.Guard.Own(false);
                return;
            }
            catch (Exception e) when (e is MemoryAccessException or InvalidOperationException) { Thread.Sleep(5); }
        }
        // still ours in the guard's note: it tries as well once the beat stops
    }

    private void Note(string result)
    {
        LastResult = result;
        AppInfo.Log("Pause after a restore: " + result + ".");
    }

    private void Sound(string name) => Task.Run(() => _play(name));

    private void Tell(bool on)
    {
        try { _changed(on); }
        catch (Exception e) when (e is not OutOfMemoryException) { AppInfo.Log("Pause after a restore: " + e.Message); }
    }
}
