/*
┌────────────────────────────────────────────────────────────────────────┐
│  Author: Ivan Murzak (https://github.com/IvanMurzak)                   │
│  Repository: GitHub (https://github.com/IvanMurzak/MCP-Plugin-dotnet)  │
│  Copyright (c) 2025 Ivan Murzak                                        │
│  Licensed under the Apache License, Version 2.0.                       │
│  See the LICENSE file in the project root for more information.        │
└────────────────────────────────────────────────────────────────────────┘
*/
using System.Text.Json;
using System.Text.Json.Nodes;

namespace com.IvanMurzak.McpPlugin.Common
{
    public static partial class Consts
    {
        public static partial class MCP
        {
            public static readonly JsonElement EmptyInputSchema = JsonDocument.Parse("{ \"type\": \"object\", \"additionalProperties\": false }").RootElement;

            private static readonly JsonNode _emptyInputSchemaNodeTemplate = new JsonObject()
            {
                ["type"] = "object",
                ["additionalProperties"] = false
            };

            public static JsonNode EmptyInputSchemaNode => _emptyInputSchemaNodeTemplate.DeepClone();

            public static class Plugin
            {
                public const int LinesLimit = 1000;

                /// <summary>
                /// What a plugin supports beyond the base protocol, listed in its version handshake
                /// (<c>RequestVersionHandshake.Capabilities</c>). The server uses a feature only with a plugin that
                /// listed it, so an older plugin keeps its previous behaviour.
                /// </summary>
                public static class Capabilities
                {
                    /// <summary>The plugin handles <c>IClientCallCancellation.CancelCall</c>.</summary>
                    public const string CancelCall = "cancel-call";
                }

                public static partial class Args
                {
                    public const string McpServerEndpoint = "mcp-server-endpoint";
                    public const string McpServerTimeout = "mcp-server-timeout";
                    // The plugin-side shared-token args/env (`mcp-plugin-token` / `MCP_PLUGIN_TOKEN`) were
                    // removed in mcp-authorize b7: the plugin now presents an auto-refreshed account JWT via
                    // ConnectionConfig.CredentialProvider (machine-store), never a static shared token.
                    public const string McpSkillsFolder = "mcp-skills-folder";
                }

                public static class Env
                {
                    public const string McpServerEndpoint = "MCP_SERVER_ENDPOINT";
                    public const string McpServerTimeout = "MCP_SERVER_TIMEOUT";
                    public const string McpSkillsFolder = "MCP_SKILLS_FOLDER";
                }
            }
            public static partial class Server
            {
                public static partial class Args
                {
                    public const string Port = "port";
                    public const string PluginTimeout = "plugin-timeout";
                    public const string ToolTimeout = "tool-timeout";
                    public const string ClientTransportMethod = "client-transport";
                    public const string Token = "token";
                    public const string Authorization = "authorization";
                    public const string IdleTimeoutSeconds = "idle-timeout-seconds";
                    public const string MaxIdleSessionCount = "max-idle-session-count";

                    // Plugin reconnect handling (server). See DefaultPluginReconnectGraceSeconds and
                    // DefaultPluginReconnectWaitSeconds.
                    public const string PluginReconnectGraceSeconds = "plugin-reconnect-grace-seconds";
                    public const string PluginReconnectWaitSeconds = "plugin-reconnect-wait-seconds";

                    // The process the server must not outlive. See DataArguments.OwnerProcessId.
                    public const string OwnerPid = "owner-pid";

                    // OAuth resource-server arguments (mcp-authorize b2).
                    // <c>auth</c> is the target-state name for <c>authorization</c> ({none|oauth});
                    // the legacy <c>authorization</c> arg is retained until the legacy surface is
                    // removed (mcp-authorize b5).
                    public const string Auth = "auth";
                    public const string AuthIssuer = "auth-issuer";
                    public const string PublicUrl = "public-url";

                    // Optional server-side metadata / fetch-base override (auth-fixes L2a / Gap B).
                    // When set, the resource server fetches JWKS / introspection /
                    // enrollment from this base instead of <c>auth-issuer</c>; the token <c>iss</c>
                    // check and the RFC 9728 PRM <c>authorization_servers</c> stay on <c>auth-issuer</c>.
                    // Unset (default, incl. all of prod) → byte-identical to deriving from the issuer.
                    public const string AuthMetadataUrl = "auth-metadata-url";
                    public const string Bind = "bind";

