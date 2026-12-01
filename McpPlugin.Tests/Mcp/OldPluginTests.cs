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
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Runtime.Loader;
using System.Threading.Tasks;
using com.IvanMurzak.McpPlugin.Common.Model;
using com.IvanMurzak.McpPlugin.Tests.Infrastructure;
using com.IvanMurzak.ReflectorNet;
using com.IvanMurzak.ReflectorNet.Utils;
using Microsoft.Extensions.Logging;
using Shouldly;
using Xunit;
using Version = com.IvanMurzak.McpPlugin.Common.Version;

namespace com.IvanMurzak.McpPlugin.Tests.Mcp
{
    /// <summary>
    /// A plugin compiled against the old ReflectorNet (McpPlugin.Tests.OldPlugin): what still works of it, and the one log line per
    /// case that says what to do.
    /// </summary>
    [Collection("McpPlugin")]
    public sealed class OldPluginTests : IDisposable
    {
        const string Facade = "ReflectorNetFacade", Old = "OldReflectorNet", None = "";

        const string RemovedConverter = "com.IvanMurzak.ReflectorNet.Converter.GenericReflectionConverter`1";
        const string RemovedInterface = "com.IvanMurzak.ReflectorNet.Converter.IReflectionConverter";
        const string RemovedMember = "com.IvanMurzak.ReflectorNet.Model.SerializedMember";

        readonly List<PluginContext> _contexts = new();

        public void Dispose() => _contexts.ForEach(context => context.Unload());

        sealed class PluginContext : AssemblyLoadContext
        {
            readonly string? _reflectorNet;

            public PluginContext(string reflectorNet) : base(isCollectible: true)
                => _reflectorNet = reflectorNet == None ? null : PathOf(reflectorNet, "ReflectorNet");

            // Everything else, McpPlugin too, is that of the test process.
            protected override Assembly? Load(AssemblyName name)
                => name.Name == "ReflectorNet" ? _reflectorNet != null ? LoadFromAssemblyPath(_reflectorNet) : null
                : name.Name == "OldPlugin" ? LoadFromAssemblyPath(PathOf("OldPlugin", "OldPlugin"))
                : null;

            public static string Directory => Metadata("OldPluginDirectory");

            static string Metadata(string key)
                => typeof(OldPluginTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().Single(x => x.Key == key).Value!;

            public static string PathOf(string project, string assembly)
                => Path.GetFullPath(Path.Combine(Metadata("OldPluginDirectory"), project, "bin", Metadata("OldPluginConfiguration"), "net8.0", assembly + ".dll"));
        }

        Assembly LoadPlugin(string reflectorNet, string assembly = "OldPlugin")
        {
            var context = new PluginContext(reflectorNet);
            _contexts.Add(context);
            return context.LoadFromAssemblyPath(PluginContext.PathOf(assembly, assembly));
        }

        sealed class Provider : ILoggerProvider
        {
            public readonly CapturingLogger Logger = new();
            public readonly CapturingLogger Runners = new();
            public ILogger CreateLogger(string categoryName)
                => categoryName == nameof(McpPluginBuilder) ? Logger : categoryName == nameof(ToolRunnerCollection) ? Runners : new CapturingLogger();
            public void Dispose() { }
        }

        static IMcpPlugin Build(out CapturingLogger logger, Action<IMcpPluginBuilder> configure)
            => Build(out logger, out _, configure);

        static IMcpPlugin Build(out CapturingLogger logger, out CapturingLogger runners, Action<IMcpPluginBuilder> configure)
        {
            var provider = new Provider();
            logger = provider.Logger;
            runners = provider.Runners;
            var builder = new McpPluginBuilder(new Version { Api = "1.0.0", Plugin = "1.0.0", Environment = "test" }, provider);
            builder.WithConfig(config => config.GenerateSkillFiles = false);
            configure(builder);
            return builder.Build(new Reflector());
        }

        static IMcpPlugin Build(Assembly plugin, out CapturingLogger logger)
            => Build(out logger, builder => builder
                .WithToolsFromAssembly(plugin)
                .WithReflectorModulesFromAssembly(new[] { plugin }));

        static string[] Tools(IMcpPlugin plugin) => plugin.McpManager.ToolManager!.GetAllTools().Select(tool => tool.Name).OrderBy(x => x, StringComparer.Ordinal).ToArray();

