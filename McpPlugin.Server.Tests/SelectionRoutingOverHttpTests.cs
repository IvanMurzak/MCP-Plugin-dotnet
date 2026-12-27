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
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using com.IvanMurzak.McpPlugin.Common.Utils;
using com.IvanMurzak.McpPlugin.Server.Auth;
using com.IvanMurzak.McpPlugin.Server.Auth.OAuth;
using com.IvanMurzak.McpPlugin.Server.Strategy;
using com.IvanMurzak.McpPlugin.Server.Tests.OAuth;
using com.IvanMurzak.McpPlugin.Server.Tools;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using ModelContextProtocol.AspNetCore;
using ModelContextProtocol.Protocol;
using Shouldly;
using Xunit;

namespace com.IvanMurzak.McpPlugin.Server.Tests
{
    /// <summary>
    /// End-to-end regression cover for sticky engine-instance routing (issue #195).
    ///
    /// <para>These tests drive a REAL loopback Kestrel host running the REAL <c>WithMcpServer</c> +
    /// <c>WithMcpPluginServer</c> oauth wiring over the REAL Streamable HTTP transport, and reach the
    /// routing decision the only way production does: an actual MCP <c>initialize</c> handshake, an
    /// actual <c>select_engine_instance</c> call, and then an actual proxied <c>tools/call</c> whose
    /// routing is observed. Every other selection test in this suite hand-builds a
    /// <see cref="SelectionToolContext"/>, and a hand-built context CANNOT observe this defect by
    /// construction — the suite was fully green while the selection had no effect whatsoever.</para>
    ///
    /// <para><b>The defect.</b> <c>HttpServerTransportOptions.PerSessionExecutionContext</c> is
    /// <c>true</c>, so a session's request handlers run on the <see cref="System.Threading.ExecutionContext"/>
    /// captured once inside <c>RunSessionHandler</c> — during <c>initialize</c>, a request that carries
    /// no <c>Mcp-Session-Id</c> (the server mints it in that response). <c>McpSessionTokenMiddleware</c>
    /// reloads the sticky selection into <c>McpSessionTokenContext.CurrentSelectedInstanceId</c> per
    /// REQUEST, so the value frozen into that context was a store lookup at a null key, and every later
    /// per-request write landed on a context no handler runs on. The sticky term of
    /// <see cref="AccountInstances.Resolve"/> was therefore permanently null on this path and routing
    /// silently fell through to <c>single → MRU</c>. <c>select_engine_instance</c> answered "Selected …"
    /// and changed nothing.</para>
    ///
    /// <para><b>Why TWO instances.</b> With a single registered instance the <c>single</c> auto-pair
    /// rung of <see cref="AccountInstances.Resolve"/> routes to it regardless of the selection, so a
    /// one-instance test cannot tell honoured-selection from accidental-routing. Both tests below
    /// therefore register two instances and deliberately select the one that is NOT most-recently
    /// active, which is the only arrangement in which the sticky rung and the MRU rung disagree.
    /// <b>Hence the <c>Task.Delay(50)</c> between the two registrations</b>: <c>Resolve</c> breaks a
    /// <c>LastActiveAt</c> tie by enumeration order rather than by registration order, and the Windows
    /// clock granularity is ~15.6 ms — so back-to-back registrations could share a timestamp and leave
    /// both tests nondeterministically unable to discriminate. Each test asserts the resulting MRU
    /// order explicitly rather than trusting it.</para>
    /// </summary>
    [Collection("McpPlugin.Server")]
    public sealed class SelectionRoutingOverHttpTests
    {
        const string Kid = "selection-routing-kid";
        const string Account = "acct-selection-routing";

        const string InstanceA = "instance-alpha";
        const string ProjectA = "AlphaProject";
        const string HashA = "aaaaaaaa1111222233334444555566667777888899990000aaaabbbbccccdddd";

        const string InstanceB = "instance-beta";
        const string ProjectB = "BetaProject";
        const string HashB = "bbbbbbbb1111222233334444555566667777888899990000aaaabbbbccccdddd";

