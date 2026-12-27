/*
┌────────────────────────────────────────────────────────────────────────┐
│  Author: Ivan Murzak (https://github.com/IvanMurzak)                   │
│  Repository: GitHub (https://github.com/IvanMurzak/MCP-Plugin-dotnet)  │
│  Copyright (c) 2025 Ivan Murzak                                        │
│  Licensed under the Apache License, Version 2.0.                       │
│  See the LICENSE file in the project root for more information.        │
└────────────────────────────────────────────────────────────────────────┘
*/

#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using com.IvanMurzak.McpPlugin.Common;
using com.IvanMurzak.McpPlugin.Common.Model;
using com.IvanMurzak.McpPlugin.Server.Auth;
using com.IvanMurzak.McpPlugin.Server.Strategy;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Protocol;

namespace com.IvanMurzak.McpPlugin.Server.Tools
{
    /// <summary>
    /// The server-native MCP tools of the account+instance pairing plane (mcp-authorize b4, design 04
    /// "Built-in selection tools"): <c>list_engine_instances</c>, <c>select_engine_instance</c>,
    /// <c>enroll_engine_plugin</c>. These are served by the RS itself (NOT proxied to a plugin) and are
    /// merged into <c>tools/list</c> alongside the paired plugin's tools by <see cref="ToolRouter"/>.
    /// Registered only in <c>oauth</c> mode (there is no account/instance concept in none/required).
    /// </summary>
    public sealed class ServerNativeTools
    {
        public const string ListInstances = "list_engine_instances";
        public const string SelectInstance = "select_engine_instance";
        public const string EnrollPlugin = "enroll_engine_plugin";

        static readonly IReadOnlyList<Tool> _descriptors = BuildDescriptors();

        readonly AccountInstances _instances;
        readonly ISessionSelectionStore _selections;
        readonly IEnrollmentClient _enrollment;
        readonly ILogger? _logger;

        public ServerNativeTools(AccountInstances instances, ISessionSelectionStore selections, IEnrollmentClient enrollment, ILogger<ServerNativeTools>? logger = null)
        {
            _instances = instances ?? throw new ArgumentNullException(nameof(instances));
            _selections = selections ?? throw new ArgumentNullException(nameof(selections));
            _enrollment = enrollment ?? throw new ArgumentNullException(nameof(enrollment));
            _logger = logger;
        }

        /// <summary>The MCP tool descriptors merged into <c>tools/list</c> (design 04).</summary>
        public IReadOnlyList<Tool> Descriptors => _descriptors;

        /// <summary>True when <paramref name="name"/> is one of the server-native tool names.</summary>
        public static bool IsServerNativeTool(string? name)
            => _descriptors.Any(tool => string.Equals(tool.Name, name, StringComparison.Ordinal));

        /// <summary>Dispatches a server-native tool call. The caller guarantees <see cref="IsServerNativeTool"/>.</summary>
        public Task<ResponseCallTool> HandleAsync(string name, IReadOnlyDictionary<string, JsonElement> arguments, SelectionToolContext context, CancellationToken cancellationToken = default)
        {
            arguments ??= new Dictionary<string, JsonElement>();
            switch (name)
            {
                case ListInstances:
                    return Task.FromResult(HandleList(context));
                case SelectInstance:
                    return Task.FromResult(HandleSelect(arguments, context));
                case EnrollPlugin:
                    return HandleEnrollAsync(arguments, context, cancellationToken);
                default:
                    return Task.FromResult(ResponseCallTool.Error($"'{name}' is not a server-native tool.", ResponseErrorKind.NotFound));
            }
        }

