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
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using com.IvanMurzak.McpPlugin.Common;
using com.IvanMurzak.McpPlugin.Common.Model;
using Microsoft.Extensions.Logging;

namespace com.IvanMurzak.McpPlugin.Server.Tools
{
    /// <summary>Outcome of proxying an enrollment-create to the authorization server (design 05).</summary>
    public readonly struct EnrollmentResult
    {
        public bool Success { get; }

        /// <summary>The one-time enrollment code when <see cref="Success"/>; else null.</summary>
        public string? EnrollCode { get; }

        /// <summary>
        /// Optional install instructions from the authorization server (its <c>install_hint</c>), which owns the
        /// engine-specific wording; may contain a <c>{code}</c> placeholder. Null when the server sent none.
        /// </summary>
        public string? InstallHint { get; }

        /// <summary>An agent-facing failure reason when not <see cref="Success"/>; else null. Never carries the credential.</summary>
        public string? Error { get; }

        /// <summary>How the failure is reported to the caller; <see cref="ResponseErrorKind.None"/> when <see cref="Success"/>.</summary>
        public ResponseErrorKind ErrorKind { get; }

        EnrollmentResult(bool success, string? enrollCode, string? installHint, string? error, ResponseErrorKind errorKind = ResponseErrorKind.None)
        {
            Success = success;
            EnrollCode = enrollCode;
            InstallHint = installHint;
            Error = error;
            ErrorKind = errorKind;
        }

        public static EnrollmentResult Ok(string enrollCode) => new EnrollmentResult(true, enrollCode, null, null);
        public static EnrollmentResult Ok(string enrollCode, string? installHint) => new EnrollmentResult(true, enrollCode, installHint, null);
        public static EnrollmentResult Fail(string error) => Fail(error, ResponseErrorKind.Unavailable);
        public static EnrollmentResult Fail(string error, ResponseErrorKind errorKind) => new EnrollmentResult(false, null, null, error, errorKind);
    }

    /// <summary>
    /// POSTs the enroll/create request to the authorization server with (bearer, engine, publicUrl)
    /// and returns the raw JSON response body. An HTTP refusal is an <see cref="HttpRequestException"/> with its
    /// <see cref="HttpRequestException.StatusCode"/>, so the caller learns the reason; null still means a failure without one. Mirrors the b2
    /// <c>JwksFetch</c>/<c>IntrospectionPost</c> delegate seam so tests inject a fake without a live
    /// <c>HttpClient</c> (design 05 <c>POST /api/auth/enroll/create</c>).
    /// </summary>
    public delegate Task<string?> EnrollCreatePost(string bearer, string engine, string publicUrl, CancellationToken cancellationToken);

    /// <summary>
    /// The RS-side enrollment proxy (mcp-authorize b4, design 04 <c>enroll_engine_plugin</c> + design
    /// 05 enrollment endpoints). Forwards the agent session's bearer credential (JWT or introspected
    /// <c>mcp:agent</c> PAT — both accepted at enroll/create) plus THIS RS's public URL to the AS, and
    /// returns the minted one-time code. <b>Never logs the credential.</b>
    /// </summary>
    public interface IEnrollmentClient
    {
        Task<EnrollmentResult> CreateAsync(string engine, string bearer, CancellationToken cancellationToken = default);
    }

    /// <inheritdoc cref="IEnrollmentClient"/>
    public sealed class EnrollmentClient : IEnrollmentClient
    {
        readonly EnrollCreatePost _post;
        readonly string _publicUrl;
        readonly ILogger? _logger;

        /// <param name="post">The transport delegate that performs the authenticated POST to the AS.</param>
        /// <param name="publicUrl">This RS's canonical public URL (<c>MCP_PUBLIC_URL</c>); embedded in the minted code.</param>
        public EnrollmentClient(EnrollCreatePost post, string publicUrl, ILogger? logger = null)
        {
            _post = post ?? throw new ArgumentNullException(nameof(post));
            if (string.IsNullOrWhiteSpace(publicUrl))
                throw new ArgumentException("publicUrl must be non-empty.", nameof(publicUrl));
            _publicUrl = publicUrl;
            _logger = logger;
        }

