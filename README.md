# Module.Kodo

Kodo is a health module. It runs probes against components, scores their state, keeps a tamper-evident journal of state
changes, and reports health through a wire contract. It has no host dependency: a host supplies the readings and the
clock, and Kodo does the rest. It was extracted from the Bazaar platform (`codex-alchemist-dev/Bazaar`, see
`docs/design/46-kodo-health-module.md` and `docs/design/85-extraction-portability.md` there).

## Projects

| Project | Purpose |
|---|---|
| `src/Kodo` | The library: probes, evaluator, journal, export, responder, incidents and wire DTOs (`Cdax.Kodo.Contracts`). No host dependency. |
| `src/Kodo.Testing` | xUnit v3 base classes for module health contract tests. Test-only. |
| `tests/Kodo.Tests` | Unit and API tests. |

Namespaces are `Cdax.Kodo.*`. The wire contract lives in `Cdax.Kodo.Contracts`.

## Usage

Run a probe under a bulkhead (a concurrency cap) and a circuit breaker:

```csharp
using Cdax.Kodo.Probes;

using Bulkhead bulkhead = new("local", maxConcurrency: 4);
ProbeRunner runner = new(bulkhead, new CircuitBreaker());

ProbeResult result = await runner.RunAsync(
    ct => Task.FromResult(ProbeResult.Green()),
    timeout: TimeSpan.FromSeconds(2));

// result.Status is ProbeStatus.Green. A throwing probe gives Red with ProbeCauses.ProbeException.
// A probe that runs past the timeout gives Unknown with ProbeCauses.Timeout.
```

After `CircuitBreaker` trips (five failures by default), the runner returns `ProbeResult.BreakerOpen()` without calling the
probe, until the cooldown passes. The pattern is pinned by `tests/Kodo.Tests/Api/PublicApiUsageTests.cs`.

Encode and decode status snapshots with the wire codec:

```csharp
using Cdax.Kodo.Contracts;

// snapshot is a KodoStatusSnapshotDto, for example from KodoStatusSnapshotBuilder.Build.
byte[] json = KodoWireCodec.EncodeSnapshot(snapshot);
KodoStatusSnapshotDto? decoded = KodoWireCodec.DecodeSnapshot(json);
```

## Build and test

Targets .NET 11 (current stable, see `global.json`). CI also builds and tests on the .NET 12 preview (advisory).

```
dotnet build Module.Kodo.slnx -c Release
dotnet test Module.Kodo.slnx -c Release
dotnet format Module.Kodo.slnx --verify-no-changes
```

## Licence

AGPL-3.0-only. See `LICENSE`.