        // ─────────────────────────────── list_engine_instances ───────────────────────────────
        // Routing observability (auth-fixes T6, closes B6/B7): each instance line carries its routing
        // pin (8-hex) and project basename, and the response ends with a "session pin → matched" line
        // plus an actionable hint when the session's pin resolves to nothing. All reads are account-
        // scoped (never cross-sub); only the project BASENAME is ever emitted, never a full path.
        ResponseCallTool HandleList(SelectionToolContext context)
        {
            var instances = VisibleInstances(context);
            if (instances.Count == 0)
            {
                return ResponseCallTool.Success(
                    NoInstances(context) + "\n" +
                    SessionPinDiagnostic(context.ProjectPin, matched: null, selected: null));
            }

            var selected = ActiveSelection(instances, context);
            var lines = instances
                .OrderByDescending(i => i.LastActiveAt)
                .Select(i =>
                {
                    var mark = string.Equals(i.InstanceId, selected, StringComparison.Ordinal) ? " (selected)" : string.Empty;
                    // Only the project BASENAME is ever emitted (06 threat table — never a full path),
                    // plus the 8-hex routing pin so «why do I see these tools» is diagnosable (B7).
                    return $"- {i.InstanceId}: {i.Engine}:{Basename(i.ProjectName)} on {i.MachineName}; " +
                           $"pin {PinOf(i)}; " +
                           $"connected {i.ConnectedAt:u}, last active {i.LastActiveAt:u}{mark}";
                });

            var matched = string.IsNullOrEmpty(context.ProjectPin)
                ? null
                : instances.Where(i => i.MatchesPin(context.ProjectPin)).ToList();

            return ResponseCallTool.Success(
                "Connected engine instances for your account:\n" + string.Join("\n", lines) + "\n" +
                SessionPinDiagnostic(context.ProjectPin, matched, selected));
        }

        /// <summary>
        /// The id of the session's selected instance when routing really uses it, else null: a selection that is no longer
        /// connected, or is outside the session's pin, is ignored by <see cref="AccountInstances.ResolveAmong"/>.
        /// </summary>
        string? ActiveSelection(IReadOnlyList<PluginInstance> instances, SelectionToolContext context)
        {
            var selected = _selections.Get(context.SessionId);
            var routed = AccountInstances.ResolveAmong(instances, context.ProjectPin, selected).Instance?.InstanceId;
            return string.Equals(routed, selected, StringComparison.Ordinal) ? selected : null;
        }

        /// <summary>
        /// The no-instances text. A project key sees only its own project (the account may have others) and cannot enroll
        /// (contract §4), so it is told to open that project.
        /// </summary>
        static string NoInstances(SelectionToolContext context)
            => string.IsNullOrEmpty(context.BoundProjectPin)
                ? "No engine instances are connected for your account. " + AgentActionableErrors.AccountEmptyNextStep
                : AgentActionableErrors.PinnedNoEditor(otherProjectConnected: false);

        /// <summary>
        /// The T6 "session pin → matched" diagnostic line (+ an actionable hint on no-match). Explains,
        /// in one tool call, WHY a session sees the engine tools it does — the core of B6/B7.
        /// </summary>
        static string SessionPinDiagnostic(string? sessionPin, IReadOnlyList<PluginInstance>? matched, string? selected)
        {
            if (string.IsNullOrEmpty(sessionPin))
                return "session pin: none (this session is not pinned to a project; routing uses " +
                       (selected == null ? "the single/most-recently-active instance)." : $"the selected instance {selected}).");

            if (matched == null)
                return $"session pin: {sessionPin} → matched: none."; // no instances at all: NoInstances already says what to do

            if (matched.Count == 0)
                return $"session pin: {sessionPin} → matched: none. No connected editor matches this session's project pin — open that project's editor. This session cannot use the other instances listed above.";

            var ids = string.Join(", ", matched.Select(i => i.InstanceId));
            return $"session pin: {sessionPin} → matched: {ids}";
        }

        /// <summary>The instance's 8-hex routing pin (the leading chars of its v2 project-path hash), or a marker when absent.</summary>
        static string PinOf(PluginInstance instance)
        {
            var hash = instance.ProjectPathHash;
            if (string.IsNullOrEmpty(hash))
                return "(none)";
            return (hash.Length >= 8 ? hash.Substring(0, 8) : hash).ToLowerInvariant();
        }

        /// <summary>
        /// The basename of a project identifier — never a full path (06 threat table). ProjectName is
        /// normally already a bare name, but a plugin could self-report a path; this strips any
        /// directory prefix defensively so diagnostics never leak a filesystem layout.
        /// </summary>
        static string Basename(string? projectName)
        {
            if (string.IsNullOrEmpty(projectName))
                return "(unknown)";
            var trimmed = projectName!.TrimEnd('/', '\\');
            var cut = trimmed.LastIndexOfAny(new[] { '/', '\\' });
            var name = cut >= 0 ? trimmed.Substring(cut + 1) : trimmed;
            return string.IsNullOrEmpty(name) ? "(unknown)" : name;
        }

