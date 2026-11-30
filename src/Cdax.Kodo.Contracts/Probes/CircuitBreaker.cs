namespace Cdax.Kodo.Probes;

/// <summary>The three breaker states from doc 46 section 7.4.</summary>
public enum BreakerState
{
    /// <summary>Calls are admitted. Failures are counted.</summary>
    Closed,
    /// <summary>Calls are refused until the cooldown passes.</summary>
    Open,
    /// <summary>One trial call is admitted to test recovery.</summary>
    HalfOpen,
}

/// <summary>
/// The admission record a caller gets from <see cref="CircuitBreaker.TryEnter"/>. It carries the state
/// generation it was admitted under, so a call that finishes after the state changed cannot move the breaker.
/// </summary>
/// <param name="Generation">The state generation the call was admitted under.</param>
/// <param name="IsTrial">True when the call is the single half-open trial.</param>
public readonly record struct BreakerTicket(int Generation, bool IsTrial);

/// <summary>
/// A per-target circuit breaker (doc 46 section 7.4). It opens after N consecutive failures (default 5). After
/// the cooldown (default 60 seconds) it goes half-open and admits exactly one trial call. A passing trial closes
/// it; a failing trial opens it again with a new cooldown.
/// </summary>
/// <remarks>
/// Every state change happens under one lock, not Interlocked. An admission decision reads and writes several
/// fields together (state, generation, trial flag, opened-at time), and one compare-exchange cannot update them
/// as a single step. The lock is held only for those field updates, never across a probe call, so the
/// single-trial rule holds even when callers race.
/// The error-ratio window in section 7.4 is not implemented yet. Only consecutive failures open the breaker.
/// </remarks>
public sealed class CircuitBreaker
{
    /// <summary>The default number of consecutive failures that opens the breaker.</summary>
    public const int DefaultFailureThreshold = 5;

    /// <summary>The default time the breaker stays open before going half-open.</summary>
    public static readonly TimeSpan DefaultCooldown = TimeSpan.FromSeconds(60);

    private readonly object _gate = new();
    private readonly int _failureThreshold;
    private readonly TimeSpan _cooldown;
    private readonly TimeProvider _timeProvider;

    private BreakerState _state = BreakerState.Closed;
    private int _consecutiveFailures;
    private DateTimeOffset _openedAt;

    // The cooldown is measured on the monotonic timestamp, so a wall-clock step (NTP, resume from sleep) cannot hold the breaker open or close it early.
    private long _openedTimestamp;
    private readonly int _halfOpenMaxTrials;
    private readonly int _successesToClose;
    private readonly FailureRatioWindow? _ratio;
    private readonly Queue<(long Ticks, bool Failed)> _window = new();
    private int _trialsInFlight;
    private int _trialSuccesses;
    private int _generation;
    private DateTimeOffset _lastChangedAt;

    /// <summary>Creates a breaker from <see cref="CircuitBreakerOptions"/>: several half-open trials and several passing trials to close.</summary>
    /// <param name="options">The breaker settings.</param>
    /// <param name="timeProvider">The clock for the cooldown, or null for the system clock.</param>
    /// <exception cref="ArgumentOutOfRangeException">A threshold below 1, or a negative cooldown.</exception>
    public CircuitBreaker(CircuitBreakerOptions options, TimeProvider? timeProvider = null)
        : this(
            (options ?? throw new ArgumentNullException(nameof(options))).FailureThreshold,
            options.Cooldown,
            timeProvider,
            options.HalfOpenMaxTrials,
            options.SuccessesToClose,
            options.RatioWindow)
    {
    }

    /// <summary>Creates a breaker in the closed state.</summary>
    /// <param name="failureThreshold">Consecutive failures that open the breaker. At least 1.</param>
    /// <param name="cooldown">Time the breaker stays open, or null for the default.</param>
    /// <param name="timeProvider">The clock for the cooldown, or null for the system clock.</param>
    /// <exception cref="ArgumentOutOfRangeException">A threshold below 1, or a negative cooldown.</exception>
    public CircuitBreaker(int failureThreshold = DefaultFailureThreshold, TimeSpan? cooldown = null, TimeProvider? timeProvider = null)
        : this(failureThreshold, cooldown, timeProvider, 1, 1, null)
    {
    }