        [Theory]
        [InlineData("/api/tools")]
        [InlineData("/p/aaaaaaaa/api/tools")]
        public async Task NativeTools_AdvertisedByMcp_AreCallableThroughRest(string prefix)
        {
            await using var host = await StartOAuthHostAsync();
            using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(120) };
            var sessionId = await host.InitializeAsync(client);
            // Empty account: discovery and listing must work without a connected plugin.
            using var catalog = await host.RestAsync(client, sessionId, prefix, null);
            catalog.StatusCode.ShouldBe(HttpStatusCode.OK);
            var catalogText = await catalog.Content.ReadAsStringAsync();
            var (mcpCatalog, _) = await host.PostAsync(client, sessionId, new
            {
                jsonrpc = "2.0", id = 98, method = "tools/list", @params = new { }
            });
            using var mcpCatalogDoc = JsonDocument.Parse(Unwrap(mcpCatalog));
            var names = mcpCatalogDoc.RootElement.GetProperty("result").GetProperty("tools")
                .EnumerateArray().Select(tool => tool.GetProperty("name").GetString()).ToArray();
            foreach (var name in new[] { ServerNativeTools.ListInstances, ServerNativeTools.SelectInstance, ServerNativeTools.EnrollPlugin })
            {
                catalogText.ShouldContain(name);
                names.ShouldContain(name);
            }
            using var empty = await host.RestAsync(client, sessionId, prefix + "/" + ServerNativeTools.ListInstances, new { });
            empty.StatusCode.ShouldBe(HttpStatusCode.OK);
            (await empty.Content.ReadAsStringAsync()).ShouldContain("enroll_engine_plugin");

            host.RegisterInstance(InstanceA, "unity", ProjectA, HashA, "MACHINE-A");
            host.RegisterInstance(InstanceB, "unity", ProjectB, HashB, "MACHINE-B");
            using var list = await host.RestAsync(client, sessionId, prefix + "/" + ServerNativeTools.ListInstances, new { });
            list.StatusCode.ShouldBe(HttpStatusCode.OK);
            (await list.Content.ReadAsStringAsync()).ShouldContain(InstanceA);
            using var select = await host.RestAsync(client, sessionId, prefix + "/" + ServerNativeTools.SelectInstance, new { instance_id = InstanceA });
            select.StatusCode.ShouldBe(HttpStatusCode.OK);
            (await select.Content.ReadAsStringAsync()).ShouldContain(InstanceA);
            // The same session selection is visible through the MCP transport.
            var mcpList = await host.CallToolAsync(client, sessionId, ServerNativeTools.ListInstances, new { });
            mcpList.IsError.ShouldBeFalse();
            mcpList.Text.Split('\n').Single(line => line.StartsWith("- " + InstanceA + ":", StringComparison.Ordinal))
                .ShouldContain("(selected)");
            using var enroll = await host.RestAsync(client, sessionId, prefix + "/" + ServerNativeTools.EnrollPlugin, new { engine = "unity" });
            enroll.StatusCode.ShouldBe(HttpStatusCode.OK);
            (await enroll.Content.ReadAsStringAsync()).ShouldContain("TEST-ENROLL-CODE");

            if (prefix.StartsWith("/p/", StringComparison.Ordinal))
            {
                using var sibling = await host.RestAsync(client, sessionId, prefix + "/" + ServerNativeTools.SelectInstance, new { instance_id = InstanceB });
                sibling.IsSuccessStatusCode.ShouldBeFalse("a pinned REST request must not select a sibling project");
            }
        }

        sealed class TestEnrollment : IEnrollmentClient
        {
            public Task<EnrollmentResult> CreateAsync(string engine, string bearer, CancellationToken cancellationToken = default)
                => Task.FromResult(EnrollmentResult.Ok("TEST-ENROLL-CODE"));
        }

        /// <summary>
        /// The regression: after <c>select_engine_instance</c> picks A, the NEXT tool call on the same
        /// MCP session is routed to A — even though B is the most-recently-active instance and would
        /// win the MRU rung.
        ///
        /// <para>The observed artifact is POSITIVE and is produced by the routing code itself:
        /// <see cref="AccountMcpStrategy.ResolveConnectionId"/> calls
        /// <see cref="AccountInstances.TouchByConnection"/> on the instance it resolved, so the
        /// resolved instance — and only the resolved instance — has its <c>LastActiveAt</c> moved
        /// forward by the proxied call. Asserting that A's timestamp ADVANCED (rather than asserting
        /// that B's did not) means a call that never reached routing at all cannot satisfy it.</para>
        /// </summary>
        [Fact]
        public async Task SelectedInstance_IsRoutedTo_OnSubsequentToolCall()
        {
            await using var host = await StartOAuthHostAsync();
            host.RegisterInstance(InstanceA, "unity", ProjectA, HashA, "MACHINE-A");
            await Task.Delay(50);
            host.RegisterInstance(InstanceB, "unity", ProjectB, HashB, "MACHINE-B");

            // Self-validating setup: with NO selection the account resolves to B (the MRU rung). If this
            // ever stops holding, the test below would pass for the wrong reason, so pin it here.
            host.ResolveWithoutSelection().ShouldBe(InstanceB,
                "setup precondition: B must be the most-recently-active instance, so that routing to A " +
                "can only be explained by the selection being honoured");

            using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(120) };
            var sessionId = await host.InitializeAsync(client);

