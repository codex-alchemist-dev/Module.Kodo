namespace Cdax.Kodo.Modules;

/// <summary>
/// The mandatory module health contract (doc 46 section 10.1). Every module implements it: liveness, readiness, declared
/// dependencies and a self-test. It is the one health contract; hosts adapt their own types to it and never define another.
/// </summary>
public interface IModuleHealth
{
    /// <summary>The stable module id, for example <c>kodo</c>. It does not change between releases.</summary>
    string ModuleId { get; }

    /// <summary>Is the module's execution alive? Must not perform I/O. Budget <see cref="ModuleHealthBudgets.Liveness"/>.</summary>
    ValueTask<HealthResult> LivenessAsync(CancellationToken ct);

    /// <summary>Can the module serve right now? May read cached dependency state. Budget <see cref="ModuleHealthBudgets.Readiness"/>.</summary>
    ValueTask<HealthResult> ReadinessAsync(CancellationToken ct);

    /// <summary>
    /// Every dependency the module uses, declared, with its kind. A red hard dependency makes this module not ready;
    /// a soft dependency makes it degraded.
    /// </summary>
    IReadOnlyList<DependencyDeclaration> Dependencies { get; }

    /// <summary>A bounded functional check. Side-effect free, or run inside a sandbox scope that is rolled back.</summary>
    ValueTask<SelfTestResult> SelfTestAsync(SelfTestScope scope, CancellationToken ct);
}

/// <summary>Whether a declared dependency must be ready for the module to be ready.</summary>
public enum DependencyKind
{
    /// <summary>A red hard dependency makes the module not ready.</summary>
    Hard,

    /// <summary>A red soft dependency makes the module degraded (doc 40 <c>SoftDependsOn</c>).</summary>
    Soft,
}

/// <summary>One declared dependency of a module.</summary>
/// <param name="Id">The dependency module's id.</param>
/// <param name="Kind">Hard or soft.</param>
/// <param name="MinVersion">The lowest version the module accepts, or null for any.</param>
public sealed record DependencyDeclaration(string Id, DependencyKind Kind, string? MinVersion = null);

/// <summary>The status a liveness, readiness or self-test check reports. <c>Unknown</c> never counts as pass.</summary>
public enum HealthStatus
{
    /// <summary>Healthy.</summary>
    Pass,

    /// <summary>Past a warning threshold, still serving.</summary>
    Warn,

    /// <summary>Failed.</summary>
    Fail,

    /// <summary>Could not be determined. Never counts as pass.</summary>
    Unknown,
}

/// <summary>The result of a liveness or readiness check.</summary>
/// <param name="Status">What the check found.</param>
/// <param name="Reason">A short reason, or null for a pass. Never contains secrets.</param>
/// <param name="Facts">Small named facts that explain the status, or null for none.</param>
public sealed record HealthResult(HealthStatus Status, string? Reason = null, IReadOnlyDictionary<string, string>? Facts = null)
{
    /// <summary>A passing result.</summary>
    public static HealthResult Pass() => new(HealthStatus.Pass);

    /// <summary>A result that says the state could not be determined.</summary>
    /// <param name="reason">Why.</param>
    public static HealthResult Unknown(string reason) => new(HealthStatus.Unknown, reason);

    /// <summary>A failing result.</summary>
    /// <param name="reason">Why.</param>
    public static HealthResult Fail(string reason) => new(HealthStatus.Fail, reason);
}

/// <summary>How much a self-test may do.</summary>
public enum SelfTestScope
{
    /// <summary>Seconds, read-only.</summary>
    Quick,

    /// <summary>Runs inside a sandbox scope that is rolled back. Scheduled or on demand.</summary>
    Full,
}

/// <summary>The result of a self-test.</summary>
/// <param name="Status">What the test found. A module that has no self-test reports <c>Unknown</c>, never <c>Pass</c>.</param>
/// <param name="Duration">How long the test ran.</param>
/// <param name="LeftNoResidue">True when the test left no rows or files behind.</param>
/// <param name="Reason">A short reason, or null for a pass.</param>
public sealed record SelfTestResult(HealthStatus Status, TimeSpan Duration, bool LeftNoResidue = true, string? Reason = null)
{
    /// <summary>The honest result of a module with no functional self-test yet: unknown, never pass.</summary>
    /// <param name="reason">Why there is no result.</param>
    public static SelfTestResult NotImplemented(string reason = "no self-test") => new(HealthStatus.Unknown, TimeSpan.Zero, true, reason);
}

/// <summary>The time budgets of the health checks (doc 46 section 10.1).</summary>
public static class ModuleHealthBudgets
{
    /// <summary>Liveness budget: 50 ms.</summary>
    public static readonly TimeSpan Liveness = TimeSpan.FromMilliseconds(50);

    /// <summary>Readiness budget: 500 ms.</summary>
    public static readonly TimeSpan Readiness = TimeSpan.FromMilliseconds(500);

    /// <summary>The longest a self-test may run: 60 s.</summary>
    public static readonly TimeSpan SelfTestCeiling = TimeSpan.FromSeconds(60);
}
