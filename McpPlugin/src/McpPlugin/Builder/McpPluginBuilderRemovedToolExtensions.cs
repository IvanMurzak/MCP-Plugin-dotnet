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
using System.Collections.Generic;
using System.Linq;
using Microsoft.Extensions.DependencyInjection;

namespace com.IvanMurzak.McpPlugin
{
    /// <summary>Registers <see cref="RemovedToolHints"/> on a plugin builder.</summary>
    public static class McpPluginBuilderRemovedToolExtensions
    {
        /// <summary>
        /// Tells callers of the removed tool <paramref name="removedToolName"/> what to use instead:
        /// "Tool '<paramref name="removedToolName"/>' was removed; use <paramref name="replacement"/> instead."
        /// </summary>
        public static IMcpPluginBuilder WithRemovedTool(this IMcpPluginBuilder builder, string removedToolName, string replacement)
        {
            RemovedTools(builder).Add(removedToolName, replacement);
            return builder;
        }

        /// <summary>
        /// <see cref="WithRemovedTool"/> for each pair: removed tool id -> what to use instead.
        /// </summary>
        public static IMcpPluginBuilder WithRemovedTools(this IMcpPluginBuilder builder, IEnumerable<KeyValuePair<string, string>> replacements)
        {
            if (replacements == null)
                throw new ArgumentNullException(nameof(replacements));

            var hints = RemovedTools(builder);
            foreach (var pair in replacements)
                hints.Add(pair.Key, pair.Value);
            return builder;
        }

        /// <summary>The builder's single <see cref="RemovedToolHints"/> (the one its tool manager reads).</summary>
        static RemovedToolHints RemovedTools(IMcpPluginBuilder builder)
        {
            if (builder == null)
                throw new ArgumentNullException(nameof(builder));

            var registered = builder.Services.LastOrDefault(d => d.ServiceType == typeof(RemovedToolHints));
            if (registered?.ImplementationInstance is RemovedToolHints existing)
                return existing;
            if (registered != null) // a factory or type registration: hints added here would never reach the tool manager
                throw new InvalidOperationException(
                    $"{nameof(RemovedToolHints)} is registered as a factory or type; register an instance to add removed tools on the builder.");

            var hints = new RemovedToolHints();
            builder.Services.AddSingleton(hints);
            return hints;
        }
    }
}
