# Module.Kodo

Kodo is a health module: it watches component state, scores it, keeps a tamper-evident journal of state changes, and
reports health through a module health contract. This repository holds the standalone library, extracted from the
Bazaar platform (`codex-alchemist-dev/Bazaar`, docs/design/46-kodo-health-module.md and doc 85).

## Projects

| Project | Purpose |
|---|---|
| `src/Kodo` | The library: evaluator, journal, probes, export, responder and wire DTOs (`Kodo.Contracts`). No host dependency. |
| `src/Kodo.Testing` | xUnit v3 base classes for module health contract tests. Test-only. |
| `tests/Kodo.Tests` | Unit tests. Run with `dotnet test Module.Kodo.slnx -c Release`. |

## Build

Targets .NET 11 (see `global.json`). Build and test with `dotnet build` and `dotnet test` on `Module.Kodo.slnx`.
Check formatting with `dotnet format Module.Kodo.slnx --verify-no-changes`.

## Licence

AGPL-3.0-only. See `LICENSE`.
