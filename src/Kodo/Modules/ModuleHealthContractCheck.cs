using Cdax.Kodo.Probes;

namespace Cdax.Kodo.Modules;

/// <summary>
/// The checks a module's contract test runs (doc 46 section 10.3). Pure: it returns the violations and does not assert,
/// so the xUnit base class in <c>Cdax.Kodo.Testing</c> and plain tests can both use it. Items 2 to 6 of the section need the
/// module's own I/O fakes and stay in the module's tests.
/// </summary>
public static class ModuleHealthContractCheck
{
    /// <summary>Runs the checks and returns one message per violation. An empty list passes.</summary>
    public static async ValueTask<IReadOnlyList<string>> VerifyAsync(
        string expectedModuleId,
        Func<IModuleHealth?> loadContract,
        CancellationToken ct,
        TimeProvider? time = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(expectedModuleId);
        ArgumentNullException.ThrowIfNull(loadContract);
        time ??= TimeProvider.System;

        var violations = new List<string>();
        IModuleHealth? contract;
        try
        {
            contract = loadContract();
        }
        catch (Exception error)
        {
            violations.Add($"The health contract could not be created: {error.Message}");
            return violations;
        }

        if (contract is null)
        {
            violations.Add("The module has no health contract.");
            return violations;
        }

        string firstModuleId = contract.ModuleId;
        if (firstModuleId != expectedModuleId)
        {
            violations.Add($"ModuleId is '{firstModuleId}', expected '{expectedModuleId}'.");
        }

        if (contract.ModuleId != firstModuleId)
        {
            violations.Add("ModuleId is not stable across reads.");
        }

        CheckDependencies(contract, expectedModuleId, violations);

        // The gate turns a throw, a null result, a timeout or a wrong identity into unknown. Report each as a violation.
        ProbeResult gated = await ModuleHealthGate.EvaluateAsync(expectedModuleId, () => contract, ct, time);
        if (gated.Cause == ProbeCauses.ContractError)
        {
            violations.Add($"A health check failed: {gated.Error?.Message ?? "no result"}");
        }
        else if (gated.Cause == ProbeCauses.Timeout)
        {
            violations.Add("Liveness or readiness outran its budget (50 ms and 500 ms).");
        }

        await CheckSelfTestAsync(contract, violations, ct);
        return violations;
    }

    private static void CheckDependencies(IModuleHealth contract, string moduleId, List<string> violations)
    {
        IReadOnlyList<DependencyDeclaration>? dependencies = contract.Dependencies;
        if (dependencies is null)
        {
            violations.Add("Dependencies is null; declare an empty list when there are none.");
            return;
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (DependencyDeclaration dependency in dependencies)
        {
            if (string.IsNullOrWhiteSpace(dependency.Id))
            {
                violations.Add("A declared dependency has a blank id.");
            }
            else if (dependency.Id == moduleId)
            {
                violations.Add("A module cannot depend on itself.");
            }
            else if (!seen.Add(dependency.Id))
            {
                violations.Add($"Dependency '{dependency.Id}' is declared twice.");
            }
        }
    }

    private static async ValueTask CheckSelfTestAsync(IModuleHealth contract, List<string> violations, CancellationToken ct)
    {
        try
        {
            SelfTestResult result = await contract.SelfTestAsync(SelfTestScope.Quick, ct);
            if (result is null)
            {
                violations.Add("The self-test returned no result.");
            }
            else if (result.Duration > ModuleHealthBudgets.SelfTestCeiling)
            {
                violations.Add("The self-test outran its 60 s ceiling.");
            }
            else if (result.Status == HealthStatus.Pass && !result.LeftNoResidue)
            {
                violations.Add("The self-test passed but reports residue.");
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception error)
        {
            violations.Add($"The self-test threw: {error.Message}");
        }
    }
}
