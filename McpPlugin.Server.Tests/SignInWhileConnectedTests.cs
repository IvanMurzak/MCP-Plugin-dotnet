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
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using com.IvanMurzak.McpPlugin.AgentConfig;
using com.IvanMurzak.McpPlugin.Common;
using com.IvanMurzak.McpPlugin.Common.Model;
using com.IvanMurzak.McpPlugin.Server.Tests.Infrastructure;
using com.IvanMurzak.McpPlugin.Server.Webhooks.Services;
using com.IvanMurzak.ReflectorNet;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using R3;
using Shouldly;
using Xunit;
using Version = com.IvanMurzak.McpPlugin.Common.Version;

namespace com.IvanMurzak.McpPlugin.Server.Tests
{
    /// <summary>
    /// DEV-849 over the real transport: a real plugin connected to a real <c>oauth</c> server BEFORE the machine
    /// signs in. With only a credential callback wired, as every engine plugin does, it must follow the sign-in and
    /// an account change, on both kinds of server: a local one keeps such a connection open and unregistered without
    /// a word, the hosted one has an authorization webhook that denies it, and the plugin stops reconnecting.
    /// </summary>
    [Collection("McpPlugin.Server")]
    public sealed class SignInWhileConnectedTests
    {
        /// <summary>What the hosted backend answers: a plugin without a token is not allowed.</summary>
        sealed class DenyWithoutToken : IAuthorizationWebhookService
        {
            public Task<bool> AuthorizeAiAgentAsync(string connectionId, string? bearerToken, string? remoteIpAddress,
                string? userAgent, string? requestPath, CancellationToken cancellationToken = default) => Task.FromResult(true);
            public Task<bool> AuthorizePluginAsync(string connectionId, string? bearerToken, string? clientName, string? clientVersion,
                CancellationToken cancellationToken = default, string? remoteIpAddress = null, string? userAgent = null, string? requestPath = null)
                => Task.FromResult(!string.IsNullOrEmpty(bearerToken));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task PluginConnectedBeforeSignIn_ServesTheAccount_AndFollowsAnAccountChange(bool serverDeniesAnonymous)
        {
            await using var bed = await Bed.StartAsync(serverDeniesAnonymous);
            if (serverDeniesAnonymous)
                await Until(() => Task.FromResult(bed.Rejections > 0 && !bed.Plugin.KeepConnected.CurrentValue), "the server must deny the signed-out plugin");
            else
                await Until(() => Task.FromResult(bed.Plugin.VersionHandshakeStatus?.Compatible == true), "the signed-out plugin must connect");
            (await bed.ToolAnswers("account-a")).ShouldBeFalse("nobody signed in: the connection belongs to no account");

            bed.SignIn("account-a");
            await Until(() => bed.ToolAnswers("account-a"), "the plugin must reconnect with the sign-in");
            (await bed.ToolAnswers("account-b")).ShouldBeFalse();

            var stops = bed.Stops;
            bed.SignIn("account-b");
            await Until(() => bed.ToolAnswers("account-b"), "the open plugin must reconnect with the new account");
            (await bed.ToolAnswers("account-a")).ShouldBeFalse("the previous account must no longer reach the plugin");
            bed.Stops.ShouldBe(stops, "a credential reconnect is not the consumer's stop");
            bed.Plugin.KeepConnected.CurrentValue.ShouldBeTrue();
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task PluginTheUserDisconnected_StaysDisconnected_AfterASignIn(bool serverDeniesAnonymous)
        {
            await using var bed = await Bed.StartAsync(serverDeniesAnonymous);
            if (serverDeniesAnonymous)
                await Until(() => Task.FromResult(bed.Rejections > 0), "the server must deny the signed-out plugin");
            await bed.Plugin.Disconnect();

            bed.SignIn("account-a");
            await Until(() => Task.FromResult(bed.Credentials.IsSignedIn), "the provider must see the sign-in");
            await Task.Delay(ConnectionManager.DefaultCredentialCheckPeriod + TimeSpan.FromSeconds(2));
            bed.Plugin.KeepConnected.CurrentValue.ShouldBeFalse();
            bed.Plugin.ConnectionState.CurrentValue.ShouldBe(HubConnectionState.Disconnected);
        }

        /// <summary>
        /// A sign-in inside the connect cycle's stability window (3 s after the transport starts): the watch must wait
        /// for the cycle, which would take its stop for a refusal by the server, and must still be there afterwards.
        /// </summary>
        [Fact]
        public async Task SignInDuringTheStabilityWindow_IsFollowedOnce_AndSoIsTheNextChange()
        {
            await using var bed = await Bed.StartAsync(serverDeniesAnonymous: false, connect: false);
            await using var services = bed.ConnectionServices();
            await using var connection = bed.Connection(services, NullLogger.Instance);
            var hubs = 0;
            using var hubWatch = connection.HubConnection.Subscribe(hub => { if (hub != null) Interlocked.Increment(ref hubs); });

            var connect = connection.Connect(CancellationToken.None);
            await Until(() => Task.FromResult(connection.HubConnection.CurrentValue?.State == HubConnectionState.Connected), "the transport must start");
            bed.SignIn("account-a");
            (await connect).ShouldBeTrue("the running cycle must end as connected");

            await Until(() => Task.FromResult(hubs == 2 && connection.HubConnection.CurrentValue?.State == HubConnectionState.Connected), "the sign-in must be followed");
            await Task.Delay(TimeSpan.FromSeconds(4));
            hubs.ShouldBe(2, "one sign-in is one reconnect");

            bed.SignIn("account-b");
            await Until(() => Task.FromResult(hubs == 3 && connection.HubConnection.CurrentValue?.State == HubConnectionState.Connected), "the next change must be followed too");
        }

        /// <summary>
        /// The hub answers a denial with its own Disconnect and then the rejection signal. The consumer's Disconnect may
        /// fall in between, or right after the watch decided to connect: it stands in both cases.
        /// </summary>
        [Theory]
        [InlineData(false, false, true)]
        [InlineData(true, false, false)]
        [InlineData(false, true, false)]
        public async Task ConsumersDisconnectDuringTheDenial_Stands(bool disconnectBeforeTheSignal, bool disconnectAsTheWatchActs, bool reconnects)
        {
            await using var bed = await Bed.StartAsync(serverDeniesAnonymous: false, connect: false);
            await using var services = bed.ConnectionServices();
            var logger = new CallbackLogger();
            await using var connection = bed.Connection(services, logger);
            var acted = 0;
            logger.OnMessage = message =>
            {
                if (!message.Contains("sign-in on this machine changed"))
                    return;
                Interlocked.Increment(ref acted);
                if (disconnectAsTheWatchActs)
                    connection.Disconnect().GetAwaiter().GetResult();
            };
            (await connection.Connect(CancellationToken.None)).ShouldBeTrue();

            async Task HubDisconnects()
            {
                ConnectionManager.HandlingForceDisconnect.Value = true;
                await connection.Disconnect();
            }
            await HubDisconnects();
            if (disconnectBeforeTheSignal)
                await connection.Disconnect();
            connection.NotifyAuthorizationRejected();
            bed.SignIn("account-a");

            if (reconnects)
            {
                await Until(() => Task.FromResult(connection.HubConnection.CurrentValue?.State == HubConnectionState.Connected), "the sign-in must be followed");
                return;
            }
            if (disconnectAsTheWatchActs)
                await Until(() => Task.FromResult(Volatile.Read(ref acted) == 1), "the watch must act");
            await Task.Delay(TimeSpan.FromSeconds(3));
            connection.KeepConnected.CurrentValue.ShouldBeFalse();
            connection.HubConnection.CurrentValue.ShouldBeNull();
        }

        sealed class CallbackLogger : ILogger
        {
            public Action<string> OnMessage = _ => { };
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
            public bool IsEnabled(LogLevel logLevel) => true;
            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
                => OnMessage(formatter(state, exception));
        }

        static async Task Until(Func<Task<bool>> condition, string because)
        {
            var until = DateTime.UtcNow + TimeSpan.FromSeconds(40);
            while (!await condition())
            {
                (DateTime.UtcNow < until).ShouldBeTrue(because);
                await Task.Delay(200);
            }
        }

        /// <summary>The server, the machine's credential store and a signed-out plugin that asked to connect.</summary>
        sealed class Bed : IAsyncDisposable
        {
            readonly OAuthMcpHost _host;
            readonly HttpClient _client;
            readonly string _root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "mcpplugin-signin-" + Guid.NewGuid().ToString("N"))).FullName;
            readonly IDisposable _subscriptions;

