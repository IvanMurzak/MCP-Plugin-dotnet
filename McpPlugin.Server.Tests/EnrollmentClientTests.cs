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
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using com.IvanMurzak.McpPlugin.Common.Model;
using com.IvanMurzak.McpPlugin.Server.Tools;
using Microsoft.Extensions.Logging;
using Shouldly;
using Xunit;

namespace com.IvanMurzak.McpPlugin.Server.Tests
{
    /// <summary>
    /// Unit tests for the RS-side enrollment proxy (mcp-authorize b4, design 05 enroll/create) against
    /// a MOCKED authorization server via the injected <see cref="EnrollCreatePost"/> delegate — no live
    /// HttpClient. Real staging-AS e2e is deferred to the integration gates (b8).
    /// </summary>
    public class EnrollmentClientTests
    {
        const string PublicUrl = "https://ai-game.dev/mcp";

        static EnrollmentClient WithResponse(string? json, System.Action<string, string, string>? capture = null)
        {
            EnrollCreatePost post = (bearer, engine, publicUrl, ct) =>
            {
                capture?.Invoke(bearer, engine, publicUrl);
                return Task.FromResult(json);
            };
            return new EnrollmentClient(post, PublicUrl);
        }

        [Fact]
        public async Task CreateAsync_ForwardsBearerEngineAndPublicUrl_ToTheAs()
        {
            string? seenBearer = null, seenEngine = null, seenPublicUrl = null;
            var client = WithResponse("{\"enroll_code\":\"ABC123\"}",
                (b, e, u) => { seenBearer = b; seenEngine = e; seenPublicUrl = u; });

            await client.CreateAsync("godot", "jwt-or-pat-token", CancellationToken.None);

            seenBearer.ShouldBe("jwt-or-pat-token");
            seenEngine.ShouldBe("godot");
            seenPublicUrl.ShouldBe(PublicUrl);
        }

        [Fact]
        public async Task CreateAsync_ParsesEnrollCode_OnSuccess()
        {
            var result = await WithResponse("{\"enroll_code\":\"XYZ789\",\"expires_in\":300}")
                .CreateAsync("unity", "token", CancellationToken.None);

            result.Success.ShouldBeTrue();
            result.EnrollCode.ShouldBe("XYZ789");
            result.Error.ShouldBeNull();
        }

        [Fact]
        public async Task CreateAsync_ParsesOptionalInstallHint()
        {
            var result = await WithResponse("{\"enroll_code\":\"XYZ789\",\"expires_in\":300,\"install_hint\":\"Paste {code} into the installer.\"}")
                .CreateAsync("brutal", "token", CancellationToken.None);

            result.Success.ShouldBeTrue();
            result.EnrollCode.ShouldBe("XYZ789");
            result.InstallHint.ShouldBe("Paste {code} into the installer.");
        }

        [Theory]
        [InlineData("{\"enroll_code\":\"XYZ789\",\"expires_in\":300}")]                       // older AS: no hint
        [InlineData("{\"enroll_code\":\"XYZ789\",\"expires_in\":300,\"install_hint\":null}")] // unknown engine
        [InlineData("{\"enroll_code\":\"XYZ789\",\"install_hint\":\"  \"}")]
        [InlineData("{\"enroll_code\":\"XYZ789\",\"install_hint\":42}")]
        public async Task CreateAsync_ToleratesMissingOrInvalidInstallHint(string json)
        {
            var result = await WithResponse(json).CreateAsync("unity", "token", CancellationToken.None);

            result.Success.ShouldBeTrue();
            result.EnrollCode.ShouldBe("XYZ789");
            result.InstallHint.ShouldBeNull();
        }

        [Fact]
        public async Task CreateAsync_ForwardsAnArbitraryEngineId_Verbatim()
        {
            string? seenEngine = null;
            var client = WithResponse("{\"enroll_code\":\"ABC\"}", (b, e, u) => seenEngine = e);

            await client.CreateAsync("my-engine", "token", CancellationToken.None);

            seenEngine.ShouldBe("my-engine");
        }

        [Fact]
        public async Task CreateAsync_NullResponse_IsFailure()
        {
            var result = await WithResponse(null).CreateAsync("unity", "token", CancellationToken.None);
            result.Success.ShouldBeFalse();
            result.EnrollCode.ShouldBeNull();
            result.Error.ShouldNotBeNull();
            result.ErrorKind.ShouldBe(ResponseErrorKind.Unavailable);
        }

        [Fact]
        public async Task CreateAsync_EmptyResponse_IsAServerFault()
        {
            var result = await WithResponse("").CreateAsync("unity", "token", CancellationToken.None);
            result.ErrorKind.ShouldBe(ResponseErrorKind.Internal);
        }

        [Fact]
        public async Task CreateAsync_ProxyRefusal_IsNotReportedAsTheAuthorizationServersAnswer()
        {
            EnrollCreatePost post = (b, e, u, ct) => throw new HttpRequestException(
                HttpRequestError.ProxyTunnelError, "The proxy tunnel request failed", null, HttpStatusCode.Forbidden);

            var result = await new EnrollmentClient(post, PublicUrl).CreateAsync("unity", "token", CancellationToken.None);

            result.ErrorKind.ShouldBe(ResponseErrorKind.Unavailable);
            result.Error.ShouldNotBeNull();
            result.Error.ShouldContain("Could not reach");
        }

