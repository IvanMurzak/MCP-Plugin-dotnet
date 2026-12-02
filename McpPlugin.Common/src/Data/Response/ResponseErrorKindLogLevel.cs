/*
┌────────────────────────────────────────────────────────────────────────┐
│  Author: Ivan Murzak (https://github.com/IvanMurzak)                   │
│  Repository: GitHub (https://github.com/IvanMurzak/MCP-Plugin-dotnet)  │
│  Copyright (c) 2025 Ivan Murzak                                        │
│  Licensed under the Apache License, Version 2.0.                       │
│  See the LICENSE file in the project root for more information.        │
└────────────────────────────────────────────────────────────────────────┘
*/

using Microsoft.Extensions.Logging;

namespace com.IvanMurzak.McpPlugin.Common.Model
{
    /// <summary>The level a failed call is logged at.</summary>
    internal static class ResponseErrorKindLogLevel
    {
        /// <summary>
        /// <see cref="LogLevel.Error"/> for a fault on our side: <see cref="ResponseErrorKind.Internal"/>, and
        /// <see cref="ResponseErrorKind.None"/> (unclassified, which the server answers as Internal).
        /// <see cref="LogLevel.Warning"/> for a call refused because of what it asked for (or a busy, missing or slow
        /// target): the caller gets that answer, and the host's error log stays for real faults.
        /// </summary>
        public static LogLevel FailureLogLevel(this ResponseErrorKind kind)
            => kind is ResponseErrorKind.Internal or ResponseErrorKind.None ? LogLevel.Error : LogLevel.Warning;
    }
}
