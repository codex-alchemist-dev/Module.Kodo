using Cdax.Core;
using Cdax.Kodo.Evaluator;
using Cdax.Kodo.Incidents;

namespace Cdax.Kodo.Chaos;

/// <summary>Stable refusal and abort codes (doc 46 section 17.7).</summary>
public static class ChaosCauses
{
    /// <summary>Chaos may start. The only code in an allowed decision.</summary>
    public const string Allowed = "allowed";

    /// <summary>Chaos is switched off in the settings.</summary>
    public const string Disabled = "chaos_disabled";

    /// <summary>The chaos settings fail their own checks.</summary>
    public const string SettingsInvalid = "settings_invalid";

    /// <summary>The person does not hold the enable permission.</summary>
    public const string NoPermission = "permission_missing";

    /// <summary>The person has no recorded step-up.</summary>
    public const string StepUpMissing = "step_up_missing";

    /// <summary>The step-up is in the future or older than the allowed age.</summary>
    public const string StepUpStale = "step_up_stale";

    /// <summary>An incident is open, which freezes chaos.</summary>
    public const string IncidentOpen = "incident_open";

    /// <summary>No observation of Kodo's state was given.</summary>
    public const string StateUnknown = "state_unknown";

    /// <summary>Kodo is in a critical state.</summary>
    public const string CriticalState = "critical_state";

    /// <summary>The target is not classified as a sandbox.</summary>
    public const string TargetNotSandbox = "target_not_sandbox";

    /// <summary>The request or the plan is missing or malformed.</summary>
    public const string PlanInvalid = "plan_invalid";

    /// <summary>The plan has no experiments, or more than the allowed number.</summary>
    public const string PlanSize = "plan_size";

    /// <summary>An experiment has an invalid id, fault, state, recovery or abort list.</summary>
    public const string ExperimentInvalid = "experiment_invalid";

    /// <summary>An experiment's duration is outside the allowed range.</summary>
    public const string DurationExceeded = "duration_exceeded";

    /// <summary>The plan's total duration is over the allowed maximum.</summary>
    public const string TotalDurationExceeded = "total_duration_exceeded";

    /// <summary>An experiment's blast radius is outside the allowed range.</summary>
    public const string BlastRadiusExceeded = "blast_radius_exceeded";

    /// <summary>An experiment's abort deadline is outside the allowed range.</summary>
    public const string AbortDeadlineInvalid = "abort_deadline_invalid";

    /// <summary>A data-loss invariant would be broken.</summary>
    public const string DataLossInvariant = "data_loss_invariant";

    /// <summary>The person running the experiment asked to stop.</summary>
    public const string OwnerAbort = "owner_abort";

    /// <summary>The clock went backwards.</summary>
    public const string ClockRegressed = "clock_regressed";
}

/// <summary>A request to start chaos. The caller (the API layer) fills the person's facts from the role and step-up services.</summary>
/// <param name="Actor">Who asks, and for whom they act when it is not for themselves.</param>
/// <param name="HasEnablePermission">The person holds <c>kodo.chaos.enable</c>.</param>
/// <param name="StepUpVerifiedAt">When the person last completed step-up, or null if not.</param>
/// <param name="Plan">The plan to run.</param>
public sealed record ChaosRequest(PrincipalAction Actor, bool HasEnablePermission, DateTimeOffset? StepUpVerifiedAt, ChaosPlan Plan);

/// <summary>The gate's answer: allowed, or every reason it refused, in a fixed order.</summary>
/// <param name="Allowed">Whether chaos may start.</param>
/// <param name="Codes">One <see cref="ChaosCauses.Allowed"/> code, or the refusal codes.</param>
public sealed record ChaosDecision(bool Allowed, IReadOnlyList<string> Codes);

/// <summary>
/// The chaos gate (doc 46 sections 17.3 and 17.7). Pure and fail-closed: anything missing, unknown or invalid refuses. It collects every
/// reason rather than stopping at the first, so the audit record is complete.
/// </summary>
public static class ChaosGate
{
    /// <summary>True for any state that must stop chaos: critical red or unknown, integrity or contract failure, crash loop, or an active incident.</summary>
    public static bool IsCritical(KodoObservation observation)
    {
        ArgumentNullException.ThrowIfNull(observation);
        return observation.CriticalRed || observation.CriticalUnknown || observation.IntegrityOrContractFailure || observation.CrashLoop || observation.IncidentActive;
    }

    /// <summary>Decides whether chaos may start.</summary>
    /// <param name="settings">The chaos settings.</param>
    /// <param name="request">What is asked.</param>
    /// <param name="incident">The open incident, or null. Any open incident refuses (the freeze blocks <see cref="FrozenAction.ChaosEnable"/>).</param>
    /// <param name="observation">The current observation, or null when it is not known. Null refuses.</param>
    /// <param name="now">The current time. Passed in; no clock is read.</param>
    /// <param name="actions">The actions the host knows, or null for the built-in ones only.</param>
    public static ChaosDecision Evaluate(ChaosSettings settings, ChaosRequest? request, IncidentRecord? incident, KodoObservation? observation, DateTimeOffset now, IChaosActionCatalogue? actions = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        List<string> codes = [];
        if (!settings.Enabled)
        {
            return Refuse(ChaosCauses.Disabled);
        }

        if (!settings.IsValid())
        {
            return Refuse(ChaosCauses.SettingsInvalid);
        }

        if (request is null)
        {
            return Refuse(ChaosCauses.PlanInvalid);
        }

        if (!request.HasEnablePermission)
        {
            codes.Add(ChaosCauses.NoPermission);
        }

        if (request.StepUpVerifiedAt is not { } stepUp)
        {
            codes.Add(ChaosCauses.StepUpMissing);
        }
        else if (stepUp > now || now - stepUp > settings.MaxStepUpAge)
        {
            codes.Add(ChaosCauses.StepUpStale);
        }

        if (IncidentFreeze.IsFrozen(incident))
        {
            codes.Add(ChaosCauses.IncidentOpen);
        }

        if (observation is null)
        {
            codes.Add(ChaosCauses.StateUnknown);
        }
        else if (IsCritical(observation))
        {
            codes.Add(ChaosCauses.CriticalState);
        }

        if (ChaosTargetClassifier.Classify(request.Plan?.TargetId, settings.KnownProductionIds) != ChaosTargetClass.Sandbox)
        {
            codes.Add(ChaosCauses.TargetNotSandbox);
        }

        codes.AddRange(ChaosPlanValidator.Validate(request.Plan, settings, actions));
        return codes.Count == 0 ? new ChaosDecision(true, [ChaosCauses.Allowed]) : new ChaosDecision(false, codes);

        static ChaosDecision Refuse(string code) => new(false, [code]);
    }
}