            public PluginCredentialProvider Credentials { get; }
            public IMcpPlugin Plugin { get; }
            public int Stops, Rejections;

            Bed(OAuthMcpHost host)
            {
                _host = host;
                _client = new HttpClient { BaseAddress = new Uri(host.BaseUrl) };
                Credentials = new PluginCredentialProvider(new MachineCredentialStore(_root), storeWatchPeriod: TimeSpan.FromMilliseconds(200));
                Plugin = new McpPluginBuilder(new Version { Api = Consts.ApiVersion, Plugin = "0.0.0-test", Environment = "test-engine" })
                    .WithConfig(config =>
                    {
                        config.Host = host.BaseUrl;
                        config.ProjectRootPath = _root;
                        config.GenerateSkillFiles = false;
                        config.CredentialProvider = Credentials.AsAccessTokenProvider();
                    })
                    .AddTool("hello", new ProxyTool("hello", null, "Says hi.", null, null, null, null, null, null, null, null,
                        (requestId, arguments, cancellationToken) => Task.FromResult(ResponseCallTool.Success("hi there"))))
                    .Build(new Reflector());
                _subscriptions = Disposable.Combine(
                    ((IConnectionRecovery)Plugin).OnDisconnectRequested.Subscribe(_ => Interlocked.Increment(ref Stops)),
                    Plugin.OnAuthorizationRejected.Subscribe(_ => Interlocked.Increment(ref Rejections)));
            }