                    // Project pin (mcp-authorize b3, design 04 D14). The stdio spawn arg carrying the
                    // session's project pin (first 8 hex chars of the ProjectIdentity SHA-256). The
                    // HTTP equivalent is the /p/&lt;pin&gt; URL path segment.
                    public const string Project = "project";
                }

                /// <summary>
                /// Query-string parameters an engine plugin sends on its SignalR hub connection to
                /// register its instance metadata in <c>oauth</c> account routing (mcp-authorize b3,
                /// design 04). Non-secret; the credential itself always travels in the
                /// <c>Authorization</c> header (never the query). The wire format is finalized in b7.
                /// </summary>
                public static class HubQuery
                {
                    public const string InstanceId = "instance_id";
                    public const string Engine = "engine";
                    public const string ProjectName = "project_name";
                    public const string ProjectPathHash = "project_path_hash";

                    // Dual-hash transition (auth-fixes T3 / defect B5). The plugin sends BOTH the v2
                    // hash (above, separator-normalized) AND this v1 legacy hash so a session pinned by
                    // an OLD config (v1 pin) still matches a NEW plugin. The server pin-matches either.
                    public const string ProjectPathHashLegacy = "project_path_hash_legacy";

                    public const string MachineName = "machine_name";

                    /// <summary>
                    /// The plugin's role, <c>editor</c> or <c>runtime</c> (see <see cref="ClientRoles"/>). Read in the
                    /// single-project modes (<c>none</c>, <c>token</c>): the server keeps one connection per role and
                    /// routes to the editor. Ignored by <c>oauth</c>.
                    /// <see cref="ClientRoleHeader"/> is the header alternative.
                    /// </summary>
                    public const string ClientRole = "client_role";
                }

                /// <summary>Header alternative to the <see cref="HubQuery.ClientRole"/> hub query parameter.</summary>
                public const string ClientRoleHeader = "X-Client-Role";

                public static partial class Env
                {
                    public const string Port = "MCP_PLUGIN_PORT";
                    public const string PluginTimeout = "MCP_PLUGIN_CLIENT_TIMEOUT";
                    public const string ToolTimeout = "MCP_PLUGIN_TOOL_TIMEOUT";
                    public const string ClientTransportMethod = "MCP_PLUGIN_CLIENT_TRANSPORT";
                    public const string Token = "MCP_PLUGIN_TOKEN";
                    public const string Authorization = "MCP_AUTHORIZATION";
                    public const string IdleTimeoutSeconds = "MCP_PLUGIN_IDLE_TIMEOUT_SECONDS";
                    public const string MaxIdleSessionCount = "MCP_PLUGIN_MAX_IDLE_SESSION_COUNT";
                    public const string PluginReconnectGraceSeconds = "MCP_PLUGIN_RECONNECT_GRACE_SECONDS";
                    public const string PluginReconnectWaitSeconds = "MCP_PLUGIN_RECONNECT_WAIT_SECONDS";

                    public const string OwnerPid = "MCP_PLUGIN_OWNER_PID";

                    // OAuth resource-server environment variables (mcp-authorize b2).
                    public const string Auth = "MCP_AUTH";
                    public const string AuthIssuer = "MCP_AUTH_ISSUER";
                    public const string PublicUrl = "MCP_PUBLIC_URL";

                    // Optional server-side metadata / fetch-base override (auth-fixes L2a / Gap B).
                    // See <see cref="Args.AuthMetadataUrl"/> for semantics.
                    public const string AuthMetadataUrl = "MCP_AUTH_METADATA_URL";
                    public const string Bind = "MCP_BIND";
                }

