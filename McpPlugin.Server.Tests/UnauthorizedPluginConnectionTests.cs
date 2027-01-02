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
using System.Threading.Tasks;
using com.IvanMurzak.McpPlugin.Common.Hub.Client;
using com.IvanMurzak.McpPlugin.Server.Auth;
using com.IvanMurzak.McpPlugin.Server.Tests.Infrastructure;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using R3;
using Shouldly;
using Xunit;

namespace com.IvanMurzak.McpPlugin.Server.Tests
{
    /// <summary>
    /// What a plugin connection without a valid credential gets from a real host, when the client does not
    /// cooperate (<see cref="RawHubClient"/>).
    /// </summary>
    [Collection("McpPlugin.Server")]
    public sealed class UnauthorizedPluginConnectionTests
    {
        static readonly string Key = Guid.NewGuid().ToString("N");
        static readonly string[] AllMethods = RawHubClient.EveryMethod.Select(call => call.Method).ToArray();

        [Fact]
        public void TheRawClientKnowsEveryHubMethod()
            => typeof(McpServerHub).GetMethods()
                .Where(m => m.DeclaringType == typeof(McpServerHub) && m.GetBaseDefinition() == m && !m.IsSpecialName)
                .Select(m => m.Name).Distinct().ShouldBe(AllMethods, ignoreOrder: true);

        [Theory]
        [InlineData(null)]
        [InlineData("wrong-key")]
        public async Task TokenMode_ClosesTheConnection_AndRunsNoMethod(string? key)
        {
            await using var app = await StartTokenHostAsync();
            var toolUpdates = 0;
            using var subscription = app.Services.GetRequiredService<HubEventToolsChange>().Subscribe(_ => toolUpdates++);

            using var client = await RawHubClient.ConnectAndCallEveryMethodAsync(app.BaseUrl, key);
            await client.ReadAsync(TimeSpan.FromSeconds(10));

            client.ClosedByServer.ShouldBeTrue();
            client.ForceDisconnectReasons.ShouldHaveSingleItem()!.ShouldContain("token"); // what clients take for an auth failure
            client.MethodsRun.ShouldBeEmpty();
            toolUpdates.ShouldBe(0);
        }

        [Fact]
        public async Task TokenMode_RightKey_StaysOpen_AndRunsEveryMethod()
        {
            await using var app = await StartTokenHostAsync();
            var toolUpdates = 0;
            using var subscription = app.Services.GetRequiredService<HubEventToolsChange>().Subscribe(_ => toolUpdates++);

            using var client = await RawHubClient.ConnectAndCallEveryMethodAsync(app.BaseUrl, Key);
            await client.ReadAsync(TimeSpan.FromSeconds(10), untilAnswered: true);

            client.ClosedByServer.ShouldBeFalse();
            client.MethodsRun.ShouldBe(AllMethods, ignoreOrder: true);
            toolUpdates.ShouldBe(1);
        }

        /// <summary>The gate itself, without the close that normally comes first.</summary>
        [Theory]
        [InlineData(nameof(HubAccess.Full), true, true)]
        [InlineData(nameof(HubAccess.WithoutAccount), true, false)]
        [InlineData(nameof(HubAccess.Rejected), false, false)]
        public async Task Filter_RunsWhatTheAccessAllows(string access, bool handshakeRuns, bool notificationRuns)
        {
            var context = new Mock<HubCallerContext>();
            context.Setup(c => c.Items).Returns(new Dictionary<object, object?>());
            HubConnectionGate.SetAccess(context.Object, Enum.Parse<HubAccess>(access));
            using var services = new ServiceCollection().BuildServiceProvider();

            async Task<bool> Runs(string method)
            {
                var ran = false;
                var invocation = new HubInvocationContext(context.Object, services, Mock.Of<Hub>(), typeof(McpServerHub).GetMethod(method)!, Array.Empty<object?>());
                await new HubConnectionGateFilter().InvokeMethodAsync(invocation, _ => { ran = true; return default; });
                return ran;
            }

            (await Runs(nameof(McpServerHub.PerformVersionHandshake))).ShouldBe(handshakeRuns);
            (await Runs(nameof(McpServerHub.NotifyToolRequestCompleted))).ShouldBe(notificationRuns);
        }

        /// <summary>A replaced editor is only asked to leave: that is not a refusal, and closing it is not this gate's business.</summary>
        [Fact]
        public async Task TokenMode_AReplacedEditor_IsAskedToLeave_NotClosed()
        {
            await using var app = await StartTokenHostAsync();
            using var older = await RawHubClient.ConnectAndCallEveryMethodAsync(app.BaseUrl, Key);
            await older.ReadAsync(TimeSpan.FromSeconds(10), untilAnswered: true);
            using var newer = await RawHubClient.ConnectAndCallEveryMethodAsync(app.BaseUrl, Key);
            await newer.ReadAsync(TimeSpan.FromSeconds(10), untilAnswered: true);

            await older.ReadAsync(BaseHub<IClientMcpRpc>.ForceDisconnectFlushTime * 4);

            older.ForceDisconnectReasons.ShouldHaveSingleItem()!.ShouldContain("replaced this one");
            older.ClosedByServer.ShouldBeFalse();
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task OAuthMode_StaysOpen_AndRunsOnlyTheReadingMethods(bool withRejectedToken)
        {
            await using var host = await OAuthMcpHost.StartAsync();
            var toolUpdates = 0;
            using var subscription = host.Services.GetRequiredService<HubEventToolsChange>().Subscribe(_ => toolUpdates++);

            // An agent token is valid but must not register a plugin.
            var token = withRejectedToken ? host.TokenForAccount("acct") : null;
            using var client = await RawHubClient.ConnectAndCallEveryMethodAsync(host.BaseUrl, token);
            await client.ReadAsync(TimeSpan.FromSeconds(10), untilAnswered: true);

            client.Answers.ShouldBe(AllMethods.Length);
            client.MethodsRun.ShouldBe(new[]
            {
                nameof(McpServerHub.PerformVersionHandshake), nameof(McpServerHub.GetMcpClientData), nameof(McpServerHub.GetMcpServerData)
            }, ignoreOrder: true);
            client.ClosedByServer.ShouldBeFalse();
            client.ForceDisconnectReasons.ShouldBeEmpty();
            toolUpdates.ShouldBe(0);
        }

        [Fact]
        public async Task OAuthMode_PluginToken_RunsEveryMethod()
        {
            await using var host = await OAuthMcpHost.StartAsync();

            using var client = await RawHubClient.ConnectAndCallEveryMethodAsync(host.BaseUrl,
                host.TokenForAccount("acct", ConnectionIdentity.ScopePlugin));
            await client.ReadAsync(TimeSpan.FromSeconds(10), untilAnswered: true);

            client.MethodsRun.ShouldBe(AllMethods, ignoreOrder: true);
        }

        /// <summary>The last argument of a name wins, so this is the same host in token mode.</summary>
        static Task<NoneAuthMcpHost> StartTokenHostAsync() => NoneAuthMcpHost.StartAsync(null, "auth=token", "token=" + Key);
    }
}
