namespace Cdax.Kodo.Evaluator;

/// <summary>
/// Kodo's health state (doc 46 section 8.1). <see cref="Frozen"/> is incident mode: the underlying
/// health state is still computed and shown beside it (section 8.1 and 16.3). The evaluator's
/// underlying state is never <see cref="Frozen"/>.
/// </summary>
/// <remarks>
/// The client-derived <c>unobserved</c> value (section 8.3) is deliberately not a member: Kodo cannot
/// report its own death, so the server never produces it.
/// </remarks>
public enum KodoState
{
    /// <summary>Kodo is healthy.</summary>
    Healthy,

    /// <summary>Kodo is degraded.</summary>
    Degraded,

    /// <summary>Kodo is failing.</summary>
    Failing,

    /// <summary>Kodo is recovering.</summary>
    Recovering,

    /// <summary>Kodo is frozen (incident mode).</summary>
    Frozen,
}
