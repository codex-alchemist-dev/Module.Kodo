using Cdax.Kodo.Probes;

namespace Cdax.Kodo.Modules;

/// <summary>
/// The loader gate for the module health contract (doc 46 section 10). A module with no contract, a contract that throws,
/// a contract that reports under another identity, or a check that outruns its budget is unknown, never green.
/// </summary>
public static class ModuleHealthGate
{
    /// <summary>The probe id the catalogue gives a module's health probe (doc 46 section 9.1).</summary>
    public static string ProbeIdFor(string moduleId) => $"module.{moduleId}.health";

    /// <summary>
    /// Loads the module's contract and reports its health from liveness, then readiness, each under its budget.
    /// <paramref name="loadContract"/> may return null (no contract) or throw (a broken contract); both give unknown.
    /// Cancellation is not a contract failure and propagates to the caller.
    /// </summary>
    public static async ValueTask<ProbeResult> EvaluateAsync(
        string moduleId,
        Func<IModuleHealth?> loadContract,
        CancellationToken ct,
        TimeProvider? time = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(moduleId);
        ArgumentNullException.ThrowIfNull(loadContract);
        time ??= TimeProvider.System;

        try
        {
            IModuleHealth? contract = loadContract();
            if (contract is null)
            {
                return ProbeResult.ContractMissing();
            }

            if (contract.ModuleId != moduleId)
            {
                return ProbeResult.ContractError(new InvalidOperationException(
                    $"Health contract identity {contract.ModuleId} does not match module {moduleId}."));
            }

            Budgeted<HealthResult> live = await RunBudgetedAsync(contract.LivenessAsync, ModuleHealthBudgets.Liveness, time, ct);
            ProbeResult? liveVerdict = Judge(live, "liveness");
            if (liveVerdict is not null && liveVerdict.Status != ProbeStatus.Amber)
            {
                return liveVerdict;
            }

            Budgeted<HealthResult> ready = await RunBudgetedAsync(contract.ReadinessAsync, ModuleHealthBudgets.Readiness, time, ct);
            ProbeResult? readyVerdict = Judge(ready, "readiness");
            return Worst(liveVerdict, readyVerdict) ?? ProbeResult.Green();
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception error)
        {
            return ProbeResult.ContractError(error);
        }
    }

    /// <summary>Runs one check under a budget. A check that ignores its token is abandoned at the budget, not awaited.</summary>
    internal static async ValueTask<Budgeted<T>> RunBudgetedAsync<T>(
        Func<CancellationToken, ValueTask<T>> check,
        TimeSpan budget,
        TimeProvider time,
        CancellationToken ct)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
        Task<T> work = check(linked.Token).AsTask();
        Task delay = Task.Delay(budget, time, linked.Token);
        Task finished = await Task.WhenAny(work, delay);
        if (finished == work)
        {
            await linked.CancelAsync();
            return new Budgeted<T>(await work, false);
        }

        ct.ThrowIfCancellationRequested();
        await linked.CancelAsync();
        _ = work.ContinueWith(static t => _ = t.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
        return new Budgeted<T>(default, true);
    }

    private static ProbeResult? Judge(Budgeted<HealthResult> run, string what)
    {
        if (run.TimedOut)
        {
            return ProbeResult.Timeout();
        }

        HealthResult? result = run.Value;
        if (result is null)
        {
            return ProbeResult.ContractError(new InvalidOperationException($"Health contract returned no {what} result."));
        }

        return result.Status switch
        {
            HealthStatus.Pass => null,
            HealthStatus.Warn => ProbeResult.Amber($"{what}_warn"),
            HealthStatus.Fail => ProbeResult.Red(what == "liveness" ? ProbeCauses.LivenessFailed : ProbeCauses.NotReady),
            _ => ProbeResult.Unknown($"{what}_unknown"),
        };
    }

    // Red beats Unknown beats Amber beats Green (an unknown is never better than a warning, doc 46 section 9).
    private static ProbeResult? Worst(ProbeResult? a, ProbeResult? b)
    {
        if (a is null)
        {
            return b;
        }

        return b is null || Rank(a.Status) >= Rank(b.Status) ? a : b;
    }

    private static int Rank(ProbeStatus status) => status switch
    {
        ProbeStatus.Red => 3,
        ProbeStatus.Unknown => 2,
        ProbeStatus.Amber => 1,
        _ => 0,
    };

    /// <summary>The outcome of a budgeted run.</summary>
    internal readonly record struct Budgeted<T>(T? Value, bool TimedOut);
}