        static async Task<string> Call(IMcpPlugin plugin, string tool, object? arguments = null)
        {
            var json = System.Text.Json.JsonSerializer.SerializeToElement(arguments ?? new { }).EnumerateObject().ToDictionary(x => x.Name, x => x.Value.Clone());
            var result = await plugin.McpManager.ToolManager!.RunCallTool(new RequestCallTool(tool, json));
            return result.Value!.GetMessage()!;
        }

        // The page the log lines send to has each of them, in the words of the log.
        [Fact]
        public void TheMigrationPageHasEveryLogLine()
        {
            var root = Path.GetFullPath(Path.Combine(PluginContext.Directory, ".."));
            McpPluginBuilder.MigrationGuideUrl.ShouldEndWith("/blob/main/docs/migration-reflectornet.md");
            var page = File.ReadAllText(Path.Combine(root, "docs", "migration-reflectornet.md"));
            var builder = Path.Combine(root, "McpPlugin", "src", "McpPlugin", "Builder");
            var code = File.ReadAllText(Path.Combine(builder, "McpPluginBuilder.Migration.cs")) + File.ReadAllText(Path.Combine(builder, "Data", "Unloadable.cs"));
            var headings = page.Split('\n').Where(line => line.StartsWith("### `")).Select(line => line.Trim().Substring(5).TrimEnd('`')).ToList();
            headings.Count.ShouldBe(5);
            foreach (var heading in headings)
                code.ShouldContain("\"" + heading);
        }

        static string ShouldBeOne(CapturingLogger logger, LogLevel level, string text)
        {
            var line = logger.AtOrAbove(level).Where(message => message.Contains(text)).ShouldHaveSingleItem();
            line.ShouldContain(McpPluginBuilder.MigrationGuideUrl);
            line.ShouldNotContain("\n");
            return line;
        }

        static readonly string[] LoadableTools = { "old-beside-attribute", "old-clean", "old-removed-attribute", "old-removed-body", "old-removed-member", "old-static" };

        [Fact]
        public async Task WithTheFacade_TheToolsThatLoadAreRegisteredAndWork()
        {
            using var plugin = Build(LoadPlugin(Facade), out _);

            Tools(plugin).ShouldBe(LoadableTools);
            (await Call(plugin, "old-clean", new { a = 5 })).ShouldContain("clean 5");
            (await Call(plugin, "old-static")).ShouldContain("static");
            (await Call(plugin, "old-removed-body")).ShouldContain("get_Converters");
        }

        [Fact]
        public void WithTheFacade_TheMissingTypesAndTheSkippedToolsAreNamed()
        {
            using var plugin = Build(LoadPlugin(Facade), out var logger);

            var line = ShouldBeOne(logger, LogLevel.Warning, "cannot be loaded completely");
            line.ShouldContain("'OldPlugin'");
            line.ShouldContain($"Missing: Registry, {RemovedConverter}, {RemovedInterface}, {RemovedMember}." /* CoreCLR names a nested type so */);
            line.ShouldContain("Skipped: Old.Tools.RemovedArgument, Old.Tools.RemovedParameter, Old.Tools.RemovedResult");
        }

        [Fact]
        public void WithTheFacade_AModuleThatUsesARemovedMember_IsReported_TheOtherRuns()
        {
            var assembly = LoadPlugin(Facade);
            using var plugin = Build(assembly, out var logger);

            var line = ShouldBeOne(logger, LogLevel.Error, "failed and was skipped");
            line.ShouldContain("Old.RemovedMemberModule");
            line.ShouldContain("get_Converters");

            // Errors that are not about the move keep their own line
            logger.AtOrAbove(LogLevel.Error).Where(x => x.Contains("NoDefaultConstructorModule")).ShouldHaveSingleItem().ShouldContain("parameterless constructor is required");
            logger.AtOrAbove(LogLevel.Error).Where(x => x.Contains("NoFileModule")).ShouldHaveSingleItem().ShouldContain("threw during Configure");
            logger.AtOrAbove(LogLevel.Error).Count.ShouldBe(3);
            assembly.GetType("Old.JsonModule")!.GetField("Ran")!.GetValue(null).ShouldBe("5");
        }

