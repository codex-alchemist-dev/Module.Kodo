using Cdax.Kodo.Probes;

namespace Cdax.Kodo.Tests.Api;

// These tests exercise the public entry points the README documents, so the README example stays runnable.
public sealed class PublicApiUsageTests
{
    [Fact]
    public async Task A_healthy_probe_reports_green()
    {
        using Bulkhead bulkhead = new("local", maxConcurrency: 4);
        ProbeRunner runner = new(bulkhead, new CircuitBreaker());

        ProbeResult result = await runner.RunAsync(
            _ => Task.FromResult(ProbeResult.Green()),
            timeout: TimeSpan.FromSeconds(2), cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(ProbeStatus.Green, result.Status);
        Assert.Null(result.Cause);
    }

    [Fact]
    public async Task A_probe_that_throws_reports_red_with_the_exception()
    {
        using Bulkhead bulkhead = new("local", maxConcurrency: 4);
        ProbeRunner runner = new(bulkhead, new CircuitBreaker());
        InvalidOperationException boom = new("disk gone");

        ProbeResult result = await runner.RunAsync(
            _ => throw boom,
            timeout: TimeSpan.FromSeconds(2), cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(ProbeStatus.Red, result.Status);
        Assert.Equal(ProbeCauses.ProbeException, result.Cause);
        Assert.Same(boom, result.Error);
    }

    [Fact]
    public async Task A_probe_that_runs_past_its_timeout_reports_unknown_timeout()
    {
        using Bulkhead bulkhead = new("local", maxConcurrency: 4);
        ProbeRunner runner = new(bulkhead, new CircuitBreaker());

        ProbeResult result = await runner.RunAsync(
            async ct => { await Task.Delay(Timeout.Infinite, ct); return ProbeResult.Green(); },
            timeout: TimeSpan.FromMilliseconds(50), cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(ProbeStatus.Unknown, result.Status);
        Assert.Equal(ProbeCauses.Timeout, result.Cause);
    }

    [Fact]
    public async Task The_breaker_opens_after_the_failure_threshold_and_skips_the_probe()
    {
        using Bulkhead bulkhead = new("local", maxConcurrency: 4);
        ProbeRunner runner = new(bulkhead, new CircuitBreaker(failureThreshold: 1));
        int calls = 0;

        _ = await runner.RunAsync(_ => { calls++; throw new InvalidOperationException(); }, TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken);
        ProbeResult second = await runner.RunAsync(_ => { calls++; return Task.FromResult(ProbeResult.Green()); }, TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken);

        Assert.Equal(1, calls);
        Assert.Equal(ProbeCauses.BreakerOpen, second.Cause);
    }

    [Fact]
    public void A_bulkhead_reports_its_pool_and_limit()
    {
        using Bulkhead bulkhead = new("remote", maxConcurrency: 2);

        Assert.Equal("remote", bulkhead.Pool);
        Assert.Equal(2, bulkhead.MaxConcurrency);
    }
}
