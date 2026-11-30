using Cdax.Core;
namespace Cdax.Kodo.Incidents;

/// <summary>
/// Persists incident state so a restart can continue (section 16.3 item 1). A save replaces the stored record only when its sequence is
/// higher; the implementation throws <see cref="IOException"/> when it cannot save or read.
/// </summary>
public interface IIncidentStore
{
    /// <summary>Takes the next incident number. Numbers are sequential per install and never reused, even when the incident is never saved.</summary>
    /// <param name="cancellationToken">A token that cancels the call.</param>
    /// <returns>The next incident number.</returns>
    ValueTask<long> NextNumberAsync(CancellationToken cancellationToken);

    /// <summary>Loads an incident, or null when none exists.</summary>
    /// <param name="incidentId">The incident id.</param>
    /// <param name="cancellationToken">A token that cancels the read.</param>
    /// <returns>The incident, or null.</returns>
    ValueTask<IncidentRecord?> LoadAsync(string incidentId, CancellationToken cancellationToken);

    /// <summary>Saves an incident.</summary>
    /// <param name="record">The incident to save.</param>
    /// <param name="cancellationToken">A token that cancels the save.</param>
    ValueTask SaveAsync(IncidentRecord record, CancellationToken cancellationToken);

    /// <summary>Every incident that is active, or closed with its freeze not yet released.</summary>
    /// <param name="cancellationToken">A token that cancels the read.</param>
    /// <returns>The unsettled incidents.</returns>
    ValueTask<IReadOnlyList<IncidentRecord>> ListUnsettledAsync(CancellationToken cancellationToken);
}

/// <summary>One incident journal entry. A short code in <see cref="Detail"/>, never free text.</summary>
/// <param name="IncidentId">The incident the entry belongs to.</param>
/// <param name="Sequence">The entry's sequence number.</param>
/// <param name="At">When the entry was made.</param>
/// <param name="Kind">The entry kind, from <see cref="IncidentJournalKinds"/>.</param>
/// <param name="Actor">Who made the change.</param>
/// <param name="Detail">A short code describing the change.</param>
public sealed record IncidentJournalEntry(string IncidentId, long Sequence, DateTimeOffset At, string Kind, Principal Actor, string Detail);

/// <summary>The incident journal kinds.</summary>
public static class IncidentJournalKinds
{
    /// <summary>An incident was opened.</summary>
    public const string Opened = "incident_opened";

    /// <summary>The incident changed phase.</summary>
    public const string Transition = "incident_transition";

    /// <summary>An approval was denied.</summary>
    public const string ApprovalDenied = "incident_approval_denied";

    /// <summary>The evidence was sealed.</summary>
    public const string EvidenceSealed = "incident_evidence_sealed";

    /// <summary>Evidence collection failed.</summary>
    public const string EvidenceFailed = "incident_evidence_failed";

    /// <summary>A runbook run was linked to the incident.</summary>
    public const string RunLinked = "incident_run_linked";

    /// <summary>A linked runbook run changed.</summary>
    public const string RunUpdated = "incident_run_updated";

    /// <summary>The freeze was lifted.</summary>
    public const string FreezeReleased = "incident_freeze_released";
}

/// <summary>
/// The journal seam. Every change is journalled before it is saved. The implementation throws <see cref="IOException"/> when it cannot
/// write; the change is then refused, never made without a record.
/// </summary>
public interface IIncidentJournal
{
    /// <summary>Appends one entry.</summary>
    /// <param name="entry">The entry to append.</param>
    /// <param name="cancellationToken">A token that cancels the append.</param>
    ValueTask AppendAsync(IncidentJournalEntry entry, CancellationToken cancellationToken);
}

/// <summary>
/// Applies and lifts the freeze outside Kodo: holds automatic updates (doc 49), refuses config changes outside the allowlist, pauses automated
/// high-impact actions through the kill switch scope <see cref="IncidentFreeze.KillSwitchScope"/>, blocks module installs and chaos mode.
/// Both calls are idempotent. The implementation throws <see cref="IOException"/> when it cannot do it.
/// </summary>
public interface IIncidentFreezeSink
{
    /// <summary>Applies the freeze for an incident.</summary>
    /// <param name="incidentId">The incident.</param>
    /// <param name="cancellationToken">A token that cancels the call.</param>
    ValueTask ApplyAsync(string incidentId, CancellationToken cancellationToken);

    /// <summary>Lifts the freeze for an incident.</summary>
    /// <param name="incidentId">The incident.</param>
    /// <param name="cancellationToken">A token that cancels the call.</param>
    ValueTask ReleaseAsync(string incidentId, CancellationToken cancellationToken);
}
