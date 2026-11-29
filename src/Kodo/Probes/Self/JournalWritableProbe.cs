namespace Cdax.Kodo.Probes.Self;

/// <summary>
/// <c>kodo.self.journal_writable</c> (doc 46 section 9.1, added in package 5 as PROPOSED). Critical, 30 s cadence, local
/// pool. A refused append or fsync is red, because Kodo cannot record its own history. A check that cannot run is unknown.
/// </summary>
public sealed class JournalWritableProbe
{
    /// <summary>The probe id, as in section 9.1.</summary>
    public const string Id = "kodo.self.journal_writable";

    private readonly IKodoSelfReadings _readings;

    /// <summary>Creates the journal writable probe.</summary>
    /// <param name="readings">The source of the journal write check.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="readings"/> is null.</exception>
    public JournalWritableProbe(IKodoSelfReadings readings)
    {
        _readings = readings ?? throw new ArgumentNullException(nameof(readings));
    }

    /// <summary>Attempts the write and returns the observation. A failed attempt is unknown, never green.</summary>
    /// <param name="cancellationToken">The caller's cancellation.</param>
    /// <returns>The probe result for the journal directory.</returns>
    /// <exception cref="OperationCanceledException">Thrown when the caller cancels.</exception>
    public async Task<ProbeResult> RunAsync(CancellationToken cancellationToken)
    {
        bool writable;
        try
        {
            writable = await _readings.CanWriteJournalAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
            return ProbeResult.Unknown(ProbeCauses.Unreadable);
        }

        return writable ? ProbeResult.Green() : ProbeResult.Red(ProbeCauses.JournalNotWritable);
    }
}
