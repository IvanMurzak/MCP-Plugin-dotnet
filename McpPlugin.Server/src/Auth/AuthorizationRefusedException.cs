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

namespace com.IvanMurzak.McpPlugin.Server.Auth
{
    /// <summary>
    /// An AI agent is denied for a reason its user can lift, e.g. by accepting new terms on a web page. The client
    /// gets HTTP 451 with <see cref="Code"/>, the message and <see cref="Url"/>, so all three must be safe to show
    /// to the user. Neither a rejected credential (401) nor an outage (<see cref="AuthorizationUnavailableException"/>).
    /// </summary>
    public sealed class AuthorizationRefusedException : Exception
    {
        /// <summary>Machine-readable reason.</summary>
        public string Code { get; }

        /// <summary>Where the user lifts the refusal; null when none was given or it is not an http(s) URL.</summary>
        public string? Url { get; }

        public AuthorizationRefusedException(string code, string message, string? url = null)
            : base(message)
        {
            Code = code ?? throw new ArgumentNullException(nameof(code));
            Url = Uri.TryCreate(url, UriKind.Absolute, out var uri)
                && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
                    ? url
                    : null;
        }
    }
}