                /// <summary>
                /// Default idle-timeout (seconds) for the streamableHttp transport's
                /// <c>HttpServerTransportOptions.IdleTimeout</c>. An idle MCP session is evicted
                /// from the server's in-memory session tracker after this much time without
                /// activity; the next request on an evicted session fails with
                /// <c>HTTP 404</c> / JSON-RPC <c>-32001 "Session not found"</c> and the client
                /// re-initializes (the 404 → reinit reconnect contract).
                /// <para>
                /// The idle timeout only reaps sessions that have <b>no</b> in-flight request and
                /// <b>no</b> open server→client SSE stream: the SDK protects any session whose
                /// <c>IsActive</c> flag is set (a long-running tool call such as a 10-minute
                /// <c>script-execute</c>, or a connected client holding its SSE GET open) from
                /// eviction regardless of this value. A short window is therefore safe for
                /// otherwise-live sessions and reaps only genuinely-disconnected (zombie)
                /// sessions, each of which would otherwise pin its grown <c>SseEventWriter</c>
                /// buffer (up to tens of MiB after a large screenshot / response) until disposed.
                /// We default to 10 minutes (600 seconds) to keep the in-memory footprint bounded;
                /// <see cref="DefaultMaxIdleSessionCount"/> provides the complementary hard ceiling.
                /// Override via the <see cref="Args.IdleTimeoutSeconds"/> CLI argument or
                /// <see cref="Env.IdleTimeoutSeconds"/> environment variable.
                /// </para>
                /// </summary>
                public const int DefaultIdleTimeoutSeconds = 600;

                /// <summary>
                /// Default hard ceiling for the streamableHttp transport's
                /// <c>HttpServerTransportOptions.MaxIdleSessionCount</c>. When the number of idle
                /// (non-<c>IsActive</c>) MCP sessions exceeds this value, the SDK prunes the
                /// least-recently-active idle sessions first — disposing them and returning their
                /// per-session <c>SseEventWriter</c> buffers to the array pool — even before
                /// <see cref="DefaultIdleTimeoutSeconds"/> elapses. This bounds worst-case
                /// retained per-session buffer memory under connection churn. The SDK's own
                /// default is 10,000; we lower it to give generous headroom over real concurrency
                /// while capping the footprint an order of magnitude below the SDK default.
                /// Active sessions (in-flight request or open SSE stream) are never pruned by this
                /// ceiling, so it cannot interrupt a long-running call. Override via the
                /// <see cref="Args.MaxIdleSessionCount"/> CLI argument or
                /// <see cref="Env.MaxIdleSessionCount"/> environment variable.
                /// </summary>
                public const int DefaultMaxIdleSessionCount = 1000;

                /// <summary>
                /// Default time (seconds) the server remembers the tool, prompt and resource lists of
                /// an engine plugin whose connection dropped. While the plugin reconnects (a Unity
                /// recompile, a server deploy, an auth refresh) a list request that would have reached
                /// it is answered from the remembered lists, and a request that needs the plugin waits
                /// for it (see <see cref="DefaultPluginReconnectWaitSeconds"/>). <c>0</c> disables it.
                /// Override via <see cref="Args.PluginReconnectGraceSeconds"/> or
                /// <see cref="Env.PluginReconnectGraceSeconds"/>.
                /// </summary>
                public const int DefaultPluginReconnectGraceSeconds = 300;

                /// <summary>
                /// Default longest time (seconds) a request that needs a reconnecting plugin waits for
                /// it before failing with a "the engine plugin is reconnecting, retry" error. Never
                /// longer than what is left of the reconnect grace. Override via
                /// <see cref="Args.PluginReconnectWaitSeconds"/> or <see cref="Env.PluginReconnectWaitSeconds"/>.
                /// </summary>
                public const int DefaultPluginReconnectWaitSeconds = 60;

                public const string DefaultBodyPath = "mcpServers";
                public const string DefaultServerName = "McpPlugin";
                public const string BodyPathDelimiter = "->";

                public static string[] BodyPathSegments(string bodyPath)
                {
                    return bodyPath.Split(BodyPathDelimiter);
                }

                public static JsonNode Config(
                    string executablePath,
                    string serverName = DefaultServerName,
                    string bodyPath = DefaultBodyPath,
                    int port = Hub.DefaultPort,
                    int timeoutMs = Hub.DefaultTimeoutMs)
                {
                    var pathSegments = BodyPathSegments(bodyPath);
                    var root = new JsonObject();
                    var current = root;

                    // Create nested structure following the path segments
                    foreach (var segment in pathSegments)
                    {
                        var child = new JsonObject();
                        current[segment] = child;
                        current = child;
                    }

                    // Place the server configuration at the final location
                    current[serverName] = new JsonObject
                    {
                        ["type"] = "stdio",
                        ["command"] = executablePath,
                        ["args"] = new JsonArray
                        {
                            $"{Args.Port}={port}",
                            $"{Args.PluginTimeout}={timeoutMs}",
                            $"{Args.ClientTransportMethod}={TransportMethod.stdio}"
                        }
                    };

                    return root;
                }