        [Fact]
        public async Task CreateAsync_MalformedJson_IsFailure()
        {
            var result = await WithResponse("not json").CreateAsync("unity", "token", CancellationToken.None);
            result.Success.ShouldBeFalse();
            result.Error.ShouldNotBeNull();
        }

        [Fact]
        public async Task CreateAsync_MissingEnrollCode_IsFailure()
        {
            var result = await WithResponse("{\"something_else\":\"1\"}").CreateAsync("unity", "token", CancellationToken.None);
            result.Success.ShouldBeFalse();
            result.Error.ShouldNotBeNull();
        }

        [Fact]
        public async Task CreateAsync_NoCredential_IsFailure_WithoutCallingTheAs()
        {
            var called = false;
            EnrollCreatePost post = (b, e, u, ct) => { called = true; return Task.FromResult<string?>("{\"enroll_code\":\"x\"}"); };
            var client = new EnrollmentClient(post, PublicUrl);

            var result = await client.CreateAsync("unity", "", CancellationToken.None);

            result.Success.ShouldBeFalse();
            result.ErrorKind.ShouldBe(ResponseErrorKind.BadRequest);
            called.ShouldBeFalse();
        }

        sealed class StubHandler : HttpMessageHandler
        {
            public Func<HttpRequestMessage, HttpResponseMessage> Respond = _ => new HttpResponseMessage(HttpStatusCode.OK);
            public HttpRequestMessage? Seen;

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                Seen = request;
                return Task.FromResult(Respond(request));
            }
        }

        sealed class ListLogger : ILogger
        {
            public readonly List<string> Lines = new();
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
            public bool IsEnabled(LogLevel logLevel) => true;
            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
                => Lines.Add($"{logLevel}: {formatter(state, exception)} {exception}");
        }

        static EnrollmentClient OverHttp(StubHandler handler, ILogger? logger = null)
            => new EnrollmentClient(EnrollmentClient.HttpPost(() => new HttpClient(handler), "http://as.test/api/auth/enroll/create"), PublicUrl, logger);

        [Theory]
        [InlineData(401, ResponseErrorKind.BadRequest, "Sign in again")]
        [InlineData(403, ResponseErrorKind.BadRequest, "not allowed to enroll")]
        [InlineData(404, ResponseErrorKind.Internal, "server-side fault")]
        [InlineData(422, ResponseErrorKind.Internal, "server-side fault")]
        [InlineData(429, ResponseErrorKind.Unavailable, "Wait a minute")]
        [InlineData(500, ResponseErrorKind.Unavailable, "Try again shortly")]
        [InlineData(503, ResponseErrorKind.Unavailable, "Try again shortly")]
        public async Task CreateAsync_HttpRefusal_NamesTheStatus_AndLogsItWithoutTheCredential(int status, ResponseErrorKind kind, string advice)
        {
            var logger = new ListLogger();
            var handler = new StubHandler { Respond = _ => new HttpResponseMessage((HttpStatusCode)status) };

            var result = await OverHttp(handler, logger).CreateAsync("godot", "secret-bearer", CancellationToken.None);

            result.Success.ShouldBeFalse();
            result.ErrorKind.ShouldBe(kind);
            result.Error.ShouldNotBeNull();
            result.Error.ShouldContain($"HTTP {status}");
            result.Error.ShouldContain(advice);
            var line = logger.Lines.ShouldHaveSingleItem();
            line.ShouldStartWith("Warning");
            line.ShouldContain($"HTTP {status}");
            line.ShouldContain("godot");
            line.ShouldNotContain("secret-bearer");
        }

        [Fact]
        public async Task CreateAsync_OverHttp_PostsTheCredentialAndReturnsTheCode()
        {
            string? body = null;
            var handler = new StubHandler
            {
                Respond = request =>
                {
                    body = request.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
                    return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"enroll_code\":\"C0DE\"}") };
                }
            };

            var result = await OverHttp(handler).CreateAsync("godot", "token", CancellationToken.None);

            result.EnrollCode.ShouldBe("C0DE");
            result.ErrorKind.ShouldBe(ResponseErrorKind.None);
            handler.Seen!.Method.ShouldBe(HttpMethod.Post);
            handler.Seen.Headers.Authorization!.ToString().ShouldBe("Bearer token");
            body.ShouldNotBeNull();
            body.ShouldContain("\"engine\":\"godot\"");
            body.ShouldContain("\"public_url\"");
        }

        [Fact]
        public async Task CreateAsync_HttpTimeout_IsUnavailable_ButTheCallersCancelPropagates()
        {
            // HttpClient reports its own timeout as a cancel that the caller did not ask for.
            EnrollCreatePost timesOut = (b, e, u, ct) => throw new TaskCanceledException("timeout");
            var client = new EnrollmentClient(timesOut, PublicUrl);

            var result = await client.CreateAsync("unity", "token", CancellationToken.None);
            result.ErrorKind.ShouldBe(ResponseErrorKind.Unavailable);
            result.Error.ShouldNotBeNull();
            result.Error.ShouldContain("Could not reach");

            using var cts = new CancellationTokenSource();
            cts.Cancel();
            await Should.ThrowAsync<OperationCanceledException>(() => client.CreateAsync("unity", "token", cts.Token));
        }
    }
}
