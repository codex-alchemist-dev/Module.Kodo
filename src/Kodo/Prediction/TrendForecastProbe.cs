using Cdax.Kodo.Probes;

namespace Cdax.Kodo.Prediction;

/// <summary>
/// A probe-shaped wrapper around one series' trend forecast. Feed it values with <c>Record</c>, ask for the
/// <see cref="ProbeResult"/> with <c>Evaluate</c>. A rejected sample leaves the probe unknown with its cause until the
/// next accepted sample. Time comes from the supplied <see cref="TimeProvider"/>. Advisory only. Not thread safe.
/// </summary>
public sealed class TrendForecastProbe
{
    private readonly TimeProvider _time;
    private readonly TrendOptions _options;
    private readonly double _threshold;
    private readonly ThresholdDirection _direction;
    private SampleWindow _window;
    private string? _rejection;

    /// <summary>Creates a probe for one series and threshold.</summary>
    /// <param name="id">The probe id. Must not be null, empty or white space.</param>
    /// <param name="time">The clock used to time samples and evaluations.</param>
    /// <param name="threshold">The threshold the series is forecast to reach.</param>
    /// <param name="direction">Whether the threshold is approached from below or above.</param>
    /// <param name="options">The trend settings, or null for the defaults.</param>
    /// <exception cref="ArgumentException"><paramref name="id"/> is null, empty or white space.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="time"/> is null.</exception>
    public TrendForecastProbe(
        string id, TimeProvider time, double threshold, ThresholdDirection direction, TrendOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentNullException.ThrowIfNull(time);

        Id = id;
        _time = time;
        _threshold = threshold;
        _direction = direction;
        _options = options ?? new TrendOptions();
        _window = new SampleWindow(_options);
    }

    /// <summary>The probe id.</summary>
    public string Id { get; }

    /// <summary>The forecast from the most recent evaluation, or null before the first one.</summary>
    public TrendForecast? LastForecast { get; private set; }

    /// <summary>Records a value at the current time.</summary>
    /// <param name="value">The sample value.</param>
    /// <returns>The acceptance result.</returns>
    public SampleAcceptance Record(double value) => Record(_time.GetUtcNow(), value);

    /// <summary>Records a value at the given time.</summary>
    /// <param name="at">When the sample was taken.</param>
    /// <param name="value">The sample value.</param>
    /// <returns>The acceptance result.</returns>
    public SampleAcceptance Record(DateTimeOffset at, double value)
    {
        SampleAcceptance acceptance = _window.TryAdd(at, value);
        _rejection = acceptance.ToCause();
        return acceptance;
    }

    /// <summary>Forecasts the series and maps the forecast to a probe result.</summary>
    /// <returns>Unknown with its cause if the last sample was rejected, otherwise the mapped forecast.</returns>
    public ProbeResult Evaluate()
    {
        if (_rejection is not null)
        {
            return ProbeResult.Unknown(_rejection);
        }

        TrendForecast forecast = TrendForecaster.Forecast(
            _window.Samples, _threshold, _direction, _options, _time.GetUtcNow());
        LastForecast = forecast;
        return PredictionProbeMapper.ToProbeResult(forecast, _options);
    }

    /// <summary>Copies the probe's saved samples into a memory record.</summary>
    /// <returns>The memory record.</returns>
    public PredictionMemory ToMemory() =>
        new(PredictionMemory.CurrentVersion, _window.ToMemory(), null, null);

    /// <summary>Restores saved samples. Returns false, and keeps the current state, when the memory is not valid.</summary>
    /// <param name="memory">The saved memory, or null.</param>
    /// <returns>True when the samples were restored.</returns>
    public bool TryRestore(PredictionMemory? memory)
    {
        if (memory is null
            || memory.Version != PredictionMemory.CurrentVersion
            || !SampleWindow.TryRestore(memory.Trend, _options, out SampleWindow? restored))
        {
            return false;
        }

        _window = restored!;
        _rejection = null;
        return true;
    }
}
