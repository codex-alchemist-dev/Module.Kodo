using Cdax.Kodo.Modules;

namespace Cdax.Kodo.Tests.Modules;

public sealed class ModuleHealthContractCheckTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task WellFormedContractPassesEveryCheck()
    {
        var contract = new FakeModuleHealth("kodo", dependencies: [new DependencyDeclaration("database", DependencyKind.Hard)]);

        Assert.Empty(await ModuleHealthContractCheck.VerifyAsync("kodo", () => contract, Ct));
    }

    [Fact]
    public async Task MissingContractIsAViolation()
    {
        IReadOnlyList<string> violations = await ModuleHealthContractCheck.VerifyAsync("kodo", () => null, Ct);

        Assert.Single(violations);
        Assert.Contains("no health contract", violations[0]);
    }

    [Fact]
    public async Task ContractThatCannotBeCreatedIsAViolation()
    {
        IReadOnlyList<string> violations = await ModuleHealthContractCheck.VerifyAsync(
            "kodo", () => throw new InvalidOperationException("no factory"), Ct);

        Assert.Single(violations);
        Assert.Contains("could not be created", violations[0]);
    }

    [Fact]
    public async Task WrongModuleIdIsAViolation()
    {
        IReadOnlyList<string> violations = await ModuleHealthContractCheck.VerifyAsync("kodo", () => new FakeModuleHealth("other"), Ct);

        Assert.Contains(violations, v => v.StartsWith("ModuleId is 'other'", StringComparison.Ordinal));
    }

    [Fact]
    public async Task UnstableModuleIdIsAViolation()
    {
        IReadOnlyList<string> violations = await ModuleHealthContractCheck.VerifyAsync("kodo", () => new DriftingIdModuleHealth(), Ct);

        Assert.Contains(violations, v => v.Contains("not stable across reads", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ThrowingReadinessIsAViolation()
    {
        var contract = new FakeModuleHealth("kodo", readiness: _ => throw new InvalidOperationException("boom"));

        IReadOnlyList<string> violations = await ModuleHealthContractCheck.VerifyAsync("kodo", () => contract, Ct);

        Assert.Contains(violations, v => v.StartsWith("A health check failed: boom", StringComparison.Ordinal));
    }

    [Fact]
    public async Task SelfDependencyDuplicateAndBlankDependenciesAreViolations()
    {
        var contract = new FakeModuleHealth("kodo", dependencies:
        [
            new DependencyDeclaration("kodo", DependencyKind.Hard),
            new DependencyDeclaration("db", DependencyKind.Hard),
            new DependencyDeclaration("db", DependencyKind.Soft),
            new DependencyDeclaration(" ", DependencyKind.Soft),
        ]);

        IReadOnlyList<string> violations = await ModuleHealthContractCheck.VerifyAsync("kodo", () => contract, Ct);

        Assert.Contains(violations, v => v.Contains("depend on itself", StringComparison.Ordinal));
        Assert.Contains(violations, v => v.Contains("'db' is declared twice", StringComparison.Ordinal));
        Assert.Contains(violations, v => v.Contains("blank id", StringComparison.Ordinal));
    }

    [Fact]
    public async Task PassingSelfTestThatLeftResidueIsAViolation()
    {
        var contract = new FakeModuleHealth("kodo", selfTest: (_, _) => ValueTask.FromResult(
            new SelfTestResult(HealthStatus.Pass, TimeSpan.FromMilliseconds(5), LeftNoResidue: false)));

        IReadOnlyList<string> violations = await ModuleHealthContractCheck.VerifyAsync("kodo", () => contract, Ct);

        Assert.Contains(violations, v => v.Contains("residue", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ThrowingSelfTestIsAViolation()
    {
        var contract = new FakeModuleHealth("kodo", selfTest: (_, _) => throw new InvalidOperationException("nope"));

        IReadOnlyList<string> violations = await ModuleHealthContractCheck.VerifyAsync("kodo", () => contract, Ct);

        Assert.Contains(violations, v => v.StartsWith("The self-test threw: nope", StringComparison.Ordinal));
    }

    [Fact]
    public async Task EmptyExpectedModuleIdIsRejected()
    {
        await Assert.ThrowsAsync<ArgumentException>(async () =>
            await ModuleHealthContractCheck.VerifyAsync("", () => null, Ct));
    }
}