        [Fact]
        public void WithTheFacade_TheModulesAreReported_AndNoOldReflectorNet()
        {
            using var plugin = Build(LoadPlugin(Facade), out var logger);

            var line = ShouldBeOne(logger, LogLevel.Warning, "Reflector modules found");
            line.ShouldContain("Old.NoFileModule, Old.RemovedMemberModule, Old.JsonModule");
            line.ShouldContain("IRqlModule");
            line.ShouldContain("Tools with a tool binding (Unity, Godot, Brutal) need an RQL adapter (IRqlModule) instead; other tools, prompts and resources use a JSON converter: Reflector.JsonSerializer.AddConverter.");
            logger.Warnings.Count.ShouldBe(2); // and the types that do not load
        }

        [Fact]
        public void WithTheOldReflectorNet_ItIsReportedOnce()
        {
            using var plugin = Build(LoadPlugin(Old), out var logger);

            var line = ShouldBeOne(logger, LogLevel.Warning, "An old ReflectorNet is loaded");
            line.ShouldContain("used by: OldPlugin.");
            line.ShouldContain("MainThread.Instance");
            logger.Warnings.ShouldNotContain(message => message.Contains("cannot be loaded completely"));

            // Its types are there: everything is registered, but what its modules get is not the type they know.
            Tools(plugin).Length.ShouldBe(10);
            logger.AtOrAbove(LogLevel.Error).Count(message => message.Contains("get_Reflector")).ShouldBe(2);
        }

        [Fact]
        public void WithTheOldReflectorNet_WithoutModules_OnlyThatIsReported()
        {
            var assembly = LoadPlugin(Old);
            using var plugin = Build(out var logger, builder => builder.WithTools(assembly.GetType("Old.Tools")!));

            logger.Warnings.ShouldHaveSingleItem().ShouldContain("An old ReflectorNet is loaded");
            logger.AtOrAbove(LogLevel.Error).ShouldBeEmpty();
        }

        [Fact]
        public async Task WithoutReflectorNet_TheToolsThatLoadAreRegisteredAndWork()
        {
            using var plugin = Build(LoadPlugin(None), out var logger);

            Tools(plugin).ShouldBe(LoadableTools);
            (await Call(plugin, "old-clean", new { a = 5 })).ShouldContain("clean 5");
            ShouldBeOne(logger, LogLevel.Warning, "cannot be loaded completely").ShouldContain("Missing: ReflectorNet.");
            logger.Warnings.ShouldNotContain(message => message.Contains("An old ReflectorNet is loaded"));
        }

        [Fact]
        public void AnExplicitTypeOfAnOldPlugin_KeepsTheToolsThatLoad()
        {
            var assembly = LoadPlugin(Facade);
            using var plugin = Build(out var logger, builder => builder.WithTools(assembly.GetType("Old.Tools")!));

            Tools(plugin).ShouldBe(LoadableTools.Where(x => !x.EndsWith("attribute")));
            ShouldBeOne(logger, LogLevel.Warning, "cannot be loaded completely").ShouldContain("Old.Tools.RemovedParameter");
        }

        [Fact]
        public void ASkillThatUsesARemovedMember_DoesNotTakeThePluginWithIt()
        {
            var assembly = LoadPlugin(Facade);
            using var plugin = Build(out var logger, builder => builder.WithToolsFromAssembly(assembly).WithSkillsFromAssembly(assembly));

            Tools(plugin).ShouldBe(LoadableTools);
            ShouldBeOne(logger, LogLevel.Warning, "cannot be loaded completely").ShouldContain("Old.Skills.Removed");
        }

        // Types that the runtime drops are named nowhere, so nothing is said to be registered but them.
        [Fact]
        public void TheReportDoesNotSayThatTheRestIsRegistered()
        {
            using var plugin = Build(LoadPlugin(Facade), out var logger);

            var line = ShouldBeOne(logger, LogLevel.Warning, "cannot be loaded completely");
            line.ShouldContain("Skipped: Old.Tools.RemovedArgument, Old.Tools.RemovedParameter, Old.Tools.RemovedResult, and the types that need what is missing.");
            line.ShouldNotContain("Everything else");
        }

