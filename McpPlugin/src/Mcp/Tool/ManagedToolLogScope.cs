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
using System.Threading;

namespace com.IvanMurzak.McpPlugin
{
    // Only this runner/request delegates its failure log to the manager. Standalone and nested runners still log.
    internal sealed class ManagedToolLogScope : IDisposable
    {
        private static readonly AsyncLocal<ManagedToolLogScope?> Current = new AsyncLocal<ManagedToolLogScope?>();
        private readonly ManagedToolLogScope? _previous;
        private readonly IRunTool _runner;
        private readonly string _requestId;
        private volatile bool _active = true;
        internal Exception? Exception { get; private set; }

        internal ManagedToolLogScope(IRunTool runner, string requestId)
        {
            _runner = runner;
            _requestId = requestId;
            _previous = Current.Value;
            Current.Value = this;
        }

        internal static bool Capture(IRunTool runner, string requestId, Exception? exception)
        {
            var scope = Current.Value;
            if (scope == null || !scope._active || !ReferenceEquals(scope._runner, runner) || scope._requestId != requestId)
                return false;
            scope.Exception = exception;
            return true;
        }

        public void Dispose()
        {
            _active = false;
            Current.Value = _previous;
        }
    }
}