        public async Task<EnrollmentResult> CreateAsync(string engine, string bearer, CancellationToken cancellationToken = default)
        {
            if (!EngineId.IsValid(engine))
                return EnrollmentResult.Fail($"An engine identifier is required to enroll; it must be {EngineId.FormatDescription}.", ResponseErrorKind.BadRequest);
            if (string.IsNullOrEmpty(bearer))
                return EnrollmentResult.Fail("No session credential is available to enroll with.", ResponseErrorKind.BadRequest);

            string? json;
            try
            {
                json = await _post(bearer, engine, _publicUrl, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw; // the caller's cancel; HttpClient's own timeout is an unreachable server, below
            }
            // A proxy that refuses the tunnel sets a status too, but then the server was never reached: below.
            catch (HttpRequestException ex) when (ex.StatusCode is { } status && ex.HttpRequestError != HttpRequestError.ProxyTunnelError)
            {
                // The status is the only trace of a misrouted or refused request. NEVER log `bearer`.
                _logger?.LogWarning("The authorization server answered HTTP {status} to the enrollment create request for engine {engine}.", (int)status, engine);
                return Refusal((int)status);
            }
            catch (Exception ex)
            {
                // Log the failure WITHOUT the credential (never include `bearer` in any log).
                _logger?.LogWarning(ex, "Enrollment create request to the authorization server failed for engine {engine}.", engine);
                return EnrollmentResult.Fail("Could not reach the authorization server to create an enrollment code. Try again shortly.");
            }

            if (json == null)
                return EnrollmentResult.Fail("The enrollment request to the authorization server failed. Try again shortly.");
            if (json.Length == 0)
                return EnrollmentResult.Fail("The authorization server returned an empty response.", ResponseErrorKind.Internal);

            try
            {
                using var doc = JsonDocument.Parse(json!);
                if (doc.RootElement.ValueKind == JsonValueKind.Object
                    && doc.RootElement.TryGetProperty("enroll_code", out var codeEl)
                    && codeEl.ValueKind == JsonValueKind.String)
                {
                    var code = codeEl.GetString();
                    if (!string.IsNullOrEmpty(code))
                    {
                        // Optional and additive: an older authorization server omits it (generic fallback text).
                        string? installHint = null;
                        if (doc.RootElement.TryGetProperty("install_hint", out var hintEl) && hintEl.ValueKind == JsonValueKind.String)
                        {
                            installHint = hintEl.GetString();
                            if (string.IsNullOrWhiteSpace(installHint))
                                installHint = null;
                        }
                        return EnrollmentResult.Ok(code!, installHint);
                    }
                }
                return EnrollmentResult.Fail("The authorization server response did not contain an enrollment code.", ResponseErrorKind.Internal);
            }
            catch (JsonException)
            {
                return EnrollmentResult.Fail("The authorization server returned a malformed response.", ResponseErrorKind.Internal);
            }
        }

        /// <summary>What a refused enrollment means for the caller. Only a fault that can pass by itself is <see cref="ResponseErrorKind.Unavailable"/>.</summary>
        static EnrollmentResult Refusal(int status) => status switch
        {
            401 => EnrollmentResult.Fail(
                "The authorization server refused your sign-in (HTTP 401): it is invalid or expired. Sign in again, then retry.",
                ResponseErrorKind.BadRequest),
            403 => EnrollmentResult.Fail(
                "Your sign-in is not allowed to enroll engine plugins (HTTP 403). Sign in with full account access, then retry.",
                ResponseErrorKind.BadRequest),
            429 => EnrollmentResult.Fail(
                "Too many enrollment requests (HTTP 429). Wait a minute, then retry.",
                ResponseErrorKind.Unavailable),
            >= 500 => EnrollmentResult.Fail(
                $"The authorization server is failing right now (HTTP {status}). Try again shortly.",
                ResponseErrorKind.Unavailable),
            _ => EnrollmentResult.Fail(
                $"The authorization server did not accept the enrollment request (HTTP {status}). This is a server-side fault, not your setup, " +
                "and a retry will not help. Install the engine plugin and sign in from its own window instead.",
                ResponseErrorKind.Internal)
        };

        /// <summary>The production <see cref="EnrollCreatePost"/>: an authenticated JSON POST to <paramref name="endpoint"/>.</summary>
        internal static EnrollCreatePost HttpPost(Func<HttpClient> createClient, string endpoint) => async (bearer, engine, publicUrl, ct) =>
        {
            var client = createClient();
            client.Timeout = TimeSpan.FromSeconds(10);
            using var httpRequest = new HttpRequestMessage(HttpMethod.Post, endpoint);
            // Forward the session credential verbatim; NEVER log it.
            httpRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
            var payload = JsonSerializer.Serialize(new Dictionary<string, string>
            {
                ["engine"] = engine,
                ["public_url"] = publicUrl
            });
            httpRequest.Content = new StringContent(payload, Encoding.UTF8, "application/json");
            using var httpResponse = await client.SendAsync(httpRequest, ct);
            httpResponse.EnsureSuccessStatusCode(); // throws with the status code
            return await httpResponse.Content.ReadAsStringAsync(ct);
        };
    }
}
