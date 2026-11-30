using Cdax.Kodo.Modules;
using Xunit;

namespace Cdax.Kodo.Testing;

/// <summary>
/// The contract test base a module's test project inherits (doc 46 section 10.3). It runs identity, stable id, declared
/// dependencies, the liveness and readiness budgets, and that the quick self-test completes honestly. The I/O fake, residue and
/// mutation checks need the module's own services and stay in the module's tests.
/// </summary>
public abstract class ModuleHealthContractTests<TModule>
    where TModule : class, IModuleHealth
{
    /// <summary>The module's stable id, for example <c>kodo</c>.</summary>
    protected abstract string ExpectedModuleId { get; }

    /// <summary>Builds the module's health contract as the loader would load it.</summary>
    protected abstract TModule CreateContract();

    /// <summary>The module health contract is created without throwing and is not null.</summary>
    [Fact]
    public void ContractIsPresent()
    {
        Assert.NotNull(CreateContract());
    }

    /// <summary>The contract passes the module health checks for the expected module id.</summary>
    [Fact]
    public async Task ContractPassesTheContractChecks()
    {
        IReadOnlyList<string> violations = await ModuleHealthContractCheck.VerifyAsync(
            ExpectedModuleId,
            () => CreateContract(),
            TestContext.Current.CancellationToken);

        if (violations.Count > 0)
        {
            Assert.Fail("Module health contract violations: " + string.Join("; ", violations));
        }
    }

    /// <summary>A module with no real self-test must say so: a pass with no work behind it fails the suite (doc 46 section 10.3 item 7).</summary>
    [Fact]
    public async Task SelfTestDoesNotPassWithoutRunning()
    {
        SelfTestResult result = await CreateContract().SelfTestAsync(SelfTestScope.Quick, TestContext.Current.CancellationToken);

        if (result.Status == HealthStatus.Pass && result.Duration == TimeSpan.Zero)
        {
            Assert.Fail("The self-test passed in zero time, so it ran nothing. Report Unknown until it runs a real check.");
        }
    }
}
