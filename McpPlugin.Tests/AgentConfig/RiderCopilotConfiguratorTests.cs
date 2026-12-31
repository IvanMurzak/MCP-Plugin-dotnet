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
using System.Linq;
using System.Text.Json.Nodes;
using com.IvanMurzak.McpPlugin.AgentConfig.Impl;
using Shouldly;
using Xunit;
using static com.IvanMurzak.McpPlugin.Common.Consts.MCP.Server;

namespace com.IvanMurzak.McpPlugin.AgentConfig.Tests
{
    public sealed class RiderCopilotConfiguratorTests : IDisposable
    {
        private readonly string _root = Path.Combine(Path.GetTempPath(), "RiderCopilot-" + Guid.NewGuid().ToString("N"));
        private string ConfigFile => Path.Combine(_root, "user", "mcp.json");
        public RiderCopilotConfiguratorTests() => Directory.CreateDirectory(_root);
        public void Dispose() => Directory.Delete(_root, true);
        private AgentConfiguratorSettings Settings(string? token = null, ConnectionMode mode = ConnectionMode.Local) => new(OperatingSystemKind.Windows,
            Path.Combine(_root, "project"), "C:/Tools/server.exe", 50000, 30000, "https://ai-game.dev/mcp", token, connectionMode: mode);
        private static JsonNode Entry(AiAgentConfig config) => JsonNode.Parse(config.ExpectedFileContent)!["servers"]![AiAgentConfig.DefaultMcpServerName]!;

        [Fact]
        public void RegistryKeepsCopilotSeparateFromJunie()
        {
            AiAgentConfiguratorRegistry.GetByAgentId("rider-copilot").ShouldBeOfType<RiderCopilotConfigurator>();
            AiAgentConfiguratorRegistry.GetByAgentId("rider-junie").ShouldBeOfType<RiderConfigurator>();
            new RiderCopilotConfigurator().SkillsPath.ShouldBeNull();
        }

        [Theory]
        [InlineData(OperatingSystemKind.Windows, "AppData/Local/github-copilot/intellij/mcp.json")]
        [InlineData(OperatingSystemKind.MacOS, ".config/github-copilot/intellij/mcp.json")]
        [InlineData(OperatingSystemKind.Linux, ".config/github-copilot/intellij/mcp.json")]
        public void UsesCopilotUserConfigRatherThanJunieOrProjectFile(OperatingSystemKind os, string suffix)
            => RiderCopilotConfigurator.ConfigPath(os, "/users/test").Replace('\\', '/').ShouldBe("/users/test/" + suffix);

        [Fact]
        public void HttpUsesDocumentedRequestInitHeadersAndPinnedUrl()
        {
            var settings = Settings("dummy-token");
            var config = new RiderCopilotConfigurator(ConfigFile).GetHttpConfig(settings, credentialMode: HttpCredentialMode.AccessToken);
            var entry = Entry(config);
            entry["url"]!.GetValue<string>().ShouldBe(settings.PinnedHttpUrl);
            entry["requestInit"]!["headers"]!["Authorization"]!.GetValue<string>().ShouldBe("Bearer dummy-token");
            entry["headers"].ShouldBeNull();
            entry["command"].ShouldBeNull();
        }

        [Fact]
        public void DefaultOAuthAndStdioDoNotExposeMachineToken()
        {
            var c = new RiderCopilotConfigurator(ConfigFile);
            c.GetHttpConfig(Settings("dummy-token")).ExpectedFileContent.ShouldNotContain("dummy-token");
            var stdio = c.GetStdioConfig(Settings("dummy-token"));
            stdio.ExpectedFileContent.ShouldNotContain("dummy-token");
            var entry = Entry(stdio);
            entry["command"]!.GetValue<string>().ShouldBe("C:/Tools/server.exe");
            entry["args"]!.AsArray().Select(x => x!.GetValue<string>()).ShouldContain("project=" + Settings().ProjectPin);
            entry["requestInit"].ShouldBeNull();
        }

        [Fact]
        public void ConfigureSwitchTransportAndRemovePreserveOtherServersAndSettings()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ConfigFile)!);
            File.WriteAllText(ConfigFile, "{\"servers\":{\"other\":{\"command\":\"other-server\"}},\"inputs\":[{\"id\":\"keep-me\"}]}");
            var c = new RiderCopilotConfigurator(ConfigFile);
            var settings = Settings("dummy-token");
            var http = c.GetHttpConfig(settings, credentialMode: HttpCredentialMode.AccessToken);
            http.Configure().ShouldBeTrue();
            http.IsConfigured().ShouldBeTrue();
            var bytes = File.ReadAllText(ConfigFile);
            http.Configure();
            File.ReadAllText(ConfigFile).ShouldBe(bytes);

            c.GetStdioConfig(settings).Configure().ShouldBeTrue();
            var root = JsonNode.Parse(File.ReadAllText(ConfigFile))!;
            root["servers"]![AiAgentConfig.DefaultMcpServerName]!["requestInit"].ShouldBeNull();
            root["servers"]!["other"]!["command"]!.GetValue<string>().ShouldBe("other-server");
            root["inputs"]![0]!["id"]!.GetValue<string>().ShouldBe("keep-me");
            c.GetStdioConfig(settings).Unconfigure().ShouldBeTrue();
            root = JsonNode.Parse(File.ReadAllText(ConfigFile))!;
            root["servers"]![AiAgentConfig.DefaultMcpServerName].ShouldBeNull();
            root["servers"]!["other"].ShouldNotBeNull();
        }

        [Fact]
        public void SwitchingToOAuthRemovesOldNestedCredential()
        {
            var c = new RiderCopilotConfigurator(ConfigFile);
            c.GetHttpConfig(Settings("dummy-token"), credentialMode: HttpCredentialMode.AccessToken).Configure().ShouldBeTrue();
            c.GetHttpConfig(Settings()).Configure().ShouldBeTrue();
            File.ReadAllText(ConfigFile).ShouldNotContain("dummy-token");
            JsonNode.Parse(File.ReadAllText(ConfigFile))!["servers"]![AiAgentConfig.DefaultMcpServerName]!["requestInit"].ShouldBeNull();
        }

        [Fact]
        public void CloudProjectKeyUsesNestedHeaderAndPreviewRedactsIt()
        {
            var c = new RiderCopilotConfigurator(ConfigFile);
            var settings = Settings(mode: ConnectionMode.Cloud).WithProjectKey("agd_pk_dummy_test_key");
            var config = c.GetHttpConfig(settings, credentialMode: settings.ResolveHttpCredentialMode());
            Entry(config)["requestInit"]!["headers"]!["Authorization"]!.GetValue<string>().ShouldBe("Bearer agd_pk_dummy_test_key");
            var description = c.Describe(settings, TransportMethod.streamableHttp);
            var text = string.Join("\n", description.Sections.SelectMany(section => section.Items).Select(item => item.Text));
            text.ShouldNotContain("agd_pk_dummy_test_key");
            text.ShouldContain("shared");
        }
    }
}
