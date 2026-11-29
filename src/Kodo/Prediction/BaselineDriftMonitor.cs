namespace Cdax.Kodo.Prediction;

/// <summary>
/// One series' baseline learner plus its drift detector. Each sample is first compared with the baseline learned from
/// earlier weeks, then added to it. While a bucket is warming up the answer is Unknown with
/// <see cref="PredictionCauses.BaselineWarmingUp"/>. Bad samples are rejected and change nothing. Advisory only.
/// </summary>
public sealed class BaselineDriftMonitor
{
    private readonly BaselineLearner _learner;
    private readonly DriftDetector _detector;

    /// <summary>Creates a monitor with nothing learned yet.</summary>
    /// <param name="options">The baseline and drift options.</param>
    public BaselineDriftMonitor(BaselineOptions options)
        : this(new BaselineLearner(options), new DriftDetector(options))
    {
    }

    private BaselineDriftMonitor(BaselineLearner learner, DriftDetector detector)
    {
        _learner = learner;
        _detector = detector;
    }

    /// <summary>The baseline learner for this series.</summary>
    public BaselineLearner Learner => _learner;

    /// <summary>Checks one sample against the baseline, then adds it to the baseline.</summary>
    /// <param name="at">When the sample was taken.</param>
    /// <param name="value">The sample value.</param>
    /// <returns>The drift assessment for the sample.</returns>
    public DriftAssessment Observe(DateTimeOffset at, double value)
    {
        SampleAcceptance acceptance = _learner.Check(at, value);
        if (acceptance != SampleAcceptance.Accepted)
        {
            return DriftAssessment.Unknown(acceptance.ToCause()!);
        }

        BaselineReading reading = _learner.Read(at);
        _learner.TryAdd(at, value);
        if (!reading.WarmedUp)
        {
            return DriftAssessment.Unknown(PredictionCauses.BaselineWarmingUp);
        }

        return _detector.Update(at, (value - reading.Median) / reading.Scale);
    }

    /// <summary>Restores a monitor from saved baseline and drift state.</summary>
    /// <param name="baseline">The saved baseline state.</param>
    /// <param name="drift">The saved drift state.</param>
    /// <param name="options">The baseline and drift options.</param>
    /// <param name="monitor">The restored monitor, or null when the state is not valid.</param>
    /// <returns>True when both states were restored.</returns>
    public static bool TryRestore(
        BaselineMemory? baseline, DriftMemory? drift, BaselineOptions options, out BaselineDriftMonitor? monitor)
    {
        monitor = null;
        if (!BaselineLearner.TryRestore(baseline, options, out BaselineLearner? learner)
            || !DriftDetector.TryRestore(drift, options, out DriftDetector? detector))
        {
            return false;
        }

        monitor = new BaselineDriftMonitor(learner!, detector!);
        return true;
    }

    /// <summary>Saves the baseline state.</summary>
    /// <returns>The baseline state.</returns>
    public BaselineMemory ToBaselineMemory() => _learner.ToMemory();

    /// <summary>Saves the drift state.</summary>
    /// <returns>The drift state.</returns>
    public DriftMemory ToDriftMemory() => _detector.ToMemory();
}
