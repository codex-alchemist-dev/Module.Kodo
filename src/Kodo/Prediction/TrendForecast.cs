namespace Cdax.Kodo.Prediction;

/// <summary>What a forecast concluded.</summary>
public enum ForecastOutcome
{
    /// <summary>No forecast could be made. See <see cref="TrendForecast.Cause"/>. Never read as healthy.</summary>
    Unknown,

    /// <summary>The trend is flat, moving away from the threshold, or too slow to reach it within the forecast cap.</summary>
    NotApproaching,

    /// <summary>The series is already at or past the threshold. The deterministic rules own that state.</summary>
    Breached,

    /// <summary>The trend reaches the threshold. See the estimate and its band.</summary>
    Projected,
}

/// <summary>How far the band around an estimate can be trusted.</summary>
public enum ForecastConfidence
{
    /// <summary>No confidence can be given.</summary>
    Unknown,
    /// <summary>The band is wide, or the estimate has no upper bound.</summary>
    Low,
    /// <summary>The band is moderately wide.</summary>
    Medium,
    /// <summary>The band is narrow relative to the estimate.</summary>
    High,
}

/// <summary>
/// A time-to-threshold forecast. The estimate comes with a band: <see cref="Earliest"/> (10th percentile of the
/// slope, steepest) and <see cref="Latest"/> (90th, shallowest). A null <see cref="Latest"/> means the shallow end of
/// the band never reaches the threshold. Alert text states the band, not a point (doc 46 13.2).
/// </summary>
/// <param name="Outcome">What the forecast concluded.</param>
/// <param name="Confidence">How far the band can be trusted.</param>
/// <param name="Estimate">The time to the threshold, or null when there is none.</param>
/// <param name="Earliest">The early end of the band, or null.</param>
/// <param name="Latest">The late end of the band, or null when the shallow end never reaches the threshold.</param>
/// <param name="SampleCount">The number of samples the forecast used.</param>
/// <param name="ComputedAt">When the forecast was computed.</param>
/// <param name="Cause">The cause string when the outcome is unknown, otherwise null.</param>
public sealed record TrendForecast(
    ForecastOutcome Outcome,
    ForecastConfidence Confidence,
    TimeSpan? Estimate,
    TimeSpan? Earliest,
    TimeSpan? Latest,
    int SampleCount,
    DateTimeOffset ComputedAt,
    string? Cause = null)
{
    /// <summary>A forecast that could not be made, with its cause.</summary>
    /// <param name="cause">The cause string.</param>
    /// <param name="sampleCount">The number of samples considered.</param>
    /// <param name="now">When the forecast was computed.</param>
    /// <returns>An unknown forecast.</returns>
    public static TrendForecast Unknown(string cause, int sampleCount, DateTimeOffset now) =>
        new(ForecastOutcome.Unknown, ForecastConfidence.Unknown, null, null, null, sampleCount, now, cause);
}
