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
using System.Threading.Tasks;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging;

namespace com.IvanMurzak.McpPlugin.Server
{
    /// <summary>
    /// What a hub decided about a connection when it connected, kept in <see cref="HubCallerContext.Items"/>
    /// because SignalR creates a hub instance per call.
    /// </summary>
    internal static class HubConnectionGate
    {
        static readonly object RejectedKey = new();
        static readonly object ReadOnlyKey = new();

        /// <summary>The connection is refused and is being closed.</summary>
        public static void Reject(HubCallerContext? context) => Set(context, RejectedKey);
        public static bool IsRejected(HubCallerContext? context) => Has(context, RejectedKey);

        /// <summary>
        /// The connection stays open without an account: only the methods that answer with nothing but public
        /// or empty data run (<see cref="MayInvoke"/>), so that it can wait for its user to sign in.
        /// </summary>
        public static void RestrictToReading(HubCallerContext? context) => Set(context, ReadOnlyKey);
        public static bool IsReadOnly(HubCallerContext? context) => Has(context, ReadOnlyKey);

        public static bool MayInvoke(HubCallerContext? context, string method)
            => !IsRejected(context) && (!IsReadOnly(context)
                || method == nameof(McpServerHub.PerformVersionHandshake)
                || method == nameof(McpServerHub.GetMcpClientData)
                || method == nameof(McpServerHub.GetMcpServerData));

        static void Set(HubCallerContext? context, object key)
        {
            var items = context?.Items;
            if (items != null)
                items[key] = true;
        }

        static bool Has(HubCallerContext? context, object key) => context?.Items?.ContainsKey(key) ?? false;
    }

    /// <summary>
    /// Runs no hub method the connection is not admitted to. <c>Context.Abort()</c> alone does not
    /// guarantee that: a call the client sent together with the handshake is already buffered.
    /// </summary>
    internal sealed class HubConnectionGateFilter : IHubFilter
    {
        public ValueTask<object?> InvokeMethodAsync(HubInvocationContext invocationContext, Func<HubInvocationContext, ValueTask<object?>> next)
        {
            if (HubConnectionGate.MayInvoke(invocationContext.Context, invocationContext.HubMethodName))
                return next(invocationContext);

            // An empty answer, not an exception: SignalR logs every exception as an error, which would let any
            // stranger fill the log.
            (invocationContext.ServiceProvider.GetService(typeof(ILogger<HubConnectionGateFilter>)) as ILogger)?.LogDebug(
                "Hub method {method} not run: connection {connectionId} is not authorized.",
                invocationContext.HubMethodName, invocationContext.Context.ConnectionId);
            return new ValueTask<object?>((object?)null);
        }
    }
}