            public ServiceProvider ConnectionServices() => new ServiceCollection().Configure<ConnectionConfig>(config =>
            {
                config.Host = _host.BaseUrl;
                config.CredentialProvider = Credentials.AsAccessTokenProvider();
            }).BuildServiceProvider();

            public ConnectionManager Connection(IServiceProvider services, ILogger logger)
                => new ConnectionManager(logger, new Version(), Consts.Hub.RemoteApp,
                    new HubConnectionProvider(NullLogger<HubConnection>.Instance, new Reflector(), services))
                {
                    CredentialCheckPeriod = TimeSpan.FromMilliseconds(100)
                };

            public static async Task<Bed> StartAsync(bool serverDeniesAnonymous, bool connect = true)
            {
                var bed = new Bed(await OAuthMcpHost.StartAsync(
                    services =>
                    {
                        if (serverDeniesAnonymous)
                            services.AddSingleton<IAuthorizationWebhookService>(new DenyWithoutToken());
                    },
                    extraArgs: new[] { "plugin-reconnect-grace-seconds=0", "plugin-reconnect-wait-seconds=1" }));
                if (connect)
                    await bed.Plugin.Connect(CancellationToken.None);
                return bed;
            }

            public async Task<bool> ToolAnswers(string account)
            {
                using var request = new HttpRequestMessage(HttpMethod.Post, "/api/tools/hello");
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _host.TokenForAccount(account));
                request.Content = new StringContent("{}", Encoding.UTF8, "application/json");
                using var response = await _client.SendAsync(request);
                return response.IsSuccessStatusCode && (await response.Content.ReadAsStringAsync()).Contains("hi there");
            }

            public void SignIn(string account) => new MachineCredentialStore(_root).Write(new MachineCredentials
            {
                Subject = account,
                Families = new MachineCredentialFamilies
                {
                    Plugin = new MachineCredentialFamily
                    {
                        AccessToken = _host.TokenForAccount(account, "mcp:plugin"),
                        RefreshToken = "unused",
                        ExpiresAt = DateTimeOffset.UtcNow.AddHours(1),
                    },
                },
            });

            public async ValueTask DisposeAsync()
            {
                _subscriptions.Dispose();
                await Plugin.Disconnect();
                Plugin.Dispose();
                Credentials.Dispose();
                _client.Dispose();
                await _host.DisposeAsync();
                try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
            }
        }
    }
}