    private CircuitBreaker(int failureThreshold, TimeSpan? cooldown, TimeProvider? timeProvider, int halfOpenMaxTrials, int successesToClose, FailureRatioWindow? ratio)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(failureThreshold, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(halfOpenMaxTrials, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(successesToClose, 1);

        _failureThreshold = failureThreshold;
        _halfOpenMaxTrials = halfOpenMaxTrials;
        _successesToClose = successesToClose;
        _ratio = ratio?.Validated();
        _cooldown = cooldown ?? DefaultCooldown;
        ArgumentOutOfRangeException.ThrowIfLessThan(_cooldown, TimeSpan.Zero);
        _timeProvider = timeProvider ?? TimeProvider.System;
        _lastChangedAt = _timeProvider.GetUtcNow();
    }

    /// <summary>The current state. An open breaker whose cooldown has passed reads as half-open.</summary>
    public BreakerState State
    {
        get
        {
            lock (_gate)
            {
                RefreshLocked();
                return _state;
            }
        }
    }

    /// <summary>Whether <see cref="TryEnter"/> would admit a call now. Takes no trial.</summary>
    public bool WouldAllow()
    {
        lock (_gate)
        {
            RefreshLocked();
            return _state switch
            {
                BreakerState.Closed => true,
                BreakerState.HalfOpen => _trialsInFlight < _halfOpenMaxTrials,
                _ => false,
            };
        }
    }

    /// <summary>
    /// A consistent read of the breaker for a status display: its state, the consecutive failures counted since it last
    /// closed (kept while it is open or half-open), and when the state last changed. Half-open is stamped with the moment
    /// the cooldown ended, not the moment someone looked.
    /// </summary>
    public (BreakerState State, int ConsecutiveFailures, DateTimeOffset LastChangedAt) Snapshot()
    {
        lock (_gate)
        {
            RefreshLocked();
            return (_state, _consecutiveFailures, _lastChangedAt);
        }
    }

    /// <summary>
    /// Asks to make a call. Closed admits every caller. Half-open admits one trial and refuses the rest until
    /// that trial is recorded. Open refuses.
    /// </summary>
    /// <param name="ticket">The admission record when the call is admitted; otherwise default.</param>
    /// <returns>True when the call may proceed.</returns>
    public bool TryEnter(out BreakerTicket ticket)
    {
        lock (_gate)
        {
            RefreshLocked();
            switch (_state)
            {
                case BreakerState.Closed:
                    ticket = new BreakerTicket(_generation, IsTrial: false);
                    return true;

                case BreakerState.HalfOpen when _trialsInFlight < _halfOpenMaxTrials:
                    _trialsInFlight++;
                    ticket = new BreakerTicket(_generation, IsTrial: true);
                    return true;

                default:
                    ticket = default;
                    return false;
            }
        }
    }

    /// <summary>Records the outcome of an admitted call. A ticket from an earlier state is ignored.</summary>
    /// <param name="ticket">The ticket returned by <see cref="TryEnter"/>.</param>
    /// <param name="failed">True when the call failed.</param>
    public void Record(BreakerTicket ticket, bool failed)
    {
        lock (_gate)
        {
            if (ticket.Generation != _generation)
            {
                return;
            }

            if (ticket.IsTrial)
            {
                if (_trialsInFlight > 0)
                {
                    _trialsInFlight--;
                }

                if (failed)
                {
                    OpenLocked();
                }
                else if (++_trialSuccesses >= _successesToClose)
                {
                    CloseLocked();
                }

                return;
            }

            if (_ratio is { } ratio)
            {
                RecordSampleLocked(ratio, failed);
                return;
            }

            if (!failed)
            {
                _consecutiveFailures = 0;
                return;
            }

            _consecutiveFailures++;
            if (_consecutiveFailures >= _failureThreshold)
            {
                OpenLocked();
            }
        }
    }

    /// <summary>
    /// Frees the trial slot when the trial never ran, for example when the pool was full or the caller cancelled.
    /// The breaker stays half-open, so another caller can run the trial. It is not counted as a failure.
    /// </summary>
    /// <param name="ticket">The ticket of the trial that did not run.</param>
    public void ReleaseTrial(BreakerTicket ticket)
    {
        lock (_gate)
        {
            if (ticket.IsTrial && ticket.Generation == _generation && _trialsInFlight > 0)
            {
                _trialsInFlight--;
            }
        }
    }

    // Open becomes half-open once the cooldown has passed. This is the only time-driven change.
    private void RefreshLocked()
    {
        if (_state == BreakerState.Open && _timeProvider.GetElapsedTime(_openedTimestamp) >= _cooldown)
        {
            _state = BreakerState.HalfOpen;
            _lastChangedAt = _openedAt + _cooldown;
            _trialsInFlight = 0;
            _trialSuccesses = 0;
            _generation++;
        }
    }

    // Ratio mode: failures are judged over a sliding time window instead of a consecutive run. The breaker opens once the window
    // holds at least the minimum throughput and the failed share reaches the ratio.
    private void RecordSampleLocked(FailureRatioWindow ratio, bool failed)
    {
        var now = _timeProvider.GetTimestamp();
        _window.Enqueue((now, failed));
        var cutoff = now - (long)(ratio.SamplingDuration.TotalSeconds * _timeProvider.TimestampFrequency);
        while (_window.Count > 0 && _window.Peek().Ticks < cutoff)
        {
            _window.Dequeue();
        }

        if (_window.Count < ratio.MinimumThroughput)
        {
            return;
        }

        var failures = _window.Count(w => w.Failed);
        if ((double)failures / _window.Count >= ratio.FailureRatio)
        {
            OpenLocked();
        }
    }

    private void OpenLocked()
    {
        _state = BreakerState.Open;
        _openedAt = _timeProvider.GetUtcNow();
        _openedTimestamp = _timeProvider.GetTimestamp();
        _lastChangedAt = _openedAt;
        _window.Clear();
        _trialsInFlight = 0;
        _trialSuccesses = 0;
        _generation++;
    }

    private void CloseLocked()
    {
        _state = BreakerState.Closed;
        _lastChangedAt = _timeProvider.GetUtcNow();
        _window.Clear();
        _consecutiveFailures = 0;
        _trialsInFlight = 0;
        _trialSuccesses = 0;
        _generation++;
    }
}

/// <summary>
/// Tuning for <see cref="CircuitBreaker"/> beyond the single-trial default. With <see cref="HalfOpenMaxTrials"/> and
/// <see cref="SuccessesToClose"/> both 1 the breaker behaves exactly like the parameterless constructor.
/// </summary>
public sealed record CircuitBreakerOptions
{
    /// <summary>Consecutive failures that open the breaker.</summary>
    public int FailureThreshold { get; init; } = CircuitBreaker.DefaultFailureThreshold;

