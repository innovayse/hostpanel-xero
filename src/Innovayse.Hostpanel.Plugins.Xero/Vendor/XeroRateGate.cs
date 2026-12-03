namespace Innovayse.Hostpanel.Plugins.Xero.Vendor;

/// <summary>
/// Keeps the plugin inside the Accounting API limits of one organisation: at most five calls at once, and no call while
/// Xero has asked to wait (a 429 with <c>Retry-After</c>) or the minute's allowance is spent
/// (<c>X-MinLimit-Remaining: 0</c>). A call refused here never reaches Xero; it fails as <see cref="XeroFault.RateLimited"/>
/// with the wait, so the record stays queued and the host redelivers it later.
/// </summary>
public sealed class XeroRateGate : IDisposable
{
    /// <summary>The most calls Xero accepts at once per organisation.</summary>
    public const int MaxConcurrentCalls = 5;

    /// <summary>The wait after a 429 that names none, and after the minute's allowance is spent.</summary>
    public static readonly TimeSpan DefaultPause = TimeSpan.FromSeconds(60);

    /// <summary>Limits the calls in flight.</summary>
    private readonly SemaphoreSlim _slots = new(MaxConcurrentCalls, MaxConcurrentCalls);

    /// <summary>The clock.</summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>Guards <see cref="_pausedUntil"/>.</summary>
    private readonly object _gate = new();

    /// <summary>No call is made before this moment.</summary>
    private DateTimeOffset _pausedUntil = DateTimeOffset.MinValue;

    /// <summary>Initializes the gate.</summary>
    /// <param name="timeProvider">The clock.</param>
    public XeroRateGate(TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        _timeProvider = timeProvider;
    }

    /// <summary>Waits for a free slot.</summary>
    /// <param name="ct">The cancellation token.</param>
    /// <returns>The slot; disposing it frees it.</returns>
    /// <exception cref="XeroApiException">Thrown with <see cref="XeroFault.RateLimited"/> while Xero asked to wait.</exception>
    public async Task<IDisposable> EnterAsync(CancellationToken ct)
    {
        ThrowIfPaused();
        await _slots.WaitAsync(ct);
        try
        {
            ThrowIfPaused();
        }
        catch
        {
            _slots.Release();
            throw;
        }

        return new Slot(_slots);
    }

    /// <summary>Learns from an answer: a 429 or a spent minute pauses further calls.</summary>
    /// <param name="response">The answer.</param>
    public void Observe(VendorResponse response)
    {
        ArgumentNullException.ThrowIfNull(response);

        TimeSpan? pause = response.Status == 429
            ? response.RetryAfter ?? DefaultPause
            : response.MinLimitRemaining == 0 ? DefaultPause : null;
        if (pause is null)
        {
            return;
        }

        var until = _timeProvider.GetUtcNow().Add(pause.Value);
        lock (_gate)
        {
            if (until > _pausedUntil)
            {
                _pausedUntil = until;
            }
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _slots.Dispose();
    }

    /// <summary>Fails when calls are paused.</summary>
    /// <exception cref="XeroApiException">Thrown with <see cref="XeroFault.RateLimited"/>.</exception>
    private void ThrowIfPaused()
    {
        DateTimeOffset until;
        lock (_gate)
        {
            until = _pausedUntil;
        }

        var wait = until - _timeProvider.GetUtcNow();
        if (wait > TimeSpan.Zero)
        {
            throw new XeroApiException(XeroFault.RateLimited, retryAfter: wait);
        }
    }

    /// <summary>A held slot.</summary>
    private sealed class Slot : IDisposable
    {
        /// <summary>The semaphore the slot came from.</summary>
        private readonly SemaphoreSlim _owner;

        /// <summary>Whether the slot was already freed.</summary>
        private int _freed;

        /// <summary>Initializes the slot.</summary>
        /// <param name="owner">The semaphore.</param>
        public Slot(SemaphoreSlim owner)
        {
            _owner = owner;
        }

        /// <inheritdoc />
        public void Dispose()
        {
            if (Interlocked.Exchange(ref _freed, 1) == 0)
            {
                _owner.Release();
            }
        }
    }
}
