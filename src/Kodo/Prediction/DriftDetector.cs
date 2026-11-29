namespace Cdax.Kodo.Prediction;

/// <summary>Where a series sits against its learned baseline.</summary>
public enum DriftState
{
    /// <summary>No assessment is possible (warming up or a rejected sample). See the cause. Never read as healthy.</summary>
    Unknown,

    /// <summary>The series is within its baseline. No drift is signalled.</summary>
    Stable,
    /// <summary>The series has drifted above its baseline.</summary>
    DriftUp,
    /// <summary>The series has drifted below its baseline.</summary>
    DriftDown,
}

/// <summary>
/// A drift assessment. <see cref="StartedAt"/> is when the excursion began and <see cref="Magnitude"/> is the CUSUM
/// statistic in scale units. It is only ever shown beside the cause, never as a score on its own.
/// </summary>
/// <param name="State">Where the series sits against its baseline.</param>
/// <param name="Cause">The cause string for the state, or null when stable.</param>
/// <param name="StartedAt">When the excursion began, or null when there is none.</param>
/// <param name="Magnitude">The CUSUM statistic in scale units.</param>
public sealed record DriftAssessment(DriftState State, string? Cause, DateTimeOffset? StartedAt, double Magnitude)
{
    /// <summary>An assessment that is unknown, with its cause.</summary>
    /// <param name="cause">The cause string.</param>
    /// <returns>An unknown assessment.</returns>
    public static DriftAssessment Unknown(string cause) => new(DriftState.Unknown, cause, null, 0);
}

/// <summary>
/// Two-sided CUSUM on standardised residuals (doc 46 13.3; Page-Hinkley is not built, see 13.6). The residual is clamped
/// so one outlier cannot raise an alarm, and each statistic is capped so state stays bounded. Not thread safe.
/// </summary>
public sealed class DriftDetector
{
    private const double _capFactor = 10;

    private readonly BaselineOptions _options;
    private double _positive;
    private double _negative;
    private long? _positiveStart;
    private long? _negativeStart;

    /// <summary>Creates a detector with clean CUSUM state. The options are validated first.</summary>
    /// <param name="options">The baseline and drift settings.</param>
    /// <exception cref="ArgumentNullException"><paramref name="options"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A setting is out of range.</exception>
    public DriftDetector(BaselineOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.Validate();
        _options = options;
    }

    /// <summary>Feeds one residual (value minus baseline median, in scale units) and returns the assessment.</summary>
    /// <param name="at">When the residual was taken, in UTC.</param>
    /// <param name="residual">The residual, in scale units.</param>
    /// <returns>The current drift assessment.</returns>
    public DriftAssessment Update(DateTimeOffset at, double residual)
    {
        if (!double.IsFinite(residual))
        {
            return DriftAssessment.Unknown(PredictionCauses.InvalidSample);
        }

        double z = Math.Clamp(residual, -_options.ResidualClamp, _options.ResidualClamp);
        double cap = _options.CusumThreshold * _capFactor;
        _positive = Math.Min(cap, Math.Max(0, _positive + z - _options.CusumSlack));
        _negative = Math.Min(cap, Math.Max(0, _negative - z - _options.CusumSlack));
        _positiveStart = Track(_positive, _positiveStart, at);
        _negativeStart = Track(_negative, _negativeStart, at);

        bool up = _positive > _options.CusumThreshold;
        bool down = _negative > _options.CusumThreshold;
        if (up && (!down || _positive >= _negative))
        {
            return new DriftAssessment(DriftState.DriftUp, PredictionCauses.DriftUp, FromTicks(_positiveStart), _positive);
        }

        if (down)
        {
            return new DriftAssessment(DriftState.DriftDown, PredictionCauses.DriftDown, FromTicks(_negativeStart), _negative);
        }

        return new DriftAssessment(DriftState.Stable, null, null, 0);
    }

    /// <summary>Copies the CUSUM state into a memory record for saving.</summary>
    /// <returns>The memory record.</returns>
    public DriftMemory ToMemory() => new(_positive, _negative, _positiveStart, _negativeStart);

    /// <summary>Rebuilds a detector from saved CUSUM state. Returns false when the memory is not valid.</summary>
    /// <param name="memory">The saved memory, or null.</param>
    /// <param name="options">The settings to restore under.</param>
    /// <param name="detector">The restored detector when true; otherwise null.</param>
    /// <returns>True when the memory was valid and restored.</returns>
    public static bool TryRestore(DriftMemory? memory, BaselineOptions options, out DriftDetector? detector)
    {
        detector = null;
        double cap = options.CusumThreshold * _capFactor;
        if (memory is null
            || !double.IsFinite(memory.Positive) || memory.Positive < 0 || memory.Positive > cap
            || !double.IsFinite(memory.Negative) || memory.Negative < 0 || memory.Negative > cap
            || !ValidStart(memory.PositiveStart, memory.Positive)
            || !ValidStart(memory.NegativeStart, memory.Negative))
        {
            return false;
        }

        detector = new DriftDetector(options)
        {
            _positive = memory.Positive,
            _negative = memory.Negative,
            _positiveStart = memory.PositiveStart,
            _negativeStart = memory.NegativeStart,
        };
        return true;
    }

    private static bool ValidStart(long? start, double statistic) =>
        start is null ? statistic == 0 : statistic > 0 && start >= DateTime.MinValue.Ticks && start <= DateTime.MaxValue.Ticks;

    private static long? Track(double statistic, long? start, DateTimeOffset at) =>
        statistic <= 0 ? null : start ?? at.UtcTicks;

    private static DateTimeOffset? FromTicks(long? ticks) =>
        ticks is { } t ? new DateTimeOffset(t, TimeSpan.Zero) : null;
}