                public enum TransportMethod
                {
                    unknown,
                    stdio,
                    streamableHttp
                }

                public enum AuthOption
                {
                    unknown,
                    none,

                    /// <summary>
                    /// Legacy shared-token pairing mode name (mcp-authorize b5 removed its dedicated
                    /// strategy). RETAINED so an un-migrated <c>authorization=required</c> config does
                    /// not silently downgrade to anonymous: the server's <c>McpStrategyFactory</c>
                    /// aliases <c>required</c> onto the offline <see cref="token"/> strategy (mcp-authorize g6).
                    /// </summary>
                    required,

                    /// <summary>
                    /// OAuth 2.1 resource-server mode (mcp-authorize b2). The server validates
                    /// ES256 JWTs against the authorization server's JWKS and opaque tokens via
                    /// introspection; it never mints tokens. Selected via <c>--auth oauth</c> /
                    /// <c>MCP_AUTH=oauth</c>.
                    /// </summary>
                    oauth,

                    /// <summary>
                    /// Offline shared-secret mode (mcp-authorize g6). A loopback single-project server
                    /// gates BOTH the SignalR plugin connection and the streamableHttp MCP endpoint on a
                    /// single static bearer secret (<c>--token</c> / <c>MCP_PLUGIN_TOKEN</c>), validated
                    /// with a constant-time compare. No authorization server / egress required — the
                    /// offline counterpart of <see cref="oauth"/>. Selected via <c>--auth token</c> /
                    /// <c>MCP_AUTH=token</c>.
                    /// </summary>
                    token
                }

                /// <summary>
                /// HTTP request headers recognised by the MCP plugin server beyond
                /// the stock <c>Authorization</c> header.
                /// </summary>
                public static class Headers
                {
                    /// <summary>
                    /// Marks the caller as a trusted in-process client (e.g. our own
                    /// CLI / desktop app). When the request carries this header set
                    /// to <c>"1"</c>, the MCP list endpoints (<c>tools/list</c>,
                    /// <c>prompts/list</c>, <c>resources/list</c>,
                    /// <c>resources/templates/list</c>) return the FULL catalog —
                    /// including primitives whose <c>Enabled</c> flag is <c>false</c>
                    /// — and disabled entries are tagged with
                    /// <c>_meta.enabled = false</c> so the trusted client can tell
                    /// them apart. Any client that does NOT send this header keeps
                    /// the pre-existing filtering: disabled entries are filtered
                    /// out, so <c>_meta.enabled</c> never reaches it.
                    /// <c>_meta</c> itself is NOT trusted-client-only: a
                    /// <c>tools/list</c> entry may also carry the skill keys, but those
                    /// have their OWN opt-in header (<see cref="SkillMetaClient"/>) and
                    /// this one neither grants nor implies them. Neither header implies
                    /// the other — see <see cref="SkillMetaClient"/> for why the two
                    /// axes are deliberately separate.
                    ///
                    /// <para><b>On the MCP streamable-HTTP transport this header is read from
                    /// <c>initialize</c> and only from <c>initialize</c></b> — the same session
                    /// semantics as <see cref="SkillMetaClient"/>, where the ruling and the
                    /// client-side rule ("send it on every request") are written out in full.
                    /// The direct-tool REST endpoints are plain HTTP requests and read it
                    /// per request as usual.</para>
                    ///
                    /// This is a UX gate, NOT a security boundary — the header is
                    /// trivially spoofable. Pair it with bearer-token auth when
                    /// "disabled-tool exposure" is sensitive.
                    /// </summary>
                    public const string TrustedInternalClient = "X-McpPlugin-Internal-Client";

                    /// <summary>Value the trusted-client header must carry to opt in.</summary>
                    public const string TrustedInternalClientOptInValue = "1";

