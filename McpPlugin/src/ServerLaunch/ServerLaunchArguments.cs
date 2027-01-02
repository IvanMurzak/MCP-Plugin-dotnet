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
using com.IvanMurzak.McpPlugin.Common;
using static com.IvanMurzak.McpPlugin.Common.Consts.MCP.Server;

namespace com.IvanMurzak.McpPlugin.ServerLaunch
{
    /// <summary>
    /// Builds the launch-argument list an engine plugin passes to the shared MCP server executable
    /// (mcp-authorize g6 consolidation). One canonical builder replaces the per-engine
    /// <c>BuildArguments</c> duplicates: Unity and Godot (C#) call it directly; Unreal's C++ editor
    /// delegates to its .NET sidecar, which calls it too. Emitting the argument shape here — rather than
    /// re-deriving it in three engines — guarantees every engine wires <c>auth</c>, <c>token</c>, and the
    /// OAuth resource-server args identically.
    /// <para>
    /// The emitted shape (in order): <c>port</c>, <c>plugin-timeout</c>, <c>client-transport</c>,
    /// <c>auth=&lt;mode&gt;</c> (the target-state key), then per mode:
    /// </para>
    /// <list type="bullet">
    ///   <item><see cref="Consts.MCP.Server.AuthOption.none"/> — no credential args.</item>
    ///   <item><see cref="Consts.MCP.Server.AuthOption.token"/> — <c>token=&lt;secret&gt;</c> (required).</item>
    ///   <item><see cref="Consts.MCP.Server.AuthOption.oauth"/> — <c>auth-issuer</c> + <c>public-url</c> (both required).</item>
    /// </list>
    /// </summary>
    public static class ServerLaunchArguments
    {
        /// <summary>
        /// Builds the ordered launch arguments (each a <c>key=value</c> token) for the given server
        /// configuration. In token mode they include the key, which every user of the machine can read from the
        /// command line: new callers use <see cref="BuildCommand"/>.
        /// Throws <see cref="ArgumentException"/> when a mode's required credential is missing (token mode without a secret; oauth mode without both issuer and public URL) — the
        /// same fail-closed contract the server's strategy <c>Validate</c> enforces at boot.
        /// </summary>
        /// <param name="port">The MCP server port.</param>
        /// <param name="pluginTimeoutMs">Plugin connection timeout, milliseconds.</param>
        /// <param name="clientTransport">stdio or streamableHttp.</param>
        /// <param name="authOption">The auth mode (target state: none / token / oauth).</param>
        /// <param name="token">The shared secret; required in <see cref="Consts.MCP.Server.AuthOption.token"/> mode, ignored otherwise.</param>
        /// <param name="authIssuer">The authorization-server URL; required in <see cref="Consts.MCP.Server.AuthOption.oauth"/> mode.</param>
        /// <param name="publicUrl">This server's canonical public URL; required in <see cref="Consts.MCP.Server.AuthOption.oauth"/> mode.</param>
        public static IReadOnlyList<string> Build(
            int port,
            int pluginTimeoutMs,
            Consts.MCP.Server.TransportMethod clientTransport,
            Consts.MCP.Server.AuthOption authOption,
            string? token = null,
            string? authIssuer = null,
            string? publicUrl = null)
        {
            var args = BuildWithoutToken(port, pluginTimeoutMs, clientTransport, authOption, token, authIssuer, publicUrl);
            if (authOption == Consts.MCP.Server.AuthOption.token)
                args.Add($"{Args.Token}={token}");
            return args;
        }