        // ─────────────────────────────── select_engine_instance ──────────────────────────────
        ResponseCallTool HandleSelect(IReadOnlyDictionary<string, JsonElement> arguments, SelectionToolContext context)
        {
            if (string.IsNullOrEmpty(context.SessionId))
                return ResponseCallTool.Error("Cannot set a selection without an active MCP session.", ResponseErrorKind.BadRequest);

            var instances = VisibleInstances(context);
            if (instances.Count == 0)
                return ResponseCallTool.Error(NoInstances(context), ResponseErrorKind.Unavailable);

            var instanceId = GetStringArg(arguments, "instance_id");
            var projectName = GetStringArg(arguments, "project_name");

            PluginInstance? target;
            if (!string.IsNullOrEmpty(instanceId))
            {
                target = instances.FirstOrDefault(i => string.Equals(i.InstanceId, instanceId, StringComparison.Ordinal));
                if (target == null)
                    return ResponseCallTool.Error($"No connected instance has id '{instanceId}'. Use list_engine_instances to see valid ids.", ResponseErrorKind.NotFound);
            }
            else if (!string.IsNullOrEmpty(projectName))
            {
                var matches = instances.Where(i => string.Equals(i.ProjectName, projectName, StringComparison.OrdinalIgnoreCase)).ToList();
                if (matches.Count == 0)
                    return ResponseCallTool.Error($"No connected instance is for project '{projectName}'. Use list_engine_instances to see connected projects.", ResponseErrorKind.NotFound);
                if (matches.Count > 1)
                    return ResponseCallTool.Error($"Multiple instances match project '{projectName}'; pass instance_id instead (see list_engine_instances).", ResponseErrorKind.Conflict);
                target = matches[0];
            }
            else
            {
                return ResponseCallTool.Error("Provide 'instance_id' (preferred) or a unique 'project_name'.", ResponseErrorKind.BadRequest);
            }

            // A sticky selection may narrow a pin but NEVER override it to a different project (design 04 step 2).
            if (!string.IsNullOrEmpty(context.ProjectPin) && !target.MatchesPin(context.ProjectPin))
                return ResponseCallTool.Error("This session is pinned to a project; you can only select an instance of the pinned project.", ResponseErrorKind.Conflict);

            _selections.Set(context.SessionId!, target.InstanceId);
            // Take effect within this request too (routing reads the ambient AsyncLocal).
            McpSessionTokenContext.CurrentSelectedInstanceId = target.InstanceId;

            return ResponseCallTool.Success($"Selected {target.Engine}:{target.ProjectName} ({target.InstanceId}) for this session.");
        }

        /// <summary>
        /// The account's instances this credential may see: all of them for an account-wide credential, only the
        /// bound project's for a project key (contract §5) — so a key never lists or selects a sibling project.
        /// </summary>
        IReadOnlyList<PluginInstance> VisibleInstances(SelectionToolContext context)
        {
            var instances = _instances.GetInstances(context.AccountId);
            return string.IsNullOrEmpty(context.BoundProjectPin)
                ? instances
                : instances.Where(i => i.MatchesPin(context.BoundProjectPin)).ToList();
        }

        // ─────────────────────────────── enroll_engine_plugin ────────────────────────────────
        async Task<ResponseCallTool> HandleEnrollAsync(IReadOnlyDictionary<string, JsonElement> arguments, SelectionToolContext context, CancellationToken cancellationToken)
        {
            // Enrollment mints a PLUGIN-plane credential; a project key is agent-plane only (contract §4).
            if (!string.IsNullOrEmpty(context.BoundProjectPin))
                return ResponseCallTool.Error("A project key cannot enroll engine plugins. Sign in on this machine instead.", ResponseErrorKind.BadRequest);

            if (!EngineId.TryNormalize(GetStringArg(arguments, "engine"), out var engine))
                return ResponseCallTool.Error($"Argument 'engine' is required and must be {EngineId.FormatDescription}.", ResponseErrorKind.BadRequest);

            if (string.IsNullOrEmpty(context.Bearer))
                return ResponseCallTool.Error("No session credential is available to enroll with. Sign in first.", ResponseErrorKind.BadRequest);

            var result = await _enrollment.CreateAsync(engine, context.Bearer!, cancellationToken);
            if (!result.Success || string.IsNullOrEmpty(result.EnrollCode))
                return ResponseCallTool.Error(result.Error ?? "Enrollment failed.",
                    result.ErrorKind == ResponseErrorKind.None ? ResponseErrorKind.Internal : result.ErrorKind);

            return ResponseCallTool.Success(EnrollInstructions(result.EnrollCode!, result.InstallHint));
        }

