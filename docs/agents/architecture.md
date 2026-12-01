# Architecture

MCP Plugin for .NET — a bridge architecture that decouples MCP (Model Context Protocol) servers from .NET applications using SignalR. Allows heavy .NET apps (Unity, WPF, game servers) to expose tools/prompts/resources to AI clients like Claude Desktop without being spawned as subprocesses.

Four NuGet packages, one version (currently in `McpPlugin/McpPlugin.csproj`):

- **McpPlugin** (client library, netstandard2.1/net8.0/net9.0/net10.0) — Embedded in .NET apps. Connects to the bridge via SignalR. Key classes: `McpPlugin`, `McpPluginBuilder`, `McpManager`, `McpToolManager`, `ConnectionManager`.
- **McpPlugin.Server** (bridge/gateway, net8.0/net9.0/net10.0) — ASP.NET Core hosted service. MCP clients (Claude) connect via stdio/HTTP; .NET apps connect via SignalR. Key classes: `McpServerService`, `McpServerHub`, `ToolRouter` (static partial), `PromptRouter` (static partial), `ResourceRouter` (static partial).
- **McpPlugin.Common** (shared, netstandard2.1/net8.0/net9.0/net10.0) — DTOs, hub interfaces, `DataArguments` (CLI arg parsing), `Version` handshake, and `Reflector`: JSON Schema, JSON and type names of .NET types (`src/ReflectorNet/`, moved from the ReflectorNet repo at 7d2bbf1 with its `com.IvanMurzak.ReflectorNet.*` namespaces; `MethodWrapper` and `MainThread` are in McpPlugin). The ReflectorNet repo now builds only type forwards to these two, for assemblies compiled against ReflectorNet 5; ReflectorNet 5 itself next to this McpPlugin means the same types twice (CS0433).
- **McpPlugin.Rql** (RQL value layer, netstandard2.1/net8.0/net9.0/net10.0) — for engine plugins, references McpPlugin and `com.IvanMurzak.Rql`. `RqlHost` is what differs between engines; `RqlToolBinding` (`IToolBinding`) and `RqlJsonConverter` (System.Text.Json) use it. See its README.

net10.0 is built only by a .NET 10+ SDK (a `NETCoreSdkVersion` condition in each multi-targeted csproj and
the demos): chain consumers still build this repo from source with SDK 9, which then builds exactly the
netstandard2.1/net8.0/net9.0 set. CI and release install 10.0.x, and `release.yml`/`deploy.yml` fail a
package that lacks any expected `lib/<tfm>`.

```
.NET App ──SignalR──► McpPlugin.Server ◄──stdio/HTTP── Claude Desktop
                      (bridge on :8080)
```

Hub endpoint: `/hub/mcp-server`
