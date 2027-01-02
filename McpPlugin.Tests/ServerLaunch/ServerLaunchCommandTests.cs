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
using System.Diagnostics;
using System.Linq;
using com.IvanMurzak.McpPlugin.Common;
using Shouldly;
using Xunit;
using static com.IvanMurzak.McpPlugin.Common.Consts.MCP.Server;

namespace com.IvanMurzak.McpPlugin.ServerLaunch.Tests
{
    /// <summary>The launch that keeps the key out of the command line (<see cref="ServerLaunchArguments.BuildCommand"/>).</summary>
    public class ServerLaunchCommandTests
    {
        const string Key = "the-secret";

        static ServerLaunchCommand TokenCommand(int? ownerProcessId = null) => ServerLaunchArguments.BuildCommand(
            port: 9000, pluginTimeoutMs: 10000, clientTransport: TransportMethod.streamableHttp,
            authOption: AuthOption.token, token: Key, ownerProcessId: ownerProcessId);

        [Fact]
        public void Token_IsInTheEnvironment_NotInTheArguments()
        {
            var command = TokenCommand();

            command.Environment.Single().Key.ShouldBe("MCP_PLUGIN_TOKEN");
            command.Environment.Single().Value.ShouldBe(Key);
            command.CommandLine.ShouldBe("port=9000 plugin-timeout=10000 client-transport=streamableHttp auth=token");
            command.ToString()!.ShouldNotContain(Key);
        }

        [Fact]
        public void Arguments_AreThoseOfBuild_WithoutTheToken()
        {
            var old = ServerLaunchArguments.Build(9000, 10000, TransportMethod.streamableHttp, AuthOption.token, Key);

            old.ShouldBe(TokenCommand().Arguments.Append("token=" + Key));
        }

        [Fact]
        public void None_And_OAuth_AreTheArgumentsOfBuild_WithNoEnvironment()
        {
            var none = ServerLaunchArguments.BuildCommand(1, 2, TransportMethod.stdio, AuthOption.none, token: Key);
            none.Arguments.ShouldBe(ServerLaunchArguments.Build(1, 2, TransportMethod.stdio, AuthOption.none));
            none.Environment.ShouldBeEmpty();

            var oauth = ServerLaunchArguments.BuildCommand(1, 2, TransportMethod.streamableHttp, AuthOption.oauth, null, "https://as", "http://rs");
            oauth.Arguments.ShouldBe(ServerLaunchArguments.Build(1, 2, TransportMethod.streamableHttp, AuthOption.oauth, null, "https://as", "http://rs"));
            oauth.Environment.ShouldBeEmpty();
        }

        [Fact]
        public void Owner_IsAnArgument()
            => TokenCommand(ownerProcessId: 42).Arguments.ShouldBe(TokenCommand().Arguments.Append("owner-pid=42"));

        [Fact]
        public void Invalid_Throws()
        {
            Should.Throw<ArgumentException>(() => ServerLaunchArguments.BuildCommand(1, 2, TransportMethod.stdio, AuthOption.token, token: " "));
            Should.Throw<ArgumentException>(() => ServerLaunchArguments.BuildCommand(1, 2, TransportMethod.stdio, AuthOption.oauth));
            Should.Throw<ArgumentOutOfRangeException>(() => TokenCommand(ownerProcessId: 0));
        }

        [Fact]
        public void ApplyEnvironment_SetsTheChildOnly()
        {
            var before = Environment.GetEnvironmentVariable(Env.Token);
            var startInfo = new ProcessStartInfo("server") { UseShellExecute = true };

            TokenCommand().ApplyEnvironment(startInfo);

            startInfo.UseShellExecute.ShouldBeFalse();
            startInfo.Environment[Env.Token].ShouldBe(Key);
            Environment.GetEnvironmentVariable(Env.Token).ShouldBe(before);
        }
    }
}
