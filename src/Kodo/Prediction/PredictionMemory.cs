namespace Cdax.Kodo.Prediction;

/// <summary>
/// The saved state of one predictor, so it survives a restart (doc 46 13.2: models are stored so they can be replayed).
/// Times are UTC ticks. Every part is optional: a trend probe writes only <see cref="Trend"/>, a drift probe writes
/// <see cref="Baseline"/> and <see cref="Drift"/>. Restore validates everything and falls back to a fresh start.
/// </summary>
/// <param name="Version">The memory format version.</param>
/// <param name="Trend">The saved trend samples, or null.</param>
/// <param name="Baseline">The saved baseline, or null.</param>
/// <param name="Drift">The saved drift state, or null.</param>
public sealed record PredictionMemory(int Version, TrendMemory? Trend, BaselineMemory? Baseline, DriftMemory? Drift)
{
    /// <summary>The current memory format version.</summary>
    public const int CurrentVersion = 1;
}

/// <summary>The saved samples of a trend window.</summary>
/// <param name="Samples">The samples, oldest first.</param>
public sealed record TrendMemory(IReadOnlyList<SampleRecord> Samples);

/// <summary>One saved sample.</summary>
/// <param name="At">The sample time, in UTC ticks.</param>
/// <param name="Value">The sample value.</param>
public sealed record SampleRecord(long At, double Value);

/// <summary>The saved state of a baseline learner.</summary>
/// <param name="LastTicks">The UTC ticks of the last accepted sample, or null.</param>
/// <param name="Buckets">The saved hour-of-week buckets.</param>
public sealed record BaselineMemory(long? LastTicks, IReadOnlyList<BucketRecord> Buckets);

/// <summary>The saved values of one hour-of-week bucket.</summary>
/// <param name="Slot">The bucket index, 0 to 167.</param>
/// <param name="Entries">The saved entries, one per week.</param>
public sealed record BucketRecord(int Slot, IReadOnlyList<BucketEntryRecord> Entries);

/// <summary>One saved value in a bucket.</summary>
/// <param name="Week">The week number the value belongs to.</param>
/// <param name="Value">The value.</param>
public sealed record BucketEntryRecord(long Week, double Value);

/// <summary>The saved two-sided CUSUM state.</summary>
/// <param name="Positive">The upward CUSUM statistic.</param>
/// <param name="Negative">The downward CUSUM statistic.</param>
/// <param name="PositiveStart">When the upward excursion began (UTC ticks), or null.</param>
/// <param name="NegativeStart">When the downward excursion began (UTC ticks), or null.</param>
public sealed record DriftMemory(double Positive, double Negative, long? PositiveStart, long? NegativeStart);
