namespace Cdax.Kodo.Testing;

/// <summary>The experiment kinds of the chaos catalogue (doc 46 section 17.3).</summary>
public enum ChaosFaultKind
{
    /// <summary>Kill a module.</summary>
    KillModule,

    /// <summary>Slow a dependency down.</summary>
    SlowDependency,

    /// <summary>Drop frames.</summary>
    DropFrames,

    /// <summary>Fill a disk.</summary>
    FillDisk,

    /// <summary>Skew the clock.</summary>
    SkewClock,

    /// <summary>Pause the gateway.</summary>
    PauseGateway,

    /// <summary>Corrupt one slot copy. Sandbox only, always.</summary>
    CorruptSlotCopy,
}

/// <summary>
/// Chaos mode options (doc 46 section 17.3). Chaos is off by default and has no kinds by default: nothing can run until an
/// operator enables it and names the kinds. The numeric limits are PROPOSED (17.5); only the 10 second abort bound is from the doc.
/// </summary>
public sealed record ChaosOptions
{
    /// <summary>The abort bound of section 17.3. Settings may tighten it, never loosen it.</summary>
    public static TimeSpan AbortDeadlineCeiling { get; } = TimeSpan.FromSeconds(10);

    /// <summary>Master switch. False unless the operator turned it on.</summary>
    public bool Enabled { get; init; }

    /// <summary>The allow-list of kinds. Empty means nothing may run.</summary>
    public IReadOnlySet<ChaosFaultKind> AllowedKinds { get; init; } = new HashSet<ChaosFaultKind>();

    /// <summary>Seed of the random choices, so a run can be replayed.</summary>
    public int Seed { get; init; }

    /// <summary>PROPOSED: the shortest wait between experiments.</summary>
    public TimeSpan MinInterval { get; init; } = TimeSpan.FromHours(1);

    /// <summary>PROPOSED: the longest wait between experiments.</summary>
    public TimeSpan MaxInterval { get; init; } = TimeSpan.FromHours(6);

    /// <summary>PROPOSED: the blast-radius limit as a percent of the sandbox (0 to 100).</summary>
    public int MaxIntensityPercent { get; init; } = 25;

    /// <summary>PROPOSED: an experiment is aborted when it runs longer than this.</summary>
    public TimeSpan MaxExperimentDuration { get; init; } = TimeSpan.FromMinutes(5);

    /// <summary>How long after an abort condition the experiment must have stopped (section 17.3: 10 seconds).</summary>
    public TimeSpan AbortDeadline { get; init; } = AbortDeadlineCeiling;

    /// <summary>PROPOSED: how often the scheduler checks the gate and the duration while an experiment runs.</summary>
    public TimeSpan WatchInterval { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>Checks the intervals, limits and deadlines. A bad value throws.</summary>
    /// <exception cref="ArgumentOutOfRangeException">A value is outside its allowed range.</exception>
    public void Validate()
    {
        if (MinInterval <= TimeSpan.Zero || MaxInterval < MinInterval)
        {
            throw new ArgumentOutOfRangeException(nameof(MinInterval), "The intervals must be positive and the maximum at least the minimum.");
        }

        if (MaxIntensityPercent is < 1 or > 100)
        {
            throw new ArgumentOutOfRangeException(nameof(MaxIntensityPercent), MaxIntensityPercent, "The intensity limit must be 1 to 100.");
        }

        if (MaxExperimentDuration <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(MaxExperimentDuration), "The experiment duration limit must be positive.");
        }

        if (AbortDeadline <= TimeSpan.Zero || AbortDeadline > AbortDeadlineCeiling)
        {
            throw new ArgumentOutOfRangeException(nameof(AbortDeadline), AbortDeadline, "The abort deadline must be positive and at most 10 seconds (section 17.3).");
        }

        if (WatchInterval <= TimeSpan.Zero || WatchInterval >= AbortDeadline)
        {
            throw new ArgumentOutOfRangeException(nameof(WatchInterval), WatchInterval, "The watch interval must be positive and below the abort deadline.");
        }
    }
}

/// <summary>
/// What the gate says now. <see cref="Authorized"/> is true only after a caller holding <c>kodo.chaos.enable</c> passed step-up
/// (the role check lives outside the core). <see cref="IncidentOpen"/> blocks chaos entirely (section 17.3).
/// </summary>
/// <param name="Authorized">True when a caller holding the enable right passed step-up.</param>
/// <param name="IncidentOpen">True when an incident is open.</param>
public readonly record struct ChaosGateState(bool Authorized, bool IncidentOpen)
{
    /// <summary>True when chaos may run: authorised and no incident open.</summary>
    public bool Open => Authorized && !IncidentOpen;
}

