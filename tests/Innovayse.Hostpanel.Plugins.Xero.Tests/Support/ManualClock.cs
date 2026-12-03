namespace Innovayse.Hostpanel.Plugins.Xero.Tests.Support;

/// <summary>A clock the test sets; timers stay the system's, so the HTTP deadlines still work.</summary>
internal sealed class ManualClock : TimeProvider
{
    /// <summary>The current time.</summary>
    private DateTimeOffset _now;

    /// <summary>Initializes the clock.</summary>
    /// <param name="now">The start time.</param>
    public ManualClock(DateTimeOffset now)
    {
        _now = now;
    }

    /// <inheritdoc />
    public override DateTimeOffset GetUtcNow()
    {
        return _now;
    }

    /// <summary>Moves the clock forward.</summary>
    /// <param name="elapsed">How far.</param>
    public void Advance(TimeSpan elapsed)
    {
        _now = _now.Add(elapsed);
    }
}