            var select = await host.CallToolAsync(client, sessionId, ServerNativeTools.SelectInstance,
                new { instance_id = InstanceA });
            select.IsError.ShouldBeFalse($"select_engine_instance must succeed; got: {select.Text}");

            var beforeA = host.LastActiveAt(InstanceA);
            var beforeB = host.LastActiveAt(InstanceB);

            var proxied = await host.CallToolAsync(client, sessionId, "any_engine_tool", new { });

            // The call cannot succeed (no live SignalR plugin backs the registered connection ids), but
            // it MUST have got past resolution — an unresolved session short-circuits in ToolRouter.Call
            // with AgentActionableErrors.ForResolution(...) and never reaches ResolveConnectionId at all.
            // Assert the CONSTANT, never a hand-copied literal: that short-circuit can only emit
            // AccountEmpty or PinnedNoMatch, and list_engine_instances' own "No engine instances are
            // connected" wording appears in NEITHER — so a literal here would be unfalsifiable.
            proxied.Text.ShouldNotContain(AgentActionableErrors.AccountEmpty,
                Case.Sensitive, "the account has two live instances, so resolution must not fail");

            var afterA = host.LastActiveAt(InstanceA);
            var afterB = host.LastActiveAt(InstanceB);

            afterA.ShouldBeGreaterThan(beforeA,
                $"the selected instance {InstanceA} must be the one routing resolved, and routing bumps " +
                $"its LastActiveAt; A {beforeA:O} -> {afterA:O}, B {beforeB:O} -> {afterB:O}. " +
                $"Tool result was: {proxied.Text}");
            afterB.ShouldBe(beforeB,
                $"the unselected instance {InstanceB} must NOT have been routed to; " +
                $"B {beforeB:O} -> {afterB:O}");
        }

        /// <summary>
        /// The re-selection half: selecting B after A re-routes subsequent calls to B. A fix that
        /// merely cached the first selection (or that pinned the session to whatever it saw first)
        /// passes the test above and fails this one.
        /// </summary>
        [Fact]
        public async Task ReSelectingAnotherInstance_ReRoutesSubsequentToolCalls()
        {
            await using var host = await StartOAuthHostAsync();
            host.RegisterInstance(InstanceA, "unity", ProjectA, HashA, "MACHINE-A");
            await Task.Delay(50);
            host.RegisterInstance(InstanceB, "unity", ProjectB, HashB, "MACHINE-B");

            // Self-validating setup, exactly as in the test above: BOTH rounds below are only
            // discriminating while the instance being selected is NOT the one MRU would pick, so pin
            // that arrangement rather than inheriting it from registration order.
            host.ResolveWithoutSelection().ShouldBe(InstanceB,
                "round 1 precondition: B must be the most-recently-active instance, so that routing to " +
                "A can only be explained by the selection being honoured");

            using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(120) };
            var sessionId = await host.InitializeAsync(client);

            // Round 1 — select A (the non-MRU instance) and confirm routing follows it.
            var selectA = await host.CallToolAsync(client, sessionId, ServerNativeTools.SelectInstance,
                new { instance_id = InstanceA });
            selectA.IsError.ShouldBeFalse($"select_engine_instance(A) must succeed; got: {selectA.Text}");

            var beforeA = host.LastActiveAt(InstanceA);
            await host.CallToolAsync(client, sessionId, "any_engine_tool", new { });
            host.LastActiveAt(InstanceA).ShouldBeGreaterThan(beforeA,
                $"round 1: the call after selecting {InstanceA} must route to {InstanceA}");

            // Round 2 — switch the selection to B on the SAME session. Round 1's routed call moved A to
            // the front of the MRU order, so B is once again the instance MRU would NOT pick; assert
            // that before selecting it, or round 2 could pass with the sticky term ignored entirely.
            // (ResolveWithoutSelection passes selectedInstanceId: null, so it reports the MRU rung and
            // is unaffected by the selection already sitting in the store.)
            host.ResolveWithoutSelection().ShouldBe(InstanceA,
                "round 2 precondition: round 1's routed call made A most-recently-active, so selecting " +
                "B is again the non-MRU choice");

            var selectB = await host.CallToolAsync(client, sessionId, ServerNativeTools.SelectInstance,
                new { instance_id = InstanceB });
            selectB.IsError.ShouldBeFalse($"select_engine_instance(B) must succeed; got: {selectB.Text}");

            var beforeB2 = host.LastActiveAt(InstanceB);
            var beforeA2 = host.LastActiveAt(InstanceA);
            await host.CallToolAsync(client, sessionId, "any_engine_tool", new { });

            host.LastActiveAt(InstanceB).ShouldBeGreaterThan(beforeB2,
                $"round 2: after re-selecting {InstanceB} the call must route to {InstanceB}");
            host.LastActiveAt(InstanceA).ShouldBe(beforeA2,
                $"round 2: {InstanceA} is no longer selected and must not be routed to");
        }

        /// <summary>
        /// A session rehydrated by the migration store starts from a request that already carries its session id, so the
        /// selection of that moment must not be frozen into it: a later selection has to win, in the routing and in the list.
        /// </summary>
        [Fact]
        public async Task ReSelectingAfterRehydration_ReRoutes_AndTheListAgrees()
        {
            var migration = new RehydrateEverySession();
            await using var host = await StartOAuthHostAsync(migration);
            host.RegisterInstance(InstanceB, "unity", ProjectB, HashB, "MACHINE-B");
            await Task.Delay(50);
            host.RegisterInstance(InstanceA, "unity", ProjectA, HashA, "MACHINE-A");
            host.ResolveWithoutSelection().ShouldBe(InstanceA, "setup precondition: B is routed to only when its selection is honoured");

            using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(120) };
            var sessionId = await host.InitializeAsync(client);
            await host.CallToolAsync(client, sessionId, ServerNativeTools.SelectInstance, new { instance_id = InstanceA });

            await host.EvictSessionAsync(sessionId);
            var select = await host.CallToolAsync(client, sessionId, ServerNativeTools.SelectInstance, new { instance_id = InstanceB });
            select.IsError.ShouldBeFalse(select.Text);
            migration.Rehydrations.ShouldBe(1);

            var beforeB = host.LastActiveAt(InstanceB);
            await host.CallToolAsync(client, sessionId, "any_engine_tool", new { });
            host.LastActiveAt(InstanceB).ShouldBeGreaterThan(beforeB, "the call must be routed to the instance selected last");

            var list = await host.CallToolAsync(client, sessionId, ServerNativeTools.ListInstances, new { });
            list.Text.ShouldContain($"routing uses the selected instance {InstanceB}");
        }

        sealed class RehydrateEverySession : ISessionMigrationHandler
        {
            InitializeRequestParams? _initialize;

            public int Rehydrations { get; private set; }

            public ValueTask OnSessionInitializedAsync(HttpContext context, string sessionId, InitializeRequestParams initializeParams, CancellationToken cancellationToken)
            {
                _initialize = initializeParams;
                return default;
            }

            public ValueTask<InitializeRequestParams?> AllowSessionMigrationAsync(HttpContext context, string sessionId, CancellationToken cancellationToken)
            {
                Rehydrations++;
                return new ValueTask<InitializeRequestParams?>(_initialize);
            }
        }

        // ───────────────────────────── real loopback oauth host ─────────────────────────────

        /// <summary>
        /// Builds the REAL oauth server wiring on a loopback port. Hermetic: the JWKS provider is
        /// replaced with an in-memory key, so no authorization server is contacted. Modelled on
        /// <see cref="AmbientSessionIdOverHttpTests"/>, the cheapest real-session harness in this suite.
        /// </summary>
        static async Task<OAuthHost> StartOAuthHostAsync(ISessionMigrationHandler? migration = null)
        {
            var port = FreeLoopbackPort();
            const string issuer = "https://as.example";              // never fetched: the JWKS provider is replaced below
            var publicUrl = $"http://127.0.0.1:{port}/mcp";

            var key = TestJwt.CreateKey();

            var dataArguments = new DataArguments(new[]
            {
                $"port={port}",
                "client-transport=streamableHttp",
                "auth=oauth",
                $"auth-issuer={issuer}",
                $"public-url={publicUrl}",
                // Defensive only — it is NOT what bounds these tests. The proxied probe call cannot be
                // answered (no live plugin behind the registered connection ids), but the invoke fails
                // immediately rather than pending, so ClientUtils' per-attempt wait is never entered.
                // Do not reach for this value to speed the suite up; it will not move.
                // Routing — the thing under test — has already happened on the first attempt.
                "plugin-timeout=200",
            });

            var builder = WebApplication.CreateBuilder();
            builder.Logging.ClearProviders();
            builder.Services
                .WithMcpServer(dataArguments)
                .WithMcpPluginServer(dataArguments);

            // Hermetic: serve the signing key from memory instead of fetching the AS over HTTP.
            // Registered AFTER the production wiring so this singleton is the resolved one.
            builder.Services.AddSingleton<IJwksKeyProvider>(new FakeJwksKeyProvider().Add(Kid, key));
            builder.Services.AddSingleton<IEnrollmentClient>(new TestEnrollment());
            if (migration != null)
                builder.Services.AddSingleton(migration);

            var app = builder.Build();
            app.Urls.Add($"http://127.0.0.1:{port}");
            app.UseMcpPluginServer(dataArguments);
            await app.StartAsync();

            var token = TestJwt.SignEs256(key, Kid, TestJwt.Claims(
                issuer, publicUrl, DateTimeOffset.UtcNow.AddHours(1),
                sub: Account, scope: ConnectionIdentity.ScopeAgent));

            return new OAuthHost(app, $"http://127.0.0.1:{port}", token, key);
        }

        sealed class OAuthHost : IAsyncDisposable
        {
            readonly WebApplication _app;
            readonly ECDsa _key;
            readonly string _baseUrl;
            readonly string _token;

            public OAuthHost(WebApplication app, string baseUrl, string token, ECDsa key)
            {
                _app = app;
                _baseUrl = baseUrl;
                _token = token;
                _key = key;
            }

            public async Task<HttpResponseMessage> RestAsync(HttpClient client, string sessionId, string route, object? arguments)
            {
                using var request = new HttpRequestMessage(arguments == null ? HttpMethod.Get : HttpMethod.Post, _baseUrl + route);
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
                request.Headers.TryAddWithoutValidation("Mcp-Session-Id", sessionId);
                if (arguments != null)
                    request.Content = new StringContent(JsonSerializer.Serialize(arguments), Encoding.UTF8, "application/json");
                return await client.SendAsync(request);
            }

            AccountMcpStrategy Strategy
            {
                get
                {
                    var strategy = _app.Services.GetRequiredService<IMcpConnectionStrategy>() as AccountMcpStrategy;
                    strategy.ShouldNotBeNull("oauth mode must resolve the AccountMcpStrategy");
                    return strategy!;
                }
            }

            /// <summary>
            /// Registers a plugin instance exactly as <c>McpServerHub</c> does in oauth mode. Distinct
            /// project hash + machine per instance so the registry's dedup key (path, engine, machine)
            /// keeps both alive — identical metadata would silently evict the first.
            /// </summary>
            public void RegisterInstance(string instanceId, string engine, string projectName, string projectPathHash, string machineName)
            {
                var identity = ConnectionIdentity.Create(Account, ConnectionIdentity.ScopePlugin);
                identity.ShouldNotBeNull();
                Strategy.RegisterInstance(
                    identity!,
                    new PluginInstanceMetadata(instanceId, engine, projectName, projectPathHash, machineName),
                    connectionId: "conn-" + instanceId,
                    logger: NullLogger.Instance);
            }

            /// <summary>Drops the session from the MCP SDK, as its idle timeout does.</summary>
            public async Task EvictSessionAsync(string sessionId)
            {
                var eviction = _app.Services.GetRequiredService<IMcpSdkSessionEvictor>().Evict(sessionId);
                eviction.Outcome.ShouldBe(SdkEvictionOutcome.Evicted);
                await eviction.DisposeCompletion;
            }

            /// <summary>The instance an unpinned, unselected session of this account resolves to (the MRU rung).</summary>
            public string? ResolveWithoutSelection()
                => Strategy.Instances.Resolve(Account, projectPin: null, selectedInstanceId: null).Instance?.InstanceId;

            /// <summary>The registry's live activity stamp for an instance — bumped by routing, and by nothing else here.</summary>
            public DateTimeOffset LastActiveAt(string instanceId)
                => Strategy.Instances.GetInstances(Account)
                    .First(i => string.Equals(i.InstanceId, instanceId, StringComparison.Ordinal))
                    .LastActiveAt;

            /// <summary>Runs the MCP handshake and returns the server-issued <c>Mcp-Session-Id</c>.</summary>
            public async Task<string> InitializeAsync(HttpClient client)
            {
                var (_, sessionId) = await PostAsync(client, null, new
                {
                    jsonrpc = "2.0",
                    id = 1,
                    method = "initialize",
                    @params = new
                    {
                        protocolVersion = "2024-11-05",
                        capabilities = new { },
                        clientInfo = new { name = "selection-routing-test", version = "1.0.0" }
                    }
                });
                sessionId.ShouldNotBeNullOrEmpty("the server must mint an Mcp-Session-Id on initialize");
                await PostAsync(client, sessionId, new { jsonrpc = "2.0", method = "notifications/initialized" });
                return sessionId!;
            }

            public async Task<(bool IsError, string Text)> CallToolAsync(HttpClient client, string sessionId, string toolName, object arguments)
            {
                var (body, _) = await PostAsync(client, sessionId, new
                {
                    jsonrpc = "2.0",
                    id = 99,
                    method = "tools/call",
                    @params = new { name = toolName, arguments }
                });
                return ReadToolResult(body);
            }

            public async Task<(string Body, string? SessionId)> PostAsync(HttpClient client, string? sessionId, object payload)
            {
                using var request = new HttpRequestMessage(HttpMethod.Post, _baseUrl + "/mcp");
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
                request.Headers.Accept.ParseAdd("application/json");
                request.Headers.Accept.ParseAdd("text/event-stream");
                if (!string.IsNullOrEmpty(sessionId))
                    request.Headers.TryAddWithoutValidation("Mcp-Session-Id", sessionId);
                request.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");

                using var response = await client.SendAsync(request);
                var body = await response.Content.ReadAsStringAsync();
                // Assert SUCCESS, not merely "not 401": a routing or wiring regression answering 404 /
                // 405 / 500 would otherwise resurface as a JsonDocument.Parse failure in ReadToolResult,
                // which reads as a broken harness rather than as the regression it is.
                // (notifications/initialized answers 202, so this cannot be pinned to 200.)
                response.IsSuccessStatusCode.ShouldBeTrue(
                    $"POST /mcp must succeed with the agent token; status {(int)response.StatusCode} {response.StatusCode}, body: {body}");
                var issued = response.Headers.TryGetValues("Mcp-Session-Id", out var values) ? values.FirstOrDefault() : null;
                return (body, issued);
            }

            public async ValueTask DisposeAsync()
            {
                await _app.StopAsync();
                await _app.DisposeAsync();
                _key.Dispose();
            }
        }

        // ───────────────────────────── helpers ─────────────────────────────

        static int FreeLoopbackPort()
        {
            var probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            var port = ((IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();
            return port;
        }

        /// <summary>The streamable-HTTP reply is an SSE frame; pull the JSON out of its data: lines.</summary>
        static string Unwrap(string body)
        {
            if (!body.Contains("data:", StringComparison.Ordinal))
                return body;
            var sb = new StringBuilder();
            foreach (var line in body.Split('\n'))
            {
                var trimmed = line.TrimEnd('\r');
                if (trimmed.StartsWith("data:", StringComparison.Ordinal))
                    sb.Append(trimmed.Substring(5).Trim());
            }
            return sb.Length > 0 ? sb.ToString() : body;
        }

        static (bool IsError, string Text) ReadToolResult(string rawBody)
        {
            var body = Unwrap(rawBody);
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            if (root.TryGetProperty("error", out var error))
                return (true, "JSON-RPC error: " + error.ToString());

            var result = root.GetProperty("result");
            var isError = result.TryGetProperty("isError", out var flag) && flag.ValueKind == JsonValueKind.True;
            var texts = new List<string>();
            if (result.TryGetProperty("content", out var content) && content.ValueKind == JsonValueKind.Array)
            {
                foreach (var block in content.EnumerateArray())
                {
                    if (block.TryGetProperty("text", out var text))
                        texts.Add(text.GetString() ?? string.Empty);
                }
            }
            return (isError, string.Join("\n", texts));
        }
    }
}
