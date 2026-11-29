namespace Cdax.Kodo.Prediction;

/// <summary>
/// A bounded, ordered window of samples for one series. Memory never exceeds <see cref="TrendOptions.MaxSamples"/>:
/// samples older than the window and the oldest samples past the cap are dropped. Rejected samples change nothing.
/// Not thread safe; the owner serialises access.
/// </summary>
public sealed class SampleWindow
{
    private readonly TrendOptions _options;
    private readonly List<TrendSample> _samples = [];

    /// <summary>Creates an empty window. The options are validated first.</summary>
    /// <param name="options">The trend settings.</param>
    /// <exception cref="ArgumentNullException"><paramref name="options"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A setting is out of range.</exception>
    public SampleWindow(TrendOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.Validate();
        _options = options;
    }

    /// <summary>The number of samples in the window.</summary>
    public int Count => _samples.Count;

    /// <summary>The samples in the window, oldest first.</summary>
    public IReadOnlyList<TrendSample> Samples => _samples;

    /// <summary>Checks a sample against the window without changing it.</summary>
    /// <param name="at">When the sample was taken.</param>
    /// <param name="value">The sample value.</param>
    /// <returns>Accepted, Invalid or OutOfOrder.</returns>
    public SampleAcceptance Check(DateTimeOffset at, double value)
    {
        if (!double.IsFinite(value) || Math.Abs(value) > _options.MaxAbsValue)
        {
            return SampleAcceptance.Invalid;
        }

        return _samples.Count > 0 && at <= _samples[^1].At ? SampleAcceptance.OutOfOrder : SampleAcceptance.Accepted;
    }

    /// <summary>Adds a sample if it is accepted, then drops samples outside the window or past the cap.</summary>
    /// <param name="at">When the sample was taken.</param>
    /// <param name="value">The sample value.</param>
    /// <returns>The acceptance result. Rejected samples change nothing.</returns>
    public SampleAcceptance TryAdd(DateTimeOffset at, double value)
    {
        SampleAcceptance acceptance = Check(at, value);
        if (acceptance != SampleAcceptance.Accepted)
        {
            return acceptance;
        }

        _samples.Add(new TrendSample(at, value));
        DateTimeOffset cutoff = RobustStats.Before(at, _options.Window);
        int drop = 0;
        while (drop < _samples.Count - 1 && _samples[drop].At < cutoff)
        {
            drop++;
        }

        drop = Math.Max(drop, _samples.Count - _options.MaxSamples);
        if (drop > 0)
        {
            _samples.RemoveRange(0, drop);
        }

        return SampleAcceptance.Accepted;
    }

    /// <summary>Copies the window's samples into a memory record for saving.</summary>
    /// <returns>The memory record.</returns>
    public TrendMemory ToMemory() =>
        new([.. _samples.Select(s => new SampleRecord(s.At.UtcTicks, s.Value))]);

    /// <summary>Rebuilds a window from saved memory. Returns false when the memory is not valid, and the caller starts fresh.</summary>
    /// <param name="memory">The saved memory, or null.</param>
    /// <param name="options">The trend settings to restore under.</param>
    /// <param name="window">The restored window when true; otherwise null.</param>
    /// <returns>True when the memory was valid and restored.</returns>
    public static bool TryRestore(TrendMemory? memory, TrendOptions options, out SampleWindow? window)
    {
        window = null;
        if (memory?.Samples is null || memory.Samples.Count > options.MaxSamples)
        {
            return false;
        }

        var restored = new SampleWindow(options);
        foreach (SampleRecord record in memory.Samples)
        {
            if (record is null || record.At < DateTime.MinValue.Ticks || record.At > DateTime.MaxValue.Ticks)
            {
                return false;
            }

            var at = new DateTimeOffset(record.At, TimeSpan.Zero);
            if (restored.TryAdd(at, record.Value) != SampleAcceptance.Accepted)
            {
                return false;
            }
        }

        window = restored;
        return true;
    }
}
