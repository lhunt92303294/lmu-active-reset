// LMU Active Reset - (c) 2026 anonymous developer.
namespace LmuActiveReset;

/// <summary>A message for the user (shown in the app as an error toast).</summary>
public class UserError : Exception
{
    public UserError(string msg) : base(msg) { }
}

/// <summary>The app is busy with something else (HTTP 409 for the front end).</summary>
public sealed class BusyError : UserError
{
    public BusyError(string msg) : base(msg) { }
}
