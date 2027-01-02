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
using System.Reflection;
using System.Threading.Tasks;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace com.IvanMurzak.McpPlugin.Server
{
    /// <summary>What a connection may do with the hub.</summary>
    internal enum HubAccess
    {
        /// <summary>Everything.</summary>
        Full,

        /// <summary>
        /// The connection belongs to no account: only the methods marked <see cref="AllowWithoutAccountAttribute"/>
        /// run. It is not closed, because clients answer a denial by refreshing their credential and reconnecting
        /// at once, a loop when the new one is refused as well, and because a signed-out plugin waits here for
        /// its user to sign in.
        /// </summary>
        WithoutAccount,

        /// <summary>Nothing: the connection is refused and is being closed.</summary>
        Rejected
    }

    /// <summary>A hub method that changes nothing and answers with public or empty data for a connection without an account.</summary>
    [AttributeUsage(AttributeTargets.Method)]
    internal sealed class AllowWithoutAccountAttribute : Attribute { }

    /// <summary>
    /// The <see cref="HubAccess"/> decided when a connection was opened, kept in
    /// <see cref="HubCallerContext.Items"/> because SignalR creates a hub instance per call.
    /// </summary>
    internal static class HubConnectionGate
    {
        static readonly object AccessKey = new();

        public static HubAccess GetAccess(HubCallerContext? context)
            => context?.Items != null && context.Items.TryGetValue(AccessKey, out var access) && access is HubAccess value
                ? value
                : HubAccess.Full;

        public static void SetAccess(HubCallerContext? context, HubAccess access)
        {
            var items = context?.Items;
            if (items != null)
                items[AccessKey] = access;
        }
    }

    /// <summary>
    /// Runs no hub method the connection has no access to. Nothing says that
    /// <c>Context.Abort()</c> alone drops a call the client sent together with the handshake.
    /// </summary>
    internal sealed class HubConnectionGateFilter : IHubFilter
    {
        public ValueTask<object?> InvokeMethodAsync(HubInvocationContext invocationContext, Func<HubInvocationContext, ValueTask<object?>> next)
        {
            var access = HubConnectionGate.GetAccess(invocationContext.Context);
            if (access == HubAccess.Full
                || (access == HubAccess.WithoutAccount && invocationContext.HubMethod.IsDefined(typeof(AllowWithoutAccountAttribute))))
                return next(invocationContext);

            // An empty answer, not an exception: SignalR logs every exception as an error, which would let any
            // stranger fill the log, and a plugin sends a tool result whose delivery failed again and again.
            invocationContext.ServiceProvider.GetService<ILogger<HubConnectionGateFilter>>()?.LogDebug(
                "Hub method {method} not run: connection {connectionId} is not authorized.",
                invocationContext.HubMethodName, invocationContext.Context.ConnectionId);
            return new ValueTask<object?>((object?)null);
        }
    }
}
