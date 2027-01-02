# Tool failure logging

Addresses [Unity-MCP #1293](https://github.com/IvanMurzak/Unity-MCP/issues/1293) in the shared plugin.

`RunTool` and `McpToolManager` previously both logged a reflected tool failure. The manager now owns the failure log
for the specific runner and request it invokes, keeping the original exception for the logger. `RunTool` still logs
when used directly. An internal async-flow scope matches both runner identity and request id, restores nested scopes,
and becomes inactive at disposal so background work cannot inherit permanent log suppression.

The first `csharp-exec` (or legacy `script-execute`) reload refusal is logged immediately. Repeated identical refusals
in the same five-second window are counted. The count is flushed when another response arrives, the next refusal is
outside that window, or the manager is disposed (including reload/shutdown cleanup). A batch of 11 refusals therefore
produces its first warning and a summary of 11 total / 10 suppressed, rather than 22 warnings. There is no background
timer: an idle manager reports its pending count on its next response or disposal.

Grouping requires all of: the C# tool name, error status, `Unavailable`, the existing not-executed HTTP 503 marker,
and the reload-refusal text. A snippet that ran and failed with similar text is logged on every failure. Different
messages and other tools are not grouped. Only logging changes; the reload guard, response messages, HTTP status,
request ids, retry metadata, tool execution and existing error severity classification are unchanged.

No public API or package version changes are introduced. This ships through the shared McpPlugin package before
Unity can consume it. Tests exercise the actual runner/manager and MEL log capture; they do not require Unity.
Live Unity Console validation has not been performed locally.