        /// <summary>Placeholder an authorization-server install hint may contain for the enrollment code.</summary>
        public const string EnrollCodePlaceholder = "{code}";

        /// <summary>
        /// The agent-facing install instructions for a minted <paramref name="enrollCode"/>. Engine-specific
        /// wording comes ONLY from the authorization server's <paramref name="installHint"/> (this library has no
        /// engine knowledge): <see cref="EnrollCodePlaceholder"/> in the hint is replaced by the code, otherwise the
        /// code is appended. Without a hint a generic, engine-neutral message is returned.
        /// </summary>
        public static string EnrollInstructions(string enrollCode, string? installHint)
        {
            if (string.IsNullOrWhiteSpace(installHint))
                return $"Enrollment code: {enrollCode}. Give it to your engine plugin's installer " +
                       $"(for example the AI Game Developer App or the engine's CLI `install-plugin --enroll {enrollCode}`).";

            var hint = installHint!.Trim();
            return hint.Contains(EnrollCodePlaceholder)
                ? hint.Replace(EnrollCodePlaceholder, enrollCode)
                : $"{hint}\n\nEnrollment code: {enrollCode}";
        }

        static string? GetStringArg(IReadOnlyDictionary<string, JsonElement> arguments, string key)
        {
            if (arguments != null && arguments.TryGetValue(key, out var el) && el.ValueKind == JsonValueKind.String)
            {
                var value = el.GetString();
                return string.IsNullOrWhiteSpace(value) ? null : value;
            }
            return null;
        }

        static IReadOnlyList<Tool> BuildDescriptors()
        {
            return new List<Tool>
            {
                Descriptor(ListInstances, "List engine instances",
                    "List the live game-engine instances connected for your account (engine, project, machine, connected/last-active), and which one this session has selected.",
                    "{\"type\":\"object\",\"properties\":{},\"additionalProperties\":false}",
                    readOnly: true, destructive: false, idempotent: true, openWorld: false),
                // Replaces only this session's routing selection (reversible; re-selecting is a no-op).
                Descriptor(SelectInstance, "Select engine instance",
                    "Set the sticky engine instance for this MCP session. Provide instance_id (preferred) or a unique project_name. May narrow a project pin but never overrides it to another project.",
                    "{\"type\":\"object\",\"properties\":{\"instance_id\":{\"type\":\"string\",\"description\":\"The instance id from list_engine_instances.\"},\"project_name\":{\"type\":\"string\",\"description\":\"A unique project name (alternative to instance_id).\"}},\"additionalProperties\":false}",
                    readOnly: false, destructive: false, idempotent: true, openWorld: false),
                // Mints a new one-time code at the authorization server on every call (not idempotent);
                // it creates, never deletes or overwrites, so it is not destructive.
                Descriptor(EnrollPlugin, "Enroll engine plugin",
                    "Start connecting a new game engine to your account. Returns a one-time enrollment code with instructions for installing the engine plugin.",
                    "{\"type\":\"object\",\"properties\":{\"engine\":{\"type\":\"string\",\"description\":\"Identifier of the engine plugin to enroll, as the plugin's host documents it.\"}},\"required\":[\"engine\"],\"additionalProperties\":false}",
                    readOnly: false, destructive: false, idempotent: false, openWorld: true)
            };
        }

        /// <summary>
        /// A descriptor with its title in both the top-level <c>title</c> and <c>annotations.title</c>, and every
        /// hint explicit: tool directories (e.g. the Claude Connectors Directory) reject a tool without them.
        /// </summary>
        static Tool Descriptor(string name, string title, string description, string inputSchemaJson, bool readOnly, bool destructive, bool idempotent, bool openWorld)
            => new Tool
            {
                Name = name,
                Title = title,
                Description = description,
                InputSchema = Schema(inputSchemaJson),
                Annotations = new ToolAnnotations
                {
                    Title = title,
                    ReadOnlyHint = readOnly,
                    DestructiveHint = destructive,
                    IdempotentHint = idempotent,
                    OpenWorldHint = openWorld
                }
            };

        static JsonElement Schema(string json) => JsonSerializer.Deserialize<JsonElement>(json);
    }
}
