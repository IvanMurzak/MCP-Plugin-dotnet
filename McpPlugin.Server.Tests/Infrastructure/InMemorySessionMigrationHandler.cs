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
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using ModelContextProtocol.AspNetCore;
using ModelContextProtocol.Protocol;

namespace com.IvanMurzak.McpPlugin.Server.Tests.Infrastructure
{
    /// <summary>Keeps every initialized session's params in memory and rehydrates any id it saw.</summary>
    internal sealed class InMemorySessionMigrationHandler : ISessionMigrationHandler
    {
        readonly ConcurrentDictionary<string, InitializeRequestParams> _records =
            new ConcurrentDictionary<string, InitializeRequestParams>(StringComparer.Ordinal);
        int _rehydrations;

        public int Rehydrations => _rehydrations;

        public ValueTask OnSessionInitializedAsync(HttpContext context, string sessionId,
            InitializeRequestParams initializeParams, CancellationToken cancellationToken)
        {
            _records[sessionId] = initializeParams;
            return default;
        }

        public ValueTask<InitializeRequestParams?> AllowSessionMigrationAsync(HttpContext context, string sessionId,
            CancellationToken cancellationToken)
        {
            if (!_records.TryGetValue(sessionId, out var initializeParams))
                return new ValueTask<InitializeRequestParams?>((InitializeRequestParams?)null);
            Interlocked.Increment(ref _rehydrations);
            return new ValueTask<InitializeRequestParams?>(initializeParams);
        }
    }
}
