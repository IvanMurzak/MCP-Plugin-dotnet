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
namespace com.IvanMurzak.McpPlugin.Server.Strategy
{
    /// <summary>
    /// A strategy that can refuse a plugin by its credential. Asked before
    /// <see cref="IMcpConnectionStrategy.OnPluginConnected"/>, so that the hub closes the connection itself:
    /// the strategy's <c>disconnectClient</c> callback only asks a client to leave, and it also serves the
    /// replacement of an older connection by a newer one.
    /// </summary>
    internal interface IPluginCredentialGate
    {
        /// <summary>Why a plugin presenting <paramref name="token"/> is refused, in words the plugin may see; null admits it.</summary>
        string? GetPluginRejection(string? token);
    }
}