    /// <summary>How long the breaker stays open before going half-open.</summary>
    public TimeSpan Cooldown { get; init; } = CircuitBreaker.DefaultCooldown;

    /// <summary>How many trial calls may be in flight at once while half-open.</summary>
    public int HalfOpenMaxTrials { get; init; } = 1;

    /// <summary>How many passing trials close a half-open breaker.</summary>
    public int SuccessesToClose { get; init; } = 1;

    /// <summary>
    /// When set, the breaker opens on a failure ratio over a sliding window instead of <see cref="FailureThreshold"/>
    /// consecutive failures (doc 46 section 7.4). A success then no longer resets a run.
    /// </summary>
    public FailureRatioWindow? RatioWindow { get; init; }
}

/// <summary>The failure-ratio rule: open when, within <see cref="SamplingDuration"/>, at least <see cref="MinimumThroughput"/> calls ran and the failed share reached <see cref="FailureRatio"/>.</summary>
/// <param name="FailureRatio">The failed share that opens the breaker, above 0 and at most 1.</param>
/// <param name="MinimumThroughput">The fewest calls in the window before the ratio counts, at least 1.</param>
/// <param name="SamplingDuration">The length of the sliding window, above zero.</param>
public sealed record FailureRatioWindow(double FailureRatio, int MinimumThroughput, TimeSpan SamplingDuration)
{
    /// <summary>Checks the three values.</summary>
    public FailureRatioWindow Validated()
    {
        if (!(FailureRatio > 0 && FailureRatio <= 1))
        {
            throw new ArgumentOutOfRangeException(nameof(FailureRatio), "The failure ratio must be above 0 and at most 1.");
        }

        ArgumentOutOfRangeException.ThrowIfLessThan(MinimumThroughput, 1);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(SamplingDuration, TimeSpan.Zero);
        return this;
    }
}
