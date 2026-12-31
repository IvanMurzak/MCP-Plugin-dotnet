# Rider (GitHub Copilot)

Adds `rider-copilot` to the shared `AiAgentConfiguratorRegistry` for
[Unity-MCP #472](https://github.com/IvanMurzak/Unity-MCP/issues/472). This is separate from `rider-junie`.
Unity renders this registry directly; it needs a published McpPlugin release containing this addition before the
new selection appears. No consumer package pin or release version is changed by this contribution.

## Configuration contract

[GitHub's JetBrains instructions](https://docs.github.com/en/copilot/how-tos/copilot-in-your-ide/customize-copilot/extend-copilot-with-tools-and-context/extend-copilot-chat-with-mcp?tool=jetbrains)
list Rider and document a `servers` object, `command`/`args` for local servers and
`url` with `requestInit.headers.Authorization` for authenticated remote servers.
The configurator uses those shapes and the shared project pin/stdio arguments. OAuth output is credential-free;
explicit bearer credentials and Cloud project keys use the nested HTTP header shape.

The GitHub Copilot plugin's user config locations are:

- Windows: `~/AppData/Local/github-copilot/intellij/mcp.json`.
- macOS and Linux: `~/.config/github-copilot/intellij/mcp.json`.

GitHub's setup guide does not promise these paths as a public API. The user-global Unix location is reported in
[the official JetBrains Copilot feedback tracker](https://github.com/microsoft/copilot-intellij-feedback/issues/701),
including a still-open request for project-local configuration. A macOS Rider report uses that same location in
[#842](https://github.com/microsoft/copilot-intellij-feedback/issues/842).
The Windows location is also recorded in [Microsoft APM's integration request](https://github.com/microsoft/apm/issues/1225).
Use **GitHub Copilot Chat → Agent mode → Configure your MCP server → Add MCP Tools** to check the file opened by the
installed plugin. This is not Junie's `.junie/mcp/mcp.json` or Rider's built-in MCP server settings.

This file is shared across JetBrains projects. Configuring another game replaces the AI Game Developer entry with that
project's pinned connection. The configurator displays this scope explicitly. Other server entries and root settings
are preserved by the existing JSON writer.

## Validation and integration

The tests use temporary user-config files, never a developer's real Copilot config. They cover registry separation,
OS path selection, protocol shapes, pinned routing, credential stripping, idempotent writes, transport switches and
removal while preserving unrelated configuration. The shared configurator/writer regression suite is also run.

Public API addition: `RiderCopilotConfigurator`, with a public parameterless constructor. Existing configurators and
the settings API are unchanged. The existing `rider-64.png` consumer icon is reused; no asset metadata is introduced.

Live Rider/Unity verification has not been performed in this environment. After the shared package is released,
Unity can consume it through its normal dependency update process; the CLI's independently maintained registry in
AI-Game-Dev-CLI-Core needs a matching addition separately if CLI setup parity is desired.