        [Theory]
        [InlineData(Facade)]
        [InlineData(None)]
        public async Task AToolBesideARemovedAttribute_IsRegisteredAndWorks(string reflectorNet)
        {
            var assembly = LoadPlugin(reflectorNet);
            using var plugin = Build(out _, out var runners, builder => builder.WithTools(assembly.GetType("Old.AttributeTools")!));

            Tools(plugin).ShouldBe(new[] { "old-beside-attribute", "old-removed-attribute" });
            (await Call(plugin, "old-removed-attribute", new { a = 5 })).ShouldContain("a");
            runners.Warnings.ShouldBeEmpty();
        }

        [Fact]
        public void AToolThatNeedsARemovedTypeOnlyToBeCreated_IsSkipped()
        {
            var tools = LoadPlugin(Facade).GetType("Old.Tools")!;
            using var plugin = Build(out _, out var runners, builder => builder
                .WithTool(tools, tools.GetMethod("Clean")!)
                .WithTool(tools, tools.GetMethod("RemovedParameter")!));

            Tools(plugin).ShouldBe(new[] { "old-clean" });
            runners.Warnings.ShouldHaveSingleItem().ShouldBe("'old-removed-parameter' is not registered: it needs 'com.IvanMurzak.ReflectorNet.Model.SerializedMember', which cannot be loaded.");
        }

        [Fact]
        public void AnIgnoredOldPlugin_IsNotReported()
        {
            var assembly = LoadPlugin(Old);
            assembly.GetType("Old.MoneyConverter").ShouldNotBeNull(); // loads the old ReflectorNet
            using var plugin = Build(out var logger, builder => builder
                .IgnoreAssemblies("OldPlugin")
                .WithToolsFromAssembly(assembly)
                .WithReflectorModulesFromAssembly(new[] { assembly }));

            logger.Warnings.ShouldBeEmpty();
        }

        [Fact]
        public void ACurrentPlugin_HasNoWarning_ItsModulesAreInformation()
        {
            var assembly = typeof(Data.ReflectorModules.Throwing.ThrowingModule).Assembly;
            using var plugin = Build(out var logger, builder => builder
                .WithReflectorModulesFromAssembly(new[] { assembly }));

            logger.Warnings.ShouldNotContain(message => message.Contains(McpPluginBuilder.MigrationGuideUrl));
            ShouldBeOne(logger, LogLevel.Information, "Reflector modules found").ShouldContain("ThrowingModule");
            logger.AtOrAbove(LogLevel.Error).ShouldNotContain(message => message.Contains(McpPluginBuilder.MigrationGuideUrl)); // it throws for its own reason
        }

        [Fact]
        public void LookingForTheOldReflectorNet_LoadsNothing()
        {
            LoadPlugin(Old).GetType("Old.MoneyConverter").ShouldNotBeNull(); // another context has one
            var assembly = LoadPlugin(Old);
            using var plugin = Build(out var logger, builder => builder.WithTools(assembly.GetType("Old.Money")!));

            AssemblyUtils.References(assembly, "ReflectorNet").ShouldBeTrue();
            AssemblyUtils.References(assembly, "Reflector").ShouldBeFalse();
            logger.Warnings.ShouldBeEmpty();
            _contexts.Last().Assemblies.ShouldNotContain(x => x.GetName().Name == "ReflectorNet");
        }

        // ---- the way of .NET's Mono, where GetTypes must not be called

        [Theory]
        [InlineData(Facade)]
        [InlineData(Old)]
        [InlineData(None)]
        public void TheTypesReadFromMetadata_AreThoseThatLoad(string reflectorNet)
        {
            var types = AssemblyUtils.GetLoadableTypes(LoadPlugin(reflectorNet), out var missing);

            // Another context, so that nothing of it is loaded yet
            var expected = AssemblyUtils.GetAssemblyTypes(LoadPlugin(reflectorNet), out var expectedMissing);
            types.Select(x => x.FullName).ShouldBe(expected.Select(x => x.FullName), ignoreOrder: true);
            missing.Select(x => x.Split('+').Last()).OrderBy(x => x, StringComparer.Ordinal).ShouldBe(expectedMissing.OrderBy(x => x, StringComparer.Ordinal));

            var names = types.Select(x => x.FullName).ToArray();
            names.ShouldContain("Old.SelfReferring");
            names.ShouldContain("Old.StructWithField");
            names.ShouldContain("Old.OtherMatrixList`1");
            names.ShouldContain("Old.OtherFunctionList");
            foreach (var name in new[] { "MoneyConverter", "RicherMoneyConverter+Nested", "ConverterByInterface", "Constrained`1", "MemberList", "MatrixList", "NestedList", "FunctionList", "Outer+NestedConverter", "WithDto", "WithDto+Dto", "OtherDto", "CycleA", "CycleB", "CycleC", "RegistryBase", "RegistryDerived" })
                names.Contains("Old." + name).ShouldBe(reflectorNet == Old, name);
        }