        /// <summary>
        /// Builds the launch of the server with the key outside the command line: the same arguments as
        /// <see cref="Build"/> except <c>token</c>, which goes to <see cref="ServerLaunchCommand.Environment"/>
        /// (<see cref="Env.Token"/>, read by every server that has <c>auth=token</c>). Validates like <see cref="Build"/>.
        /// </summary>
        /// <param name="port">The MCP server port.</param>
        /// <param name="pluginTimeoutMs">Plugin connection timeout, milliseconds.</param>
        /// <param name="clientTransport">stdio or streamableHttp.</param>
        /// <param name="authOption">The auth mode (none / token / oauth).</param>
        /// <param name="token">The shared secret; required in <see cref="Consts.MCP.Server.AuthOption.token"/> mode, ignored otherwise.</param>
        /// <param name="authIssuer">The authorization-server URL; required in <see cref="Consts.MCP.Server.AuthOption.oauth"/> mode.</param>
        /// <param name="publicUrl">This server's canonical public URL; required in <see cref="Consts.MCP.Server.AuthOption.oauth"/> mode.</param>
        /// <param name="ownerProcessId">
        /// The process the server must not outlive, normally the editor: the server stops when it ends. Null
        /// leaves the server running. Servers that do not know the argument ignore it.
        /// </param>
        public static ServerLaunchCommand BuildCommand(
            int port,
            int pluginTimeoutMs,
            Consts.MCP.Server.TransportMethod clientTransport,
            Consts.MCP.Server.AuthOption authOption,
            string? token = null,
            string? authIssuer = null,
            string? publicUrl = null,
            int? ownerProcessId = null)
        {
            if (ownerProcessId <= 0)
                throw new ArgumentOutOfRangeException(nameof(ownerProcessId), ownerProcessId, "A process id is a positive number.");

            var args = BuildWithoutToken(port, pluginTimeoutMs, clientTransport, authOption, token, authIssuer, publicUrl);
            if (ownerProcessId.HasValue)
                args.Add($"{Args.OwnerPid}={ownerProcessId}");

            var environment = new Dictionary<string, string>();
            if (authOption == Consts.MCP.Server.AuthOption.token)
                environment[Env.Token] = token!;
            return new ServerLaunchCommand(args, environment);
        }

        /// <summary>The arguments of every mode, validated; <c>token</c> itself is left to the caller.</summary>
        static List<string> BuildWithoutToken(
            int port,
            int pluginTimeoutMs,
            Consts.MCP.Server.TransportMethod clientTransport,
            Consts.MCP.Server.AuthOption authOption,
            string? token,
            string? authIssuer,
            string? publicUrl)
        {
            var args = new List<string>
            {
                $"{Args.Port}={port}",
                $"{Args.PluginTimeout}={pluginTimeoutMs}",
                $"{Args.ClientTransportMethod}={clientTransport}",
                $"{Args.Auth}={authOption}"
            };

            switch (authOption)
            {
                case Consts.MCP.Server.AuthOption.none:
                    break;

                case Consts.MCP.Server.AuthOption.token:
                    if (string.IsNullOrWhiteSpace(token))
                        throw new ArgumentException($"auth={Consts.MCP.Server.AuthOption.token} requires a non-empty token.", nameof(token));
                    break;

                case Consts.MCP.Server.AuthOption.oauth:
                    if (string.IsNullOrWhiteSpace(authIssuer))
                        throw new ArgumentException($"auth={Consts.MCP.Server.AuthOption.oauth} requires a non-empty auth-issuer.", nameof(authIssuer));
                    if (string.IsNullOrWhiteSpace(publicUrl))
                        throw new ArgumentException($"auth={Consts.MCP.Server.AuthOption.oauth} requires a non-empty public-url.", nameof(publicUrl));
                    args.Add($"{Args.AuthIssuer}={authIssuer}");
                    args.Add($"{Args.PublicUrl}={publicUrl}");
                    break;

                default:
                    // `required` is the deprecated alias resolved server-side; a NEW caller emits the
                    // target-state `token` instead. `unknown` is never a launch target.
                    throw new ArgumentException(
                        $"Unsupported launch auth option: {authOption}. Use {Consts.MCP.Server.AuthOption.none}, {Consts.MCP.Server.AuthOption.token}, or {Consts.MCP.Server.AuthOption.oauth}.",
                        nameof(authOption));
            }

            return args;
        }

        /// <summary>
        /// Convenience wrapper over <see cref="Build"/> that space-joins the arguments into a single
        /// command-line string (for engines that pass a raw string rather than an argv array). Values
        /// are emitted verbatim; the server's <c>DataArguments</c> parser tokenizes on whitespace, so
        /// callers whose values could contain spaces should prefer the argv-array <see cref="Build"/>.
        /// </summary>
        public static string BuildCommandLine(
            int port,
            int pluginTimeoutMs,
            Consts.MCP.Server.TransportMethod clientTransport,
            Consts.MCP.Server.AuthOption authOption,
            string? token = null,
            string? authIssuer = null,
            string? publicUrl = null)
            => string.Join(" ", Build(port, pluginTimeoutMs, clientTransport, authOption, token, authIssuer, publicUrl));
    }
}
