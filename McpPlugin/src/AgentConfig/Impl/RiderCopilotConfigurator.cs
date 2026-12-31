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
using System.IO;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using static com.IvanMurzak.McpPlugin.Common.Consts.MCP.Server;

namespace com.IvanMurzak.McpPlugin.AgentConfig.Impl
{
    /// <summary>GitHub Copilot in Rider, separate from Junie. Uses the JetBrains Copilot user-global servers file.</summary>
    public sealed class RiderCopilotConfigurator : AiAgentConfigurator
    {
        private readonly string? _configPath;
        public RiderCopilotConfigurator() { }
        internal RiderCopilotConfigurator(string configPath) => _configPath = configPath;
        public override string AgentName => "Rider (Copilot)";
        public override string AgentId => "rider-copilot";
        public override string DownloadUrl => "https://plugins.jetbrains.com/plugin/17718-github-copilot--your-ai-pair-programmer";
        public override string? SkillsPath => null;
        public override string? IconName => "rider-64.png";

        internal static string ConfigPath(OperatingSystemKind os, string home) => os == OperatingSystemKind.Windows
            ? Path.Combine(home, "AppData", "Local", "github-copilot", "intellij", "mcp.json")
            : Path.Combine(home, ".config", "github-copilot", "intellij", "mcp.json");

        private string PathFor(AgentConfiguratorSettings settings) => _configPath
            ?? ConfigPath(settings.OperatingSystem, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));

        protected override AiAgentConfig CreateStdioConfig(AgentConfiguratorSettings settings, ILogger? logger)
            => new CopilotConfig(AgentName, PathFor(settings), logger)
                .SetProperty("command", JsonValue.Create(settings.ExecutableFullPath.Replace('\\', '/'))!, true, ValueComparisonMode.Path)
                .SetProperty("args", AgentConfigBuilders.StdioArgs(settings), true)
                .SetPropertyToRemove("type")
                .SetPropertyToRemove("url");

        protected override AiAgentConfig CreateHttpConfig(AgentConfiguratorSettings settings, ILogger? logger)
            => new CopilotConfig(AgentName, PathFor(settings), logger)
                .SetProperty("url", JsonValue.Create(settings.PinnedHttpUrl)!, true, ValueComparisonMode.Url)
                .SetPropertyToRemove("type")
                .SetPropertyToRemove("command")
                .SetPropertyToRemove("args");

        protected override IReadOnlyList<ConfigurationSection> BuildSections(AgentConfiguratorSettings settings, TransportMethod transport, ILogger? logger)
        {
            var sections = new List<ConfigurationSection>
            {
                new ConfigurationSection("JetBrains Copilot", true, new[]
                {
                    ConfigurationItem.Warning("This config is shared by GitHub Copilot across JetBrains projects. Configure selects this project's MCP server; configuring another project replaces that entry."),
                    ConfigurationItem.Description("In Rider, open GitHub Copilot Chat in Agent mode, then Configure your MCP server > Add MCP Tools. The opened mcp.json is the Copilot config, not Junie's .junie/mcp/mcp.json.")
                })
            };
            sections.AddRange(DefaultConfigurationSections(settings, transport, logger));
            return sections;
        }

        protected override IReadOnlyList<ConfigurationSection> BuildTroubleshootingSections(AgentConfiguratorSettings settings, TransportMethod transport, ILogger? logger)
            => TroubleshootingSection("- Enable MCP servers in your organization's Copilot policy when required.",
                "- Restart Rider after configuration changes if the server list does not refresh.",
                "- Check the config location using Copilot's Add MCP Tools action; this is separate from Junie and Rider's built-in MCP server.");

        private sealed class CopilotConfig : JsonAiAgentConfig
        {
            internal CopilotConfig(string name, string path, ILogger? logger) : base(name, path, "servers", logger) { }
            public override void ApplyHttpAuthorization(bool isRequired, string? token)
            {
                SetPropertyToRemove("headers");
                if (isRequired && !string.IsNullOrEmpty(token))
                    SetProperty("requestInit", new JsonObject { ["headers"] = new JsonObject { ["Authorization"] = "Bearer " + token } }, true);
                else
                    SetPropertyToRemove("requestInit");
            }
            public override void ApplyStdioAuthorization(bool isRequired, string? token)
            {
                base.ApplyStdioAuthorization(isRequired, token);
                SetPropertyToRemove("requestInit");
            }
        }
    }
}
