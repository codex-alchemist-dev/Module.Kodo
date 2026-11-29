using Cdax.Kodo.Probes;

namespace Cdax.Kodo.Prediction;

/// <summary>
/// A probe-shaped wrapper around one series' baseline and drift. <c>Observe</c> takes a value (time from the supplied
/// <see cref="TimeProvider"/>) and returns the result: unknown while warming up or after a bad sample, green when
/// stable, amber with a cause on drift. Advisory only. Not thread safe.
/// </summary>
public sealed class BaselineDriftProbe
{
    private readonly TimeProvider _time;
    private readonly BaselineOptions _options;
    private BaselineDriftMonitor _monitor;

    /// <summary>Creates a probe with nothing learned yet.</summary>
    /// <param name="id">The probe id.</param>
    /// <param name="time">The clock used to time samples.</param>
    /// <param name="options">The baseline and drift options. Defaults are used when null.</param>
    /// <exception cref="ArgumentException"><paramref name="id"/> is null, empty or white space.</exception>
    public BaselineDriftProbe(string id, TimeProvider time, BaselineOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentNullException.ThrowIfNull(time);

        Id = id;
        _time = time;
        _options = options ?? new BaselineOptions();
        _monitor = new BaselineDriftMonitor(_options);
    }

    /// <summary>The probe id.</summary>
    public string Id { get; }

    /// <summary>The most recent assessment, or null before the first sample.</summary>
    public DriftAssessment? LastAssessment { get; private set; }

    /// <summary>Observes a value at the current time.</summary>
    /// <param name="value">The sample value.</param>
    /// <returns>The probe result for the sample.</returns>
    public ProbeResult Observe(double value) => Observe(_time.GetUtcNow(), value);

    /// <summary>Observes a value at the given time.</summary>
    /// <param name="at">When the sample was taken.</param>
    /// <param name="value">The sample value.</param>
    /// <returns>The probe result for the sample.</returns>
    public ProbeResult Observe(DateTimeOffset at, double value)
    {
        DriftAssessment assessment = _monitor.Observe(at, value);
        LastAssessment = assessment;
        return PredictionProbeMapper.ToProbeResult(assessment);
    }

    /// <summary>Forgets everything learned. The owner action behind a baseline reset (doc 46 13.3); the caller audits it.</summary>
    public void Reset()
    {
        _monitor = new BaselineDriftMonitor(_options);
        LastAssessment = null;
    }

    /// <summary>Saves the learned state.</summary>
    /// <returns>The saved state.</returns>
    public PredictionMemory ToMemory() =>
        new(PredictionMemory.CurrentVersion, null, _monitor.ToBaselineMemory(), _monitor.ToDriftMemory());

    /// <summary>Restores saved state. Returns false, and keeps the current state, when the memory is not valid.</summary>
    /// <param name="memory">The saved state.</param>
    /// <returns>True when the state was restored.</returns>
    public bool TryRestore(PredictionMemory? memory)
    {
        if (memory is null
            || memory.Version != PredictionMemory.CurrentVersion
            || !BaselineDriftMonitor.TryRestore(memory.Baseline, memory.Drift, _options, out BaselineDriftMonitor? restored))
        {
            return false;
        }

        _monitor = restored!;
        return true;
    }
}
