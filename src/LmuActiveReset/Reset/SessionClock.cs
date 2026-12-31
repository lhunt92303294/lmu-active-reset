// LMU Active Reset - (c) 2026 anonymous developer.
namespace LmuActiveReset.Reset;

/// <summary>
/// v0.24.2: recognises LMU's Restart Session: the session clock goes back and then runs on from there. A single odd
/// reading (0 while LMU loads, then the old time again) is not a restart.
/// </summary>
public sealed class SessionClock
{
    private const double Back = 1, Runs = 0.5, Step = 2;
    private double? _last, _from;           // _from: the clock went back to this time, not confirmed yet

    /// <summary>One reading of the session clock (about ten a second). True once per restart, as soon as it is certain.</summary>
    public bool Observe(double seconds)
    {
        if (!double.IsFinite(seconds) || seconds < 0) return false;
        double? last = _last;
        _last = seconds;
        if (last == null) return false;
        if (seconds + Back < last) { _from = seconds; return false; }
        if (_from is not double from) return false;
        if (seconds - last > Step) { _from = null; return false; }     // it jumped ahead: the reading before was not the clock
        if (seconds - from < Runs) return false;
        _from = null;
        return true;
    }
}
