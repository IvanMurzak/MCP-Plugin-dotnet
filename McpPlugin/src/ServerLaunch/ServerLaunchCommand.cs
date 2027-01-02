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
using System.Diagnostics;

namespace com.IvanMurzak.McpPlugin.ServerLaunch
{
    /// <summary>
    /// How to start the server without showing its key: a command line is readable by every user of the
    /// machine, so the key travels in the environment of the server process.
    /// Built by <see cref="ServerLaunchArguments.BuildCommand"/>.
    /// </summary>
    public sealed class ServerLaunchCommand
    {
        internal ServerLaunchCommand(IReadOnlyList<string> arguments, IReadOnlyDictionary<string, string> environment)
        {
            Arguments = arguments;
            Environment = environment;
        }

        /// <summary>The ordered <c>key=value</c> arguments. They hold no secret.</summary>
        public IReadOnlyList<string> Arguments { get; }

        /// <summary><see cref="Arguments"/> joined with spaces, for a launcher that takes one string.</summary>
        public string CommandLine => string.Join(" ", Arguments);

        /// <summary>
        /// The variables to set for the server process, and only for it: never in the plugin's own process, whose
        /// other children would inherit them. The values are secret, do not log them.
        /// </summary>
        public IReadOnlyDictionary<string, string> Environment { get; }

        /// <summary>
        /// Adds <see cref="Environment"/> to the process about to be started. Turns
        /// <see cref="ProcessStartInfo.UseShellExecute"/> off: a shell start takes no environment.
        /// </summary>
        public void ApplyEnvironment(ProcessStartInfo startInfo)
        {
            if (startInfo == null)
                throw new ArgumentNullException(nameof(startInfo));

            startInfo.UseShellExecute = false;
            foreach (var variable in Environment)
                startInfo.Environment[variable.Key] = variable.Value;
        }
    }
}
