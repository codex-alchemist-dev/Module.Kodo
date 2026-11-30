using Cdax.Kodo.Modules;
using Cdax.Kodo.Probes;
using Microsoft.Extensions.Time.Testing;

namespace Cdax.Kodo.Tests.Modules;

public sealed class ModuleHealthGateTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void ProbeIdFollowsTheCatalogue()
    {
        Assert.Equal("module.kodo.health", ModuleHealthGate.ProbeIdFor("kodo"));
    }

    [Fact]
    public async Task MissingContractIsUnknownWithContractMissing()
    {
        ProbeResult result = await ModuleHealthGate.EvaluateAsync("kodo", () => null, Ct);

        Assert.Equal(ProbeStatus.Unknown, result.Status);
        Assert.Equal(ProbeCauses.ContractMissing, result.Cause);
        Assert.Null(result.Error);
    }

    [Fact]
    public async Task ContractThatThrowsOnLoadIsUnknownWithContractError()
    {
        var error = new InvalidOperationException("load failed");

        ProbeResult result = await ModuleHealthGate.EvaluateAsync("kodo", () => throw error, Ct);

        Assert.Equal(ProbeStatus.Unknown, result.Status);
        Assert.Equal(ProbeCauses.ContractError, result.Cause);
        Assert.Same(error, result.Error);
    }

    [Fact]
    public async Task ReadinessThatThrowsIsUnknownNeverPass()
    {
        var error = new InvalidOperationException("check failed");
        var contract = new FakeModuleHealth("kodo", readiness: _ => throw error);

        ProbeResult result = await ModuleHealthGate.EvaluateAsync("kodo", () => contract, Ct);

        Assert.Equal(ProbeStatus.Unknown, result.Status);
        Assert.Equal(ProbeCauses.ContractError, result.Cause);
        Assert.Same(error, result.Error);
    }

    [Fact]
    public async Task ReadinessThatFaultsAsyncIsContractError()
    {
        var error = new InvalidOperationException("async fault");
        var contract = new FakeModuleHealth("kodo", readiness: async ct =>
        {
            await Task.Yield();
            throw error;
        });

        ProbeResult result = await ModuleHealthGate.EvaluateAsync("kodo", () => contract, Ct);

        Assert.Equal(ProbeCauses.ContractError, result.Cause);
        Assert.Same(error, result.Error);
    }

    [Fact]
    public async Task ContractWithAnotherModuleIdIsContractError()
    {
        ProbeResult result = await ModuleHealthGate.EvaluateAsync("kodo", () => new FakeModuleHealth("other"), Ct);

        Assert.Equal(ProbeStatus.Unknown, result.Status);
        Assert.Equal(ProbeCauses.ContractError, result.Cause);
    }

    [Theory]
    [InlineData(HealthStatus.Pass, ProbeStatus.Green, null)]
    [InlineData(HealthStatus.Warn, ProbeStatus.Amber, "readiness_warn")]
    [InlineData(HealthStatus.Fail, ProbeStatus.Red, ProbeCauses.NotReady)]
    [InlineData(HealthStatus.Unknown, ProbeStatus.Unknown, "readiness_unknown")]
    public async Task ReadinessMapsToTheProbeStatus(HealthStatus reported, ProbeStatus status, string? cause)
    {
        var contract = new FakeModuleHealth("kodo", readiness: _ => ValueTask.FromResult(new HealthResult(reported)));

        ProbeResult result = await ModuleHealthGate.EvaluateAsync("kodo", () => contract, Ct);

        Assert.Equal(status, result.Status);
        Assert.Equal(cause, result.Cause);
    }

    [Fact]
    public async Task FailedLivenessIsRedAndReadinessIsNotAsked()
    {
        var asked = false;
        var contract = new FakeModuleHealth(
            "kodo",
            liveness: _ => ValueTask.FromResult(HealthResult.Fail("stuck")),
            readiness: _ =>
            {
                asked = true;
                return ValueTask.FromResult(HealthResult.Pass());
            });

        ProbeResult result = await ModuleHealthGate.EvaluateAsync("kodo", () => contract, Ct);

        Assert.Equal(ProbeStatus.Red, result.Status);
        Assert.Equal(ProbeCauses.LivenessFailed, result.Cause);
        Assert.False(asked);
    }

    [Fact]
    public async Task ReadinessPastItsBudgetIsUnknownTimeoutNotAHang()
    {
        var time = new FakeTimeProvider();
        var contract = new FakeModuleHealth("kodo", readiness: async ct =>
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, time, ct);
            return HealthResult.Pass();
        });

        ValueTask<ProbeResult> pending = ModuleHealthGate.EvaluateAsync("kodo", () => contract, Ct, time);
        time.Advance(ModuleHealthBudgets.Readiness + TimeSpan.FromMilliseconds(1));
        ProbeResult result = await pending;

        Assert.Equal(ProbeStatus.Unknown, result.Status);
        Assert.Equal(ProbeCauses.Timeout, result.Cause);
    }

    [Fact]
    public async Task CancellationPropagatesInsteadOfBecomingContractError()
    {
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();
        var contract = new FakeModuleHealth("kodo", liveness: ct => throw new OperationCanceledException(ct));

        await Assert.ThrowsAsync<OperationCanceledException>(async () =>
            await ModuleHealthGate.EvaluateAsync("kodo", () => contract, cts.Token));
    }

    [Fact]
    public async Task OperationCanceledWithoutCancellationIsContractError()
    {
        var contract = new FakeModuleHealth("kodo", readiness: _ => throw new OperationCanceledException());

        ProbeResult result = await ModuleHealthGate.EvaluateAsync("kodo", () => contract, Ct);

        Assert.Equal(ProbeCauses.ContractError, result.Cause);
    }

    [Fact]
    public async Task EmptyModuleIdIsRejected()
    {
        await Assert.ThrowsAsync<ArgumentException>(async () =>
            await ModuleHealthGate.EvaluateAsync(" ", () => null, Ct));
    }
}