        [Theory]
        [InlineData(Facade)]
        [InlineData(Old)]
        [InlineData(None)]
        public void TheTypesOfAnExtensionOfAnOldPlugin_ReadFromMetadata_AreThoseThatLoad(string reflectorNet)
        {
            var assembly = LoadPlugin(reflectorNet, "OldExtension");
            AssemblyUtils.References(assembly, "ReflectorNet").ShouldBeFalse();

            var types = AssemblyUtils.GetLoadableTypes(assembly, out var missing);
            types.Select(x => x.Name).ShouldBe(reflectorNet == Old
                ? new[] { "ExtendedConverter", "ExtendedNested", "Derived", "Nested", "Fine" }
                : new[] { "Fine" }, ignoreOrder: true);
            missing.Contains(reflectorNet == Facade ? RemovedConverter : "ReflectorNet").ShouldBe(reflectorNet != Old);

            AssemblyUtils.MayNeedRemovedTypes(assembly).ShouldBeTrue(); // through OldPlugin, which is loaded now
            AssemblyUtils.MayNeedRemovedTypes(typeof(object).Assembly).ShouldBeFalse();
        }

        [Theory]
        [InlineData(Facade, "OldPlugin")]
        [InlineData(Old, "OldPlugin")]
        [InlineData(Facade, "OldExtension")]
        public void ReadFromMetadata_NoTypeIsAskedForThatDoesNotLoad(string reflectorNet, string plugin)
        {
            var assembly = LoadPlugin(reflectorNet, plugin);
            var thread = Environment.CurrentManagedThreadId;
            var failures = new List<Exception>();
            void Record(object? sender, FirstChanceExceptionEventArgs e)
            {
                if (e.Exception is TypeLoadException && !e.Exception.Message.Contains("Invalid_Token") /* after the last type */ && Environment.CurrentManagedThreadId == thread)
                    failures.Add(e.Exception);
            }

            AppDomain.CurrentDomain.FirstChanceException += Record;
            try
            {
                AssemblyUtils.GetLoadableTypes(assembly, out _);
                failures.ShouldBeEmpty();
                if (reflectorNet == Facade)
                {
                    Should.Throw<TypeLoadException>(() => assembly.GetType(plugin == "OldPlugin" ? "Old.MoneyConverter" : "OldExtension.ExtendedConverter", throwOnError: true));
                    failures.ShouldNotBeEmpty(); // it is there, and asking for it does fail
                }
            }
            finally
            {
                AppDomain.CurrentDomain.FirstChanceException -= Record;
            }
        }

        [Fact]
        public void TheTypesOfAnAssemblyThatIsNoFile_AreThoseThatLoad()
        {
            var context = new PluginContext(Facade);
            _contexts.Add(context);
            using var file = File.OpenRead(PluginContext.PathOf("OldPlugin", "OldPlugin"));
            var assembly = context.LoadFromStream(file);
            assembly.Location.ShouldBeEmpty();

            AssemblyUtils.GetLoadableTypes(assembly, out _).Select(x => x.Name).ShouldContain("Tools");
        }

        [Fact]
        public void TheTypesReadFromMetadata_OfACurrentAssembly_AreAllOfThem()
        {
            foreach (var assembly in new[] { typeof(Reflector).Assembly, typeof(McpPluginBuilder).Assembly, typeof(OldPluginTests).Assembly })
            {
                AssemblyUtils.GetLoadableTypes(assembly, out var missing).ShouldBe(assembly.GetTypes(), ignoreOrder: true);
                missing.ShouldBeEmpty();
            }
        }

        [Fact]
        public void EnumeratingTheTypesOfMcpPluginCommon_DoesNotNeedTheMetadataReader()
            => typeof(Reflector).Assembly.GetTypes()
                .SelectMany(type => type.GetInterfaces().Append(type.BaseType))
                .ShouldNotContain(type => type != null && type.Assembly.GetName().Name == "System.Reflection.Metadata");
    }
}
