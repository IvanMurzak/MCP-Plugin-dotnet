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
using com.IvanMurzak.ReflectorNet;
using R3;
using Shouldly;
using Xunit;
using Version = com.IvanMurzak.McpPlugin.Common.Version;

namespace com.IvanMurzak.McpPlugin.Server.Tests
{
    /// <summary>
    /// DEV-841 over the real transport: a real plugin connected to a real <c>oauth</c> server BEFORE the machine
    /// signs in. The server keeps such a connection open and unregistered without telling the plugin. With only a
    /// credential callback wired, as every engine plugin does, it must follow the sign-in and an account change.
    /// </summary>
    [Collection("McpPlugin.Server")]
    public sealed class SignInWhileConnectedTests
    {
        [Fact]
        public async Task PluginConnectedBeforeSignIn_ServesTheAccount_AndFollowsAnAccountChange()
        {
            await using var host = await OAuthMcpHost.StartAsync(extraArgs: new[] { "plugin-reconnect-grace-seconds=0", "plugin-reconnect-wait-seconds=1" });
            var root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "mcpplugin-signin-" + Guid.NewGuid().ToString("N"))).FullName;
            using var client = new HttpClient { BaseAddress = new Uri(host.BaseUrl) };

            async Task<bool> ToolAnswers(string account)
            {
                using var request = new HttpRequestMessage(HttpMethod.Post, "/api/tools/hello");
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", host.TokenForAccount(account));
                request.Content = new StringContent("{}", Encoding.UTF8, "application/json");
                using var response = await client.SendAsync(request);
                return response.IsSuccessStatusCode && (await response.Content.ReadAsStringAsync()).Contains("hi there");
            }

            void SignIn(string account) => new MachineCredentialStore(root).Write(new MachineCredentials
            {
                Subject = account,
                Families = new MachineCredentialFamilies
                {
                    Plugin = new MachineCredentialFamily
                    {
                        AccessToken = host.TokenForAccount(account, "mcp:plugin"),
                        RefreshToken = "unused",
                        ExpiresAt = DateTimeOffset.UtcNow.AddHours(1),
                    },
                },
            });

            static async Task Until(Func<Task<bool>> condition, string because)
            {
                var until = DateTime.UtcNow + TimeSpan.FromSeconds(40);
                while (!await condition())
                {
                    (DateTime.UtcNow < until).ShouldBeTrue(because);
                    await Task.Delay(200);
                }
            }

            using var credentials = new PluginCredentialProvider(new MachineCredentialStore(root), storeWatchPeriod: TimeSpan.FromMilliseconds(200));
            using var plugin = new McpPluginBuilder(new Version { Api = Consts.ApiVersion, Plugin = "0.0.0-test", Environment = "test-engine" })
                .WithConfig(config =>
                {
                    config.Host = host.BaseUrl;
                    config.ProjectRootPath = root;
                    config.GenerateSkillFiles = false;
                    config.CredentialProvider = credentials.AsAccessTokenProvider();
                })
                .AddTool("hello", new ProxyTool("hello", null, "Says hi.", null, null, null, null, null, null, null, null,
                    (requestId, arguments, cancellationToken) => Task.FromResult(ResponseCallTool.Success("hi there"))))
                .Build(new Reflector());
            var stops = 0;
            using var stopWatch = ((IConnectionRecovery)plugin).OnDisconnectRequested.Subscribe(_ => stops++);
            try
            {
                await plugin.Connect(CancellationToken.None);
                await Until(() => Task.FromResult(plugin.VersionHandshakeStatus?.Compatible == true), "the signed-out plugin must connect");
                (await ToolAnswers("account-a")).ShouldBeFalse("nobody signed in: the connection belongs to no account");

                SignIn("account-a");
                await Until(() => ToolAnswers("account-a"), "the open plugin must reconnect with the sign-in");
                (await ToolAnswers("account-b")).ShouldBeFalse();

                SignIn("account-b");
                await Until(() => ToolAnswers("account-b"), "the open plugin must reconnect with the new account");
                (await ToolAnswers("account-a")).ShouldBeFalse("the previous account must no longer reach the plugin");
                stops.ShouldBe(0, "a credential reconnect is not the consumer's stop");
                plugin.KeepConnected.CurrentValue.ShouldBeTrue();
            }
            finally
            {
                await plugin.Disconnect();
                try { Directory.Delete(root, recursive: true); } catch (IOException) { }
            }
        }
    }
}
