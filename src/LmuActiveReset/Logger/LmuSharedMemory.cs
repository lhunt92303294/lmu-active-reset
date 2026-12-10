// LMU Active Reset - (c) 2026 anonymous developer.
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace LmuActiveReset.Logger;

/// <summary>
/// Read-only access to LMU's official shared memory ("LMU_Data", from LMU's SharedMemoryInterface SDK). Copies of the
/// player's frame are taken under the SDK's own lock (the "LMU_SharedMemoryLockData" words), the same way the SDK's
/// readers do; the game process itself is never touched. Offsets: SharedMemoryLayout of LMU's SDK (324824 bytes).
/// </summary>
internal sealed unsafe class LmuSharedMemory : IDisposable
{
    private const int LayoutSize = 324824;
    private const int VersionOff = 64, FfbOff = 68;                     // generic.gameVersion, generic.FFBTorque
    private const int ScoringInfoOff = 1632, VehScoringOff = 2192, VehStride = 584, MaxVehicles = 104;
    private const int TelemOff = 128464, TelemInfoOff = 128468, TelemStride = 1888;
    private const int NumVehiclesOff = ScoringInfoOff + 104, IsPlayerOff = 196;

    private nint _map, _view, _lockMap, _lockView, _wake;
    private byte* _p;
    private int* _lock;          // [0] waiters, [1] busy

    private LmuSharedMemory() { }

    /// <summary>Opens LMU's shared memory, or null while LMU (or its shared memory) is not running.</summary>
    public static LmuSharedMemory? TryOpen()
    {
        var m = new LmuSharedMemory();
        m._map = OpenFileMappingA(FileMapRead, false, "LMU_Data");
        if (m._map == 0) return null;
        m._view = MapViewOfFile(m._map, FileMapRead, 0, 0, LayoutSize);
        if (m._view == 0) { m.Dispose(); return null; }
        m._p = (byte*)m._view;
        // the SDK's lock (optional: without it the copy is taken as it is)
        m._lockMap = OpenFileMappingA(FileMapRead | FileMapWrite, false, "LMU_SharedMemoryLockData");
        if (m._lockMap != 0)
        {
            m._lockView = MapViewOfFile(m._lockMap, FileMapRead | FileMapWrite, 0, 0, 8);
            if (m._lockView != 0) m._lock = (int*)m._lockView;
            m._wake = OpenEventA(EventModifyState, false, "LMU_SharedMemoryLockEvent");
        }
        return m;
    }

    public int GameVersion => *(int*)(_p + VersionOff);
    public bool PlayerHasVehicle => _p[TelemOff + 2] != 0;
    private int PlayerIdx => _p[TelemOff + 1];

    /// <summary>The player's session time, read without the lock (only to see whether a new frame came).</summary>
    public double PeekET => PlayerIdx < MaxVehicles ? *(double*)(_p + TelemInfoOff + PlayerIdx * TelemStride + 12) : 0;

    /// <summary>The force feedback output (-1..1) LMU last sent to the wheel.</summary>
    public float PeekFfb => *(float*)(_p + FfbOff);

    /// <summary>Copies the player's frame (telemetry, scoring entry, scoring info). False when it can't be taken now.</summary>
    public bool Copy(Frame f)
    {
        if (!PlayerHasVehicle) return false;
        int idx = PlayerIdx;
        if (idx >= MaxVehicles) return false;
        if (_lock != null)
        {
            long start = Stopwatch.GetTimestamp();
            while (Interlocked.CompareExchange(ref _lock[1], 1, 0) != 0)
            {
                if (Stopwatch.GetElapsedTime(start).TotalMilliseconds > 2) return false;
                Thread.SpinWait(20);
            }
        }
        try
        {
            new ReadOnlySpan<byte>(_p + TelemInfoOff + idx * TelemStride, Frame.TelemSize).CopyTo(f.Telem);
            new ReadOnlySpan<byte>(_p + ScoringInfoOff, Frame.ScoreSize).CopyTo(f.Score);
            f.Ffb = *(float*)(_p + FfbOff);
            f.HasVeh = false;
            int n = Math.Clamp(*(int*)(_p + NumVehiclesOff), 0, MaxVehicles);
            for (int i = 0; i < n; i++)
            {
                byte* v = _p + VehScoringOff + i * VehStride;
                if (v[IsPlayerOff] == 0) continue;
                new ReadOnlySpan<byte>(v, Frame.VehSize).CopyTo(f.Veh);
                f.HasVeh = true;
                break;
            }
        }
        finally
        {
            if (_lock != null)
            {
                Interlocked.Exchange(ref _lock[1], 0);
                if (Volatile.Read(ref _lock[0]) > 0 && _wake != 0) SetEvent(_wake);
            }
        }
        f.Ticks = Stopwatch.GetTimestamp();
        return true;
    }

    public void Dispose()
    {
        if (_view != 0) { UnmapViewOfFile(_view); _view = 0; _p = null; }
        if (_lockView != 0) { UnmapViewOfFile(_lockView); _lockView = 0; _lock = null; }
        foreach (var h in new[] { _map, _lockMap, _wake }) if (h != 0) CloseHandle(h);
        _map = _lockMap = _wake = 0;
    }

    private const uint FileMapRead = 4, FileMapWrite = 2, EventModifyState = 2;

    [DllImport("kernel32.dll", CharSet = CharSet.Ansi, SetLastError = true)]
    private static extern nint OpenFileMappingA(uint access, bool inherit, string name);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern nint MapViewOfFile(nint mapping, uint access, uint high, uint low, nuint size);
    [DllImport("kernel32.dll")]
    private static extern bool UnmapViewOfFile(nint view);
    [DllImport("kernel32.dll", CharSet = CharSet.Ansi)]
    private static extern nint OpenEventA(uint access, bool inherit, string name);
    [DllImport("kernel32.dll")]
    private static extern bool SetEvent(nint handle);
    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(nint handle);
}

/// <summary>A 1 ms wait (a high-resolution waitable timer; Sleep(1) where Windows has none).</summary>
internal sealed class MillisecondTimer : IDisposable
{
    private nint _timer;

    public MillisecondTimer()
    {
        _timer = CreateWaitableTimerExW(0, null, 0x2 /* CREATE_WAITABLE_TIMER_HIGH_RESOLUTION */, 0x1F0003);
    }

    public void Wait()
    {
        if (_timer != 0)
        {
            long due = -10_000;   // 1 ms, relative, in 100 ns units
            if (SetWaitableTimer(_timer, ref due, 0, 0, 0, false)) { WaitForSingleObject(_timer, 50); return; }
        }
        Thread.Sleep(1);
    }

    public void Dispose()
    {
        if (_timer != 0) { CloseHandle(_timer); _timer = 0; }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern nint CreateWaitableTimerExW(nint attributes, string? name, uint flags, uint access);
    [DllImport("kernel32.dll")]
    private static extern bool SetWaitableTimer(nint timer, ref long due, int period, nint completion, nint arg, bool resume);
    [DllImport("kernel32.dll")]
    private static extern uint WaitForSingleObject(nint handle, uint ms);
    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(nint handle);
}
