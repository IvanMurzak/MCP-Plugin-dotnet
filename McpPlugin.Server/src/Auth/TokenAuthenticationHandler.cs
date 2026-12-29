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
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Threading.Tasks;
using com.IvanMurzak.McpPlugin.Common;
using com.IvanMurzak.McpPlugin.Server.Auth.OAuth;
using com.IvanMurzak.McpPlugin.Server.Webhooks.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace com.IvanMurzak.McpPlugin.Server.Auth
{
    public class TokenAuthenticationHandler : AuthenticationHandler<TokenAuthenticationOptions>
    {
        public const string SchemeName = "McpPluginToken";
        public const string TokenClaimType = "mcp_plugin_token";
        public const string SubjectClaimType = "sub";
        public const string ScopeClaimType = "scope";
        public const string ClientIdClaimType = "client_id";

        /// <summary>
        /// Claim carrying the pin a project key is bound to (project-keys contract §5). Present only for a
        /// project-key principal; <see cref="McpSessionTokenMiddleware"/> enforces it against the path pin.
        /// </summary>
        public const string ProjectPinClaimType = "agd_project_pin";

        // Session owners for a principal with no `sub`. Since ModelContextProtocol.AspNetCore 1.4.2 a stateful
        // MCP session refuses (403) an authenticated principal without a NameIdentifier, `sub` or UPN claim.
        // Every holder of the offline shared secret is the same operator, so one constant owner keeps the
        // pre-1.4.2 behaviour (all such sessions shared the `null` owner). It goes in ClaimTypes.Upn, the SDK's
        // last fallback, because ConnectionIdentity.FromPrincipal reads only `sub` / NameIdentifier: no account
        // identity is invented.
        public const string LocalTokenSessionOwner = "mcp-local-token";
        public const string OAuthNoSubjectSessionOwner = "mcp-oauth-no-subject";

        readonly IAuthorizationWebhookService _authorizationWebhookService;
        readonly IOAuthTokenValidator? _oauthValidator;
        bool _authorizationUnavailable;
        AuthorizationRefusedException? _authorizationRefused;
        readonly OAuthResourceServerConfig? _oauthConfig;

        public TokenAuthenticationHandler(
            IOptionsMonitor<TokenAuthenticationOptions> options,
            ILoggerFactory logger,
            UrlEncoder encoder,
            IAuthorizationWebhookService authorizationWebhookService,
            IOAuthTokenValidator? oauthValidator = null,
            OAuthResourceServerConfig? oauthConfig = null)
            : base(options, logger, encoder)
        {
            _authorizationWebhookService = authorizationWebhookService ?? throw new ArgumentNullException(nameof(authorizationWebhookService));
            _oauthValidator = oauthValidator;
            _oauthConfig = oauthConfig;
        }

        protected override async Task HandleChallengeAsync(AuthenticationProperties properties)
        {
            if (_authorizationUnavailable)
            {
                Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
                Response.Headers.RetryAfter = "5";
                Response.Headers.Remove("WWW-Authenticate");
                await Response.WriteAsJsonAsync(new
                {
                    error = "temporarily_unavailable",
                    error_description = "Authorization service is temporarily unavailable. Retry with the same credentials."
                });
                return;
            }

            if (_authorizationRefused != null)
            {
                // Not a 401: a client answers that by renewing its sign-in, which does not lift the refusal.
                Response.StatusCode = StatusCodes.Status451UnavailableForLegalReasons;
                Response.Headers["x-should-retry"] = "false";
                Response.Headers.CacheControl = "no-store";
                Response.Headers.Remove("WWW-Authenticate");
                await Response.WriteAsJsonAsync(new
                {
                    error = _authorizationRefused.Message,
                    code = _authorizationRefused.Code,
                    url = _authorizationRefused.Url
                });
                return;
            }

            Response.StatusCode = 401;

            if (Options.OAuthMode && _oauthConfig != null)
            {
                // MCP OAuth resource-server challenge (RFC 9728): the client MUST be able to discover
                // the authorization server from the ABSOLUTE resource_metadata URL, plus the scope.
                var metadataUrl = _oauthConfig.ProtectedResourceMetadataUrl();
                Response.Headers.WWWAuthenticate =
                    $"Bearer resource_metadata=\"{metadataUrl}\", scope=\"{OAuthResourceServerConfig.AgentScope}\""
                    // RFC 6750: report a PRESENTED invalid token in the challenge,
                    // where OAuth clients read it. An unauthenticated discovery
                    // request must not be labelled as a rejected credential.
                    + (TryGetBearerToken(out _) ? ", error=\"invalid_token\"" : "");
                await Response.WriteAsJsonAsync(new
                {
                    error = "invalid_token",
                    error_description = "Authentication required. Discover the authorization server via the resource_metadata URL and present a Bearer access token.",
                    resource_metadata = metadataUrl,
                    scope = OAuthResourceServerConfig.AgentScope
                });
                return;
            }

            var baseUrl = $"{Request.Scheme}://{Request.Host}";
            Response.Headers.WWWAuthenticate = $"Bearer realm=\"MCP Plugin Server\", resource=\"{baseUrl}\"";
            await Response.WriteAsJsonAsync(new
            {
                error = "Unauthorized",
                message = "A valid Bearer token is required. Provide it via the Authorization header: Bearer <token>"
            });
        }

        protected override async Task HandleForbiddenAsync(AuthenticationProperties properties)
        {
            Response.StatusCode = 403;
            await Response.WriteAsJsonAsync(new
            {
                error = "Forbidden",
                message = "You do not have permission to access this resource."
            });
        }

        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            // Three mutually-exclusive modes, chosen by the resolved connection strategy:
            //   • OAuthMode (mcp-authorize b2) — validate ES256 JWT / opaque-PAT introspection.
            //   • LocalTokenMode (mcp-authorize g6) — offline shared-secret: constant-time compare the
            //     presented bearer against the configured --token secret.
            //   • neither → `none` (offline / local dev / CI): anonymous, no token accepted.
            // The legacy multi-tier shared-token / DCR token-equality paths were removed in b5; the g6
            // local-token path is a single constant-time comparison, not their reintroduction.
            if (Options.OAuthMode)
                return HandleOAuthAuthenticateAsync();
            if (Options.LocalTokenMode)
                return Task.FromResult(HandleLocalTokenAuthenticate());
            return Task.FromResult(AuthenticateResult.NoResult());
        }

        // ── Offline local-token path (mcp-authorize g6) ───────────────────────────────────────────
        AuthenticateResult HandleLocalTokenAuthenticate()
        {
            if (!TryGetBearerToken(out var token))
            {
                // No/empty/non-Bearer credential. On the hub path stay silent (BaseHub does its own
                // auth via the strategy). Elsewhere NoResult lets the RequireAuthorization pipeline
                // issue the non-OAuth `Bearer realm="MCP Plugin Server"` 401 challenge.
                return AuthenticateResult.NoResult();
            }

            // Constant-time compare over SHA-256 digests — no length/content timing side channel, and a
            // deliberate upgrade over the deleted b5 `string.Equals(Ordinal)`.
            if (!TokenComparison.FixedTimeEquals(token, Options.LocalToken))
            {
                var isHubPath = IsHubPath();
                if (!isHubPath)
                {
                    Logger.LogWarning(
                        "MCP local-token auth rejected: token mismatch. RemoteIp: {RemoteIpAddress}, UserAgent: {UserAgent}, RequestPath: {RequestPath}, TokenFingerprint: {TokenFingerprint}",
                        GetClientIpAddress(), Request.Headers.UserAgent.ToString(), Request.Path.Value, FingerprintToken(token));
                }
                return isHubPath
                    ? AuthenticateResult.NoResult()
                    : AuthenticateResult.Fail("Invalid token.");
            }

            var claims = new List<Claim>
            {
                new Claim(TokenClaimType, token),
                new Claim(ClaimTypes.Upn, LocalTokenSessionOwner)
            };
            var identity = new ClaimsIdentity(claims, SchemeName);
            var principal = new ClaimsPrincipal(identity);
            return AuthenticateResult.Success(new AuthenticationTicket(principal, SchemeName));
        }

        // ── OAuth resource-server path (mcp-authorize b2) ─────────────────────────────────────────
        async Task<AuthenticateResult> HandleOAuthAuthenticateAsync()
        {
            try
            {
                return await AuthenticateOAuthCoreAsync();
            }
            catch (AuthorizationUnavailableException ex)
            {
                _authorizationUnavailable = true;
                Logger.LogWarning(ex, "MCP authorization dependency unavailable; refusing access for retry.");
                return AuthenticateResult.Fail(ex);
            }
            catch (AuthorizationRefusedException ex)
            {
                _authorizationRefused = ex;
                return AuthenticateResult.Fail(ex);
            }
        }

        async Task<AuthenticateResult> AuthenticateOAuthCoreAsync()
        {
            if (!TryGetBearerToken(out var token))
            {
                // No/empty/non-Bearer credential. On the hub path stay silent (BaseHub does its own
                // auth). Elsewhere NoResult lets the RequireAuthorization pipeline issue the 401
                // resource_metadata challenge.
                return AuthenticateResult.NoResult();
            }

            if (_oauthValidator == null)
            {
                Logger.LogError("OAuth mode is enabled but no token validator is configured.");
                throw new AuthorizationUnavailableException("OAuth validator not configured.");
            }

            var validation = await _oauthValidator.ValidateAsync(token, Context.RequestAborted);
            if (!validation.Succeeded)
            {
                if (!IsHubPath())
                {
                    // Claims are logged only for a signature-verified JWT (never the token). Beside the
                    // expected issuer/resource they show WHY: e.g. a plugin `urn:agd:hub` token or a
                    // loopback-audienced token presented to the hosted agent plane.
                    Logger.LogWarning(
                        "MCP OAuth auth rejected: {Reason}. RemoteIp: {RemoteIpAddress}, UserAgent: {UserAgent}, RequestPath: {RequestPath}, TokenFingerprint: {TokenFingerprint}, TokenClaims: {TokenClaims}, Expected: iss={ExpectedIssuer} aud={ExpectedResource}",
                        validation.FailureReason, GetClientIpAddress(), Request.Headers.UserAgent.ToString(),
                        Request.Path.Value, FingerprintToken(token), validation.ClaimsSummary ?? "-",
                        _oauthConfig?.Issuer ?? "-", _oauthConfig?.ResourceUrl ?? "-");
                }
                return IsHubPath()
                    ? AuthenticateResult.NoResult()
                    : AuthenticateResult.Fail($"Invalid token: {validation.FailureReason}");
            }

            // Optional enforcement channel (hosted account-status revocation). NoOp locally.
            if (!await AuthorizeAiAgentAsync(token))
                return AuthenticateResult.Fail("Authorization webhook rejected the connection.");

            var claims = new List<Claim> { new Claim(TokenClaimType, token) };
            if (!string.IsNullOrEmpty(validation.Subject))
            {
                claims.Add(new Claim(SubjectClaimType, validation.Subject!));
                claims.Add(new Claim(ClaimTypes.NameIdentifier, validation.Subject!));
            }
            else
            {
                claims.Add(new Claim(ClaimTypes.Upn, OAuthNoSubjectSessionOwner));
            }
            if (!string.IsNullOrEmpty(validation.Scope))
                claims.Add(new Claim(ScopeClaimType, validation.Scope!));
            if (!string.IsNullOrEmpty(validation.ClientId))
                claims.Add(new Claim(ClientIdClaimType, validation.ClientId!));
            if (!string.IsNullOrEmpty(validation.ProjectPin))
                claims.Add(new Claim(ProjectPinClaimType, validation.ProjectPin!));

            var identity = new ClaimsIdentity(claims, SchemeName);
            var principal = new ClaimsPrincipal(identity);
            return AuthenticateResult.Success(new AuthenticationTicket(principal, SchemeName));
        }

        bool TryGetBearerToken(out string token)
        {
            token = string.Empty;
            var authHeader = Request.Headers["Authorization"].ToString();
            if (string.IsNullOrEmpty(authHeader) || !authHeader.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
                return false;
            token = authHeader.Substring("Bearer ".Length).Trim();
            return token.Length > 0;
        }

        // True when the request targets the SignalR hub endpoint. Used to silence the
        // "[7] McpPluginToken was not authenticated" info log noise on hub probes — see
        // the invalid-token branch in HandleOAuthAuthenticateAsync (BaseHub does its own auth).
        bool IsHubPath()
        {
            var path = Request.Path.Value;
            return !string.IsNullOrEmpty(path)
                && path.StartsWith(Consts.Hub.RemoteApp, StringComparison.OrdinalIgnoreCase);
        }

        Task<bool> AuthorizeAiAgentAsync(string token)
        {
            return _authorizationWebhookService.AuthorizeAiAgentAsync(
                connectionId: Context.TraceIdentifier,
                bearerToken: token,
                remoteIpAddress: GetClientIpAddress(),
                userAgent: Request.Headers.UserAgent.ToString() is { Length: > 0 } ua ? ua : null,
                requestPath: Request.Path.Value,
                cancellationToken: Context.RequestAborted);
        }

        string? GetClientIpAddress()
        {
            var forwardedFor = Request.Headers["X-Forwarded-For"].FirstOrDefault();
            if (!string.IsNullOrWhiteSpace(forwardedFor))
                return forwardedFor.Split(',')[0].Trim();

            var realIp = Request.Headers["X-Real-IP"].FirstOrDefault();
            if (!string.IsNullOrWhiteSpace(realIp))
                return realIp.Trim();

            return Request.HttpContext.Connection.RemoteIpAddress?.ToString();
        }

        static string? FingerprintToken(string? token)
        {
            if (string.IsNullOrWhiteSpace(token))
                return null;

            var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(token.Trim()));
            return Convert.ToHexString(bytes).Substring(0, 16).ToLowerInvariant();
        }
    }

    public class TokenAuthenticationOptions : AuthenticationSchemeOptions
    {
        /// <summary>
        /// When true, the handler runs the OAuth resource-server validation path (ES256/JWKS +
        /// introspection). Mutually exclusive with <see cref="LocalTokenMode"/>; when both are false
        /// the handler is anonymous (<c>none</c> mode). The legacy multi-tier shared-token / DCR
        /// token-equality options were removed in mcp-authorize b5.
        /// </summary>
        public bool OAuthMode { get; set; }

        /// <summary>
        /// When true, the handler runs the offline local-token path (mcp-authorize g6): the presented
        /// bearer is compared against <see cref="LocalToken"/> in constant time. Mutually exclusive with
        /// <see cref="OAuthMode"/>. Set by <c>LocalTokenMcpStrategy.ConfigureAuthentication</c>.
        /// </summary>
        public bool LocalTokenMode { get; set; }

        /// <summary>
        /// The static shared secret accepted in <see cref="LocalTokenMode"/> (from <c>--token</c> /
        /// <c>MCP_PLUGIN_TOKEN</c>). Never logged; compared with a fixed-length constant-time digest.
        /// </summary>
        public string? LocalToken { get; set; }
    }
}
