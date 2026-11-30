using Cdax.Kodo.Modules;

namespace Cdax.Kodo.Tests.Modules;

/// <summary>A health contract fake whose checks are supplied by the test. By default every check passes and nothing is declared.</summary>
internal sealed class FakeModuleHealth(
    string moduleId,
    Func<CancellationToken, ValueTask<HealthResult>>? liveness = null,
    Func<CancellationToken, ValueTask<HealthResult>>? readiness = null,
    IReadOnlyList<DependencyDeclaration>? dependencies = null,
    Func<SelfTestScope, CancellationToken, ValueTask<SelfTestResult>>? selfTest = null) : IModuleHealth
{
    public string ModuleId { get; } = moduleId;

    public IReadOnlyList<DependencyDeclaration> Dependencies { get; } = dependencies ?? [];

    public ValueTask<HealthResult> LivenessAsync(CancellationToken ct) =>
        liveness is null ? ValueTask.FromResult(HealthResult.Pass()) : liveness(ct);

    public ValueTask<HealthResult> ReadinessAsync(CancellationToken ct) =>
        readiness is null ? ValueTask.FromResult(HealthResult.Pass()) : readiness(ct);

    public ValueTask<SelfTestResult> SelfTestAsync(SelfTestScope scope, CancellationToken ct) =>
        selfTest is null ? ValueTask.FromResult(SelfTestResult.NotImplemented()) : selfTest(scope, ct);
}

/// <summary>A contract whose <c>ModuleId</c> changes on every read, so it is not stable.</summary>
internal sealed class DriftingIdModuleHealth : IModuleHealth
{
    private int _reads;

    public string ModuleId => $"kodo{++_reads}";

    public IReadOnlyList<DependencyDeclaration> Dependencies => [];

    public ValueTask<HealthResult> LivenessAsync(CancellationToken ct) => ValueTask.FromResult(HealthResult.Pass());

    public ValueTask<HealthResult> ReadinessAsync(CancellationToken ct) => ValueTask.FromResult(HealthResult.Pass());

    public ValueTask<SelfTestResult> SelfTestAsync(SelfTestScope scope, CancellationToken ct) =>
        ValueTask.FromResult(SelfTestResult.NotImplemented());
}