/// <summary>Supplies the gate state. Read before every decision and while an experiment runs.</summary>
public interface IChaosGate
{
    /// <summary>The gate state now.</summary>
    ChaosGateState Current { get; }
}

/// <summary>One experiment to run in the sandbox.</summary>
/// <param name="Sequence">The experiment's sequence number.</param>
/// <param name="Kind">The kind of fault.</param>
/// <param name="IntensityPercent">The blast radius as a percent of the sandbox.</param>
/// <param name="MaxDuration">The longest the experiment may run.</param>
/// <param name="StartedAt">When the experiment was started.</param>
public sealed record ChaosExperiment(
    int Sequence,
    ChaosFaultKind Kind,
    int IntensityPercent,
    TimeSpan MaxDuration,
    DateTimeOffset StartedAt);

/// <summary>How an experiment ended.</summary>
public enum ChaosOutcome
{
    /// <summary>The experiment ran to its end.</summary>
    Completed,

    /// <summary>The abort condition fired and the sandbox stopped within the deadline.</summary>
    Aborted,

    /// <summary>The abort condition fired and the sandbox did not stop within the deadline. A finding.</summary>
    AbortTimedOut,

    /// <summary>The sandbox threw.</summary>
    Failed,
}

/// <summary>What the sandbox saw (section 17.3).</summary>
/// <param name="Experiment">The experiment this is the result of.</param>
/// <param name="Outcome">How the experiment ended.</param>
/// <param name="HypothesisHeld">True when the hypothesis held.</param>
/// <param name="DataLossInvariantHeld">True when no data was lost.</param>
/// <param name="ExpectedAlertFired">True when the expected alert fired.</param>
/// <param name="UnexpectedCriticalAlert">True when an unexpected critical alert fired.</param>
/// <param name="Recovery">Time to recover, or null when it never did.</param>
/// <param name="RunbookSucceeded">Whether a runbook ran and succeeded, or null when none was needed.</param>
public sealed record ChaosExperimentResult(
    ChaosExperiment Experiment,
    ChaosOutcome Outcome,
    bool HypothesisHeld,
    TimeSpan? Recovery,
    bool DataLossInvariantHeld,
    bool ExpectedAlertFired,
    bool UnexpectedCriticalAlert,
    bool? RunbookSucceeded);

/// <summary>
/// Runs one experiment against the sandbox copy of the system under test. Doc 17 sandboxes do not exist yet, so the core only sees this
/// interface. An implementation must stop promptly once <c>cancellationToken</c> is cancelled.
/// </summary>
public interface IChaosSandbox
{
    /// <summary>True only for a real sandbox copy on separate storage with fake data. The scheduler refuses anything else.</summary>
    bool IsSandbox { get; }

    /// <summary>Runs one experiment in the sandbox.</summary>
    /// <param name="experiment">The experiment to run.</param>
    /// <param name="cancellationToken">Cancelled when the experiment must stop.</param>
    /// <returns>What the sandbox saw.</returns>
    Task<ChaosExperimentResult> RunAsync(ChaosExperiment experiment, CancellationToken cancellationToken);
}

/// <summary>The scheduler's decision for now.</summary>
public enum ChaosDecisionKind
{
    /// <summary>Chaos is turned off.</summary>
    Disabled,

    /// <summary>The gate is not authorised.</summary>
    GateClosed,

    /// <summary>An incident is open.</summary>
    IncidentOpen,

    /// <summary>The target is not a sandbox.</summary>
    NotSandbox,

    /// <summary>No fault kind is allowed.</summary>
    NoAllowedKinds,

    /// <summary>An experiment is already running.</summary>
    Busy,

    /// <summary>The next experiment is not due yet.</summary>
    NotDue,

    /// <summary>An experiment starts now.</summary>
    Start,
}

/// <summary>The scheduler's decision, with the experiment when one starts.</summary>
/// <param name="Kind">The decision.</param>
/// <param name="Experiment">The experiment that starts, or null.</param>
/// <param name="NextDueAt">When the next experiment is due, or null.</param>
public sealed record ChaosDecision(ChaosDecisionKind Kind, ChaosExperiment? Experiment, DateTimeOffset? NextDueAt);
