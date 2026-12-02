/*
┌────────────────────────────────────────────────────────────────────────┐
│  Author: Ivan Murzak (https://github.com/IvanMurzak)                   │
│  Repository: GitHub (https://github.com/IvanMurzak/MCP-Plugin-dotnet)  │
│  Copyright (c) 2025 Ivan Murzak                                        │
│  Licensed under the Apache License, Version 2.0.                       │
│  See the LICENSE file in the project root for more information.        │
└────────────────────────────────────────────────────────────────────────┘
*/

using System;
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;

namespace com.IvanMurzak.McpPlugin
{
    /// <summary>
    /// Tools an engine plugin removed, each with what to use instead. A call to a removed tool then answers
    /// "Tool 'x' was removed; use … instead." rather than the generic unknown-tool answer, for MCP and HTTP callers alike
    /// (still <see cref="Common.Model.ResponseErrorKind.NotFound"/>). A tool registered under the same name wins: a
    /// hint is read only for a name no tool has. Register with <see cref="McpPluginBuilderRemovedToolExtensions.WithRemovedTool"/>
    /// or, at run time, on <see cref="McpToolManager.RemovedTools"/>. Thread-safe.
    /// </summary>
    public sealed class RemovedToolHints
    {
        readonly ConcurrentDictionary<string, string> _replacements = new ConcurrentDictionary<string, string>(StringComparer.Ordinal);

        /// <summary>The number of removed tools registered.</summary>
        public int Count => _replacements.Count;

        /// <summary>
        /// Registers (or replaces) the hint for <paramref name="removedToolName"/>.
        /// </summary>
        /// <param name="removedToolName">The removed tool's id, exactly as callers send it (e.g. <c>gameobject-find</c>).</param>
        /// <param name="replacement">What to use instead, inserted as is after "use ": e.g. <c>'rql-query'</c>, or
        /// <c>'rql-query' with source 'objects'</c>.</param>
        /// <returns>This instance, for chaining.</returns>
        public RemovedToolHints Add(string removedToolName, string replacement)
        {
            if (string.IsNullOrWhiteSpace(removedToolName))
                throw new ArgumentException("The removed tool's name cannot be null or empty.", nameof(removedToolName));
            if (string.IsNullOrWhiteSpace(replacement))
                throw new ArgumentException($"The replacement of removed tool '{removedToolName}' cannot be null or empty.", nameof(replacement));

            _replacements[removedToolName] = replacement;
            return this;
        }

        /// <summary>The hint registered for <paramref name="removedToolName"/>, if any.</summary>
        public bool TryGetReplacement(string removedToolName, [NotNullWhen(true)] out string? replacement)
            => _replacements.TryGetValue(removedToolName, out replacement);

        /// <summary>The answer to a call of <paramref name="toolName"/>, which no tool has.</summary>
        internal string UnknownToolMessage(string toolName)
            => TryGetReplacement(toolName, out var replacement)
                ? $"Tool '{toolName}' was removed; use {replacement} instead."
                : $"Tool with Name '{toolName}' not found.";
    }
}