                    /// <summary>
                    /// Marks the caller as a skill-metadata consumer. When the request
                    /// carries this header set to <c>"1"</c>, each <c>tools/list</c>
                    /// entry additionally carries <c>_meta.skillDescription</c> /
                    /// <c>_meta.skillBody</c> for every tool that declares them (see
                    /// <c>ExtensionsListMeta.BuildToolMeta</c>). A caller that does NOT
                    /// send it receives neither key, i.e. exactly the <c>_meta</c> shape
                    /// the server produced before those keys existed.
                    ///
                    /// <para><b>Opt-in because the payload is large, not because it is
                    /// secret.</b> The skill blurb and body are re-sent in full on EVERY
                    /// <c>tools/list</c>; at the measured 216-tool engine catalog that is
                    /// roughly 205,000 characters (~200 KB) per listing, per session.
                    /// Clients that never read the keys should not pay for them.</para>
                    ///
                    /// <para><b>A separate axis from <see cref="TrustedInternalClient"/>
                    /// on purpose.</b> That header ALSO unlocks the disabled-tool catalog,
                    /// so reusing it here would start shipping <c>Enabled = false</c>
                    /// tools to every skill-metadata consumer. The two flags are
                    /// independent: sending one never sets the other.</para>
                    ///
                    /// <para><b>ON THE MCP STREAMABLE-HTTP TRANSPORT THIS HEADER IS READ FROM
                    /// <c>initialize</c> AND ONLY FROM <c>initialize</c>.</b> The opt-in is a
                    /// property of the SESSION: whatever the <c>initialize</c> request said
                    /// governs every <c>tools/list</c> on that session, and the header on a
                    /// later request is ignored — it neither turns the metadata on nor turns
                    /// it off. Two consequences a client author must plan for:
                    /// <list type="bullet">
                    ///   <item><description>Sending it on <c>tools/list</c> but not on
                    ///   <c>initialize</c> yields NO skill metadata, silently. The tools are
                    ///   all still there; only the <c>_meta</c> keys are missing.</description></item>
                    ///   <item><description>A reconnect is a NEW session and re-decides from
                    ///   scratch, so a client that drops the header on a re-<c>initialize</c>
                    ///   loses its skill metadata mid-life.</description></item>
                    /// </list>
                    /// The safe rule is the simple one: send it on EVERY request, including
                    /// <c>initialize</c> and every reconnect. The rationale and the rejected
                    /// per-request alternative are recorded on
                    /// <c>McpSessionTokenContext.IsSkillMetaClient</c>; the behaviour is pinned
                    /// over a real transport by <c>SkillMetaSessionSemanticsOverHttpTests</c>.
                    /// (<see cref="TrustedInternalClient"/> has the identical session
                    /// semantics.)</para>
                    ///
                    /// <para>This is a payload gate, NOT a security boundary — the header
                    /// is trivially spoofable, exactly like
                    /// <see cref="TrustedInternalClient"/>. Keep skill text to content
                    /// that is safe to publish to any connected MCP client.</para>
                    /// </summary>
                    public const string SkillMetaClient = "X-McpPlugin-Skill-Meta";

                    /// <summary>Value the skill-metadata header must carry to opt in.</summary>
                    public const string SkillMetaClientOptInValue = "1";

                    /// <summary>
                    /// Per-installation MCP instance identity (design 07 §2.3, D10.2). The value is
                    /// <c>HMAC-SHA256(key = installId, msg = accountSub)</c> truncated to 128 bits and
                    /// hex-encoded — i.e. exactly 32 lower-case hex characters. It is stable per
                    /// <c>(installation, account)</c> and unlinkable across accounts, because the server
                    /// never sees <c>installId</c>.
                    ///
                    /// <para><b>No <c>X-</c> prefix, per RFC 6648.</b> The name must match the client's
                    /// byte-for-byte; see <c>InstanceIdentityHeader</c> for the validation contract.</para>
                    ///
                    /// <para><b>This is a routing key, never an authenticator.</b> It is only ever used
                    /// WITHIN the <c>accountSub</c> scope the bearer credential already established, so a
                    /// spoofed value can evict only the spoofer's own sessions. Absent is a supported
                    /// state: a client that never sends it keeps the pre-existing behaviour exactly.</para>
                    /// </summary>
                    public const string InstanceId = "AI-Game-Dev-Instance-Id";

                    /// <summary>
                    /// Response header the server sets to <see cref="SessionReplacedValue"/> on a request whose
                    /// <c>Mcp-Session-Id</c> a newer <c>initialize</c> with the same <see cref="InstanceId"/>
                    /// replaced; see <c>IMcpSessionReaper.WasReplaced</c> in McpPlugin.Server.
                    /// </summary>
                    public const string SessionReplaced = "AI-Game-Dev-Session-Replaced";

                    /// <summary>The value of <see cref="SessionReplaced"/>.</summary>
                    public const string SessionReplacedValue = "1";
                }
            }
        }
    }
}
