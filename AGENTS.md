# AGENTS.md

MCP Plugin for .NET — a SignalR bridge that lets heavy .NET apps (Unity, WPF, game servers) expose
MCP tools/prompts/resources to AI clients without being spawned as subprocesses. Four NuGet
packages: `McpPlugin` (client), `McpPlugin.Server` (bridge), `McpPlugin.Common` (shared), `McpPlugin.Rql` (RQL value layer
of engine plugins).

## Build / run

```bash
dotnet build McpPlugin.sln
dotnet test
cd DemoWebApp && dotnet run port=11111 client-transport=stdio
```

## Critical invariants

- ALL `.cs` files must start with the ASCII art Apache 2.0 license header — copy from any existing file.
- Namespaces are reverse-domain `com.IvanMurzak.McpPlugin.*` — not standard C# convention.
- Version is single-sourced in `McpPlugin/McpPlugin.csproj`; use `python commands/bump_version.py --new-version <x.y.z>` to change it.
- `McpPlugin.Rql` is the only project that may depend on RQL (PolyForm Shield); `McpPlugin` must not.
- Public API changes here cascade to Unity-MCP and downstream extensions — call them out to the owner in the PR.

## Layout

- `McpPlugin/`, `McpPlugin.Server/`, `McpPlugin.Common/`, `McpPlugin.Rql/` — the four packed libraries; source under `src/<area>/`.
  `src/ReflectorNet/` (Common: `Reflector`, JSON, JSON Schema, type names; McpPlugin: `MethodWrapper`, `MainThread`) came from
  the ReflectorNet repo and keeps its namespaces (`com.IvanMurzak.ReflectorNet.*`), so that consumers compile unchanged.
- `McpPlugin.Tests/`, `McpPlugin.Server.Tests/`, `McpPlugin.Rql.Tests/` — xUnit tests of the client, the server and the RQL layer; put a
  test in the project of the code it covers.
- `McpPlugin.Common/build/` — MSBuild targets in the package (MCPP001: an old ReflectorNet beside McpPlugin).
- `McpPlugin.Common.Tests/` (+ `.OuterAssembly`) — xUnit tests of the code in `src/ReflectorNet/`; `Package/` — of the packed targets.
- `McpPlugin.Tests/Golden/` — text goldens of everything an agent sees of a reflected tool (schemas, arguments, results).
- `McpPlugin.Tests.LockHarness/`, `McpPlugin.Tests.RefreshHarness/` — helper processes used by tests.
- `McpPlugin.NullEngine/` — engine-free test host (see its README).
- `DemoWebApp/`, `DemoConsoleApp/` — runnable demos.
- `commands/` — maintainer Python, stdlib only (version bump, release notes);
  their unit tests are `scripts/test_commands.py`.
- `scripts/` + `tests/chain-fixtures/` — chain-testing fixture tooling (`docs/chain-fixtures.md`),
  `phase2_gate_matrix.py` (the Phase-2 gate as one command) and `release_dependency_guard.py`
  (release.yml's first check: no pre-release/unpublished pins, no local feed).
- `docs/agents/` — agent reference docs (below); other `docs/` — design notes and migration guides.
- `.specify/`, `specs/` — spec-kit constitution, templates and feature specs.

## Find detail in

- `docs/agents/architecture.md` — Bridge architecture, packages, SignalR hub endpoint
- `docs/agents/patterns.md` — `[AiToolType]` / `[AiTool]` examples (and the `[McpPlugin*]` obsolete-alias compatibility note), builder & server registration
- `docs/agents/style.md` — Code style mandates (LangVersion, R3, NLog, DI, disposal)
- `docs/agents/testing.md` — xUnit + Shouldly + Moq conventions, filtered test commands
- `docs/agents/release.md` — Versioning, bump-version, CI release flow
