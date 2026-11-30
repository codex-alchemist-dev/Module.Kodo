using Cdax.Core;
using Cdax.Kodo.Export;
using Cdax.Kodo.Responder;

namespace Cdax.Kodo.Incidents;

/// <summary>Where an incident stands (doc 46 section 16.3). The freeze holds in every phase except <see cref="Closed"/>.</summary>
public enum IncidentPhase
{
    /// <summary>The record exists; the freeze and the evidence snapshot are not complete yet.</summary>
    Opened,

    /// <summary>The freeze is applied and the evidence is sealed.</summary>
    Frozen,

    /// <summary>People are looking at the cause. No recovery action runs.</summary>
    Investigating,

    /// <summary>At least one of the incident's runbooks has been started.</summary>
    Recovering,

    /// <summary>The probes that opened the incident are green for the stability window. The freeze still holds until exit.</summary>
    Resolved,

    /// <summary>A role with the exit control confirmed, with step-up. The freeze is lifted. Final.</summary>
    Closed,
}

/// <summary>What opened an incident (section 16.3). Manual entry needs the enter control; the other four are the automatic floor.</summary>
public enum IncidentTrigger
{
    /// <summary>Entered by a person, with the enter control.</summary>
    Manual,

    /// <summary>A critical probe went red.</summary>
    CriticalProbeRed,

    /// <summary>An integrity failure was detected.</summary>
    IntegrityFailure,

    /// <summary>A split brain was detected.</summary>
    SplitBrain,

    /// <summary>A replication break was detected.</summary>
    ReplicationBreak,
}

/// <summary>One change of phase: who, when and why (section 16.3 item 1). The reason is a short identifier code, never free text.</summary>
/// <param name="Index">Position in the timeline, starting at 0.</param>
/// <param name="From">The phase left.</param>
/// <param name="To">The phase entered.</param>
/// <param name="At">When.</param>
/// <param name="Actor">Who. <c>system:kodo</c> for the system.</param>
/// <param name="Reason">Why, as an identifier code.</param>
/// <param name="ApprovalId">The approval gate's id for transitions that need one, otherwise null.</param>
public sealed record IncidentTransition(int Index, IncidentPhase From, IncidentPhase To, DateTimeOffset At, Principal Actor, string Reason, string? ApprovalId);

/// <summary>A runbook the incident suggests. <paramref name="Available"/> is false when the catalogue does not hold a signed copy yet.</summary>
/// <param name="RunbookId">The runbook's id.</param>
/// <param name="Version">The runbook's version.</param>
/// <param name="Title">The runbook's title.</param>
/// <param name="Available">Whether the catalogue holds a signed copy.</param>
public sealed record PlannedRunbook(string RunbookId, int Version, string Title, bool Available);

/// <summary>A runbook run linked to the incident, with the phase last seen.</summary>
/// <param name="RunId">The run's id.</param>
/// <param name="RunbookId">The runbook the run uses.</param>
/// <param name="Phase">The run's phase last seen.</param>
public sealed record IncidentRunLink(string RunId, string RunbookId, RunbookPhase Phase);

/// <summary>
/// The persisted incident state (section 16.3 item 1). Identifiers, codes and counters only. It carries everything needed to continue
/// after a restart, so every change is journalled first and saved second.
/// </summary>
/// <param name="Version">The state format version.</param>
/// <param name="Number">The incident number, unique per install.</param>
/// <param name="Id">The incident id.</param>
/// <param name="Severity">The incident's severity.</param>
/// <param name="Trigger">What opened the incident.</param>
/// <param name="Cause">The cause identifier.</param>
/// <param name="Title">The incident title.</param>
/// <param name="Opener">Who opened the incident.</param>
/// <param name="OpenReason">Why the incident was opened.</param>
/// <param name="OpenedAt">When the incident opened.</param>
/// <param name="Phase">The current phase.</param>
/// <param name="Categories">The affected categories.</param>
/// <param name="LinkedAlerts">The linked alert fingerprints.</param>
/// <param name="Plan">The suggested runbooks.</param>
/// <param name="Runs">The linked runbook runs.</param>
/// <param name="Transitions">The phase changes, in order.</param>
/// <param name="FreezeApplied">Whether the freeze has been applied.</param>
/// <param name="FreezeReleased">Whether the freeze has been released.</param>
/// <param name="EvidenceRoot">The evidence manifest root, or null before sealing.</param>
/// <param name="EvidenceItems">The number of evidence items.</param>
/// <param name="UpdatedAt">When the record was last updated.</param>
/// <param name="Sequence">The record's save sequence.</param>
public sealed record IncidentRecord(
    int Version,
    long Number,
    string Id,
    AlertSeverity Severity,
    IncidentTrigger Trigger,
    string Cause,
    string Title,
    Principal Opener,
    string OpenReason,
    DateTimeOffset OpenedAt,
    IncidentPhase Phase,
    IReadOnlyList<string> Categories,
    IReadOnlyList<string> LinkedAlerts,
    IReadOnlyList<PlannedRunbook> Plan,
    IReadOnlyList<IncidentRunLink> Runs,
    IReadOnlyList<IncidentTransition> Transitions,
    bool FreezeApplied,
    bool FreezeReleased,
    string? EvidenceRoot,
    int EvidenceItems,
    DateTimeOffset UpdatedAt,
    long Sequence)
{
    /// <summary>The state format version.</summary>
    public const int CurrentVersion = 1;

    /// <summary>The most transitions one incident keeps. The last two slots are kept for resolving and closing.</summary>
    public const int MaxTransitions = 128;

    /// <summary>The most affected categories.</summary>
    public const int MaxCategories = 8;

    /// <summary>The most linked alert fingerprints.</summary>
    public const int MaxLinkedAlerts = 16;

    /// <summary>The most planned runbooks.</summary>
    public const int MaxPlan = 16;

    /// <summary>The most linked runs.</summary>
    public const int MaxRuns = 32;

    /// <summary>The longest title.</summary>
    public const int MaxTitleLength = 120;

    /// <summary>True from opening until exit. While true the displayed state is frozen.</summary>
    public bool IsActive => Phase != IncidentPhase.Closed;

    /// <summary>The incident id for a number. Numbers are sequential per install and never reused.</summary>
    /// <param name="number">The incident number.</param>
    /// <returns>The incident id, such as <c>inc-000001</c>.</returns>
    public static string IdFor(long number) => $"inc-{number:D6}";
}

/// <summary>The identifier checks shared by the incident code.</summary>
internal static class IncidentText
{
    public static bool IsIdentifier(string? value) =>
        !string.IsNullOrEmpty(value) && KodoExportPatterns.IdentifierValue().IsMatch(value);

    public static bool IsComponent(string? value) =>
        !string.IsNullOrEmpty(value) && value.Length <= 64 && KodoExportPatterns.ComponentId().IsMatch(value);

    public static bool IsTitle(string? value) =>
        !string.IsNullOrEmpty(value) && value.Length <= IncidentRecord.MaxTitleLength && value.All(c => c is >= ' ' and <= '~');
}
