# Module.Kodo

Kodo is a health module. It runs probes against components, scores their state, keeps a tamper-evident journal of state
changes, and reports health through a wire contract. It has no host dependency: a host supplies the readings and the
clock, and Kodo does the rest. Its one dependency is `Cdax.Core` (the shared `Principal` type). It was extracted from the Bazaar platform (`codex-alchemist-dev/Bazaar`, see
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

## Actors and chaos actions

Who did something is a `Cdax.Core.Principal` (`user:dom`, `service:wizard`, `system:kodo`), never free text: incident openers,
transitions, journal entries, runbook starters, ring resumes. `IncidentController.SystemActor` is `system:kodo`. The chaos gate
takes a `PrincipalAction` (an actor and, optionally, who it acts for).

The set of chaos actions is open. `ChaosActionId` is a lowercase-hyphen name (`kill-module`); Kodo ships generic built-ins only
(`kill-module`, `slow-dependency`, `drop-frames`, `fill-disk`, `skew-clock`, `corrupt-slot-copy`). A host adds its own:

```csharp
using Cdax.Kodo.Chaos;

ChaosActionCatalogue actions = new();
ChaosActionId pause = actions.Register("pause-service");   // any lowercase-hyphen name

// A plan may use only actions its catalogue holds.
IReadOnlyList<string> problems = ChaosPlanValidator.Validate(plan, settings, actions);
ChaosDecision decision = ChaosGate.Evaluate(settings, request, incident, observation, now, actions);
```

An injector declares the one action it handles through `IChaosInjector.Action`.

## Build and test

A host that mounts this repo sets `CdaxCorePath` in its own `Directory.Build.props`, so one `Cdax.Core` is used.
The public API is pinned by `tests/Kodo.Tests/Api/PublicApi.txt` (regenerate with `KODO_UPDATE_API_SNAPSHOT=1`), and
`VocabularyScanTests` keeps consumer vocabulary out of public names and docs.

Targets .NET 11 (current stable, see `global.json`). CI also builds and tests on the .NET 12 preview (advisory).

```
git submodule update --init   # fetches external/Cdax.Core
dotnet build Module.Kodo.slnx -c Release
dotnet test Module.Kodo.slnx -c Release
dotnet format Module.Kodo.slnx --verify-no-changes
```

## Licence

AGPL-3.0-only. See `LICENSE`.
