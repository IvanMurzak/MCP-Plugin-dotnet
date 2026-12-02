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
using System.Text.Json;
using System.Threading.Tasks;
using com.IvanMurzak.McpPlugin.Common.Model;
using com.IvanMurzak.ReflectorNet;
using Shouldly;
using Xunit;
using Version = com.IvanMurzak.McpPlugin.Common.Version;

namespace com.IvanMurzak.McpPlugin.Tests.Mcp
{
    /// <summary>
    /// DEV-370: an engine plugin registers removed tool id -> what to use instead, and a call of that id answers
    /// "Tool 'x' was removed; use … instead." (still NotFound). Without a hint the unknown-tool answer is unchanged.
    /// </summary>
    [Collection("McpPlugin")]
    public class RemovedToolHintTests
    {
        static readonly IReadOnlyDictionary<string, JsonElement> EmptyArgs = new Dictionary<string, JsonElement>();

        public static class Tools
        {
            public static string Ping() => "pong";
        }

        static McpToolManager Build(Action<IMcpPluginBuilder> configure)
        {
            var builder = new McpPluginBuilder(new Version());
            builder.WithTool("ping", "Ping", typeof(Tools), typeof(Tools).GetMethod(nameof(Tools.Ping))!);
            configure(builder);
            return (McpToolManager)builder.Build(new Reflector()).McpManager.ToolManager!;
        }

        static async Task<ResponseData<ResponseCallTool>> Call(McpToolManager manager, string name)
            => await manager.RunCallTool(new RequestCallTool("request-1", name, EmptyArgs));

        [Fact]
        public async Task RemovedTool_AnswersItsReplacement_AsNotFound()
        {
            var manager = Build(b => b.WithRemovedTool("gameobject-find", "'rql-query'"));

            var response = await Call(manager, "gameobject-find");

            response.Status.ShouldBe(ResponseStatus.Error);
            response.ErrorKind.ShouldBe(ResponseErrorKind.NotFound);
            response.Message.ShouldBe("Tool 'gameobject-find' was removed; use 'rql-query' instead.");
        }

        [Fact]
        public async Task UnknownTool_WithoutAHint_KeepsTheGenericAnswer()
        {
            var manager = Build(b => b.WithRemovedTool("gameobject-find", "'rql-query'"));

            var response = await Call(manager, "missing");

            response.ErrorKind.ShouldBe(ResponseErrorKind.NotFound);
            response.Message.ShouldBe("Tool with Name 'missing' not found.");
        }

        [Fact]
        public async Task WithRemovedTools_RegistersEveryPair_AndALaterHintReplacesAnEarlierOne()
        {
            var manager = Build(b => b
                .WithRemovedTools(new Dictionary<string, string>
                {
                    ["scene-open"] = "'rql-mutate' (editor | call OpenScene(…))",
                    ["console-get-logs"] = "'rql-query' with source 'console'",
                })
                .WithRemovedTool("scene-open", "'rql-mutate'"));

            manager.RemovedTools.Count.ShouldBe(2);
            (await Call(manager, "scene-open")).Message.ShouldBe("Tool 'scene-open' was removed; use 'rql-mutate' instead.");
            (await Call(manager, "console-get-logs")).Message.ShouldBe("Tool 'console-get-logs' was removed; use 'rql-query' with source 'console' instead.");
        }

        [Fact]
        public async Task ARegisteredTool_WinsOverAHintForItsName()
        {
            var manager = Build(b => b.WithRemovedTool("ping", "'pong'"));

            var response = await Call(manager, "ping");

            response.Status.ShouldBe(ResponseStatus.Success);
        }

        [Fact]
        public async Task AHint_CanBeAddedAtRunTime_OnTheToolManager()
        {
            var manager = Build(_ => { });

            manager.RemovedTools.Add("assets-find", "'rql-query'");

            (await Call(manager, "assets-find")).Message.ShouldBe("Tool 'assets-find' was removed; use 'rql-query' instead.");
        }

        [Fact]
        public async Task HintsRegisteredOnAPassedInServiceCollection_AreKept()
        {
            var services = new Microsoft.Extensions.DependencyInjection.ServiceCollection();
            Microsoft.Extensions.DependencyInjection.ServiceCollectionServiceExtensions.AddSingleton(services,
                new RemovedToolHints().Add("assets-find", "'rql-query'"));
            var builder = new McpPluginBuilder(new Version(), services: services);
            builder.WithRemovedTool("scene-open", "'rql-mutate'");
            var manager = (McpToolManager)builder.Build(new Reflector()).McpManager.ToolManager!;

            (await Call(manager, "assets-find")).Message.ShouldBe("Tool 'assets-find' was removed; use 'rql-query' instead.");
            (await Call(manager, "scene-open")).Message.ShouldBe("Tool 'scene-open' was removed; use 'rql-mutate' instead.");
        }

        [Fact]
        public void WithRemovedTool_OnAFactoryRegistration_Throws_InsteadOfDroppingTheHint()
        {
            var services = new Microsoft.Extensions.DependencyInjection.ServiceCollection();
            Microsoft.Extensions.DependencyInjection.ServiceCollectionServiceExtensions.AddSingleton(services,
                _ => new RemovedToolHints());
            var builder = new McpPluginBuilder(new Version(), services: services);

            Should.Throw<InvalidOperationException>(() => builder.WithRemovedTool("scene-open", "'rql-mutate'"));
        }

        [Fact]
        public void EmptyNameOrReplacement_IsRejected()
        {
            var hints = new RemovedToolHints();
            Should.Throw<ArgumentException>(() => hints.Add("", "'rql-query'"));
            Should.Throw<ArgumentException>(() => hints.Add("assets-find", " "));
            hints.Count.ShouldBe(0);
        }
    }
}
