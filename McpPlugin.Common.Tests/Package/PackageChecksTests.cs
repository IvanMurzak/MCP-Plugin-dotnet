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
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace com.IvanMurzak.McpPlugin.Common.Tests.Package
{
    /// <summary>
    /// MCPP001 of the packed McpPlugin.Common (<c>build/com.IvanMurzak.McpPlugin.Common.targets</c>) in projects that restore the packages
    /// from a local feed, built by the SDK of the runtime these tests run on. Offline: the packages they depend on are those this
    /// repository restored.
    /// </summary>
    public sealed class PackageChecksTests : IClassFixture<PackageChecksTests.Feed>
    {
        const string ReflectorNet = "com.IvanMurzak.ReflectorNet";
        const string Old = "5.99.0";      // a version that no package cache has
        const string Facade = "6.99.0";   // its assembly has the version 6.0.0.0
        const string McpPluginPackage = "<PackageReference Include=\"com.IvanMurzak.McpPlugin\" Version=\"" + Feed.Version + "\" />";
        const string CommonPackage = "<PackageReference Include=\"com.IvanMurzak.McpPlugin.Common\" Version=\"" + Feed.Version + "\" />";
        const string OldPackage = "<PackageReference Include=\"" + ReflectorNet + "\" Version=\"" + Old + "\" />";
        const string FacadePackage = "<PackageReference Include=\"" + ReflectorNet + "\" Version=\"" + Facade + "\" />";
        const string ExtensionPackage = "<PackageReference Include=\"Old.Extension\" Version=\"1.0.0\" />";
        const string SwitchedOff = "<McpPluginCheckReflectorNet>false</McpPluginCheckReflectorNet>";
        // A second target framework without another reference pack: the one of Windows desktop is not downloaded for what only might need it.
        const string WindowsTargeting = "<EnableWindowsTargeting>true</EnableWindowsTargeting><DisableTransitiveFrameworkReferenceDownloads>true</DisableTransitiveFrameworkReferenceDownloads>";
        const string Uses = "public class Uses { public com.IvanMurzak.ReflectorNet.Reflector Of; }";

        readonly Feed _feed;

        public PackageChecksTests(Feed feed) { _feed = feed; }

        static Task<Result> Build(Project project, params string[] arguments) => project.Run("build", arguments);

        static void ShouldBeOneError(Result result, params string[] texts)
        {
            Assert.NotEqual(0, result.ExitCode);
            Assert.True(result.Errors.Count == 1, result.Output);
            var error = result.Errors[0];
            Assert.Contains("error MCPP001:", error);
            foreach (var text in texts.Append("the usings stay as they are").Append("6.0.0").Append("docs/migration-reflectornet.md#mcpp001"))
                Assert.Contains(text, error);
        }

        static void ShouldSucceed(Result result)
        {
            Assert.True(result.ExitCode == 0, result.Output);
            Assert.DoesNotContain("MCPP001", result.Output);
        }

        [Fact]
        public async Task ADirectReference_IsOneError()
            => ShouldBeOneError(await Build(_feed.Project(McpPluginPackage + OldPackage)),
                "ReflectorNet 5.99.0.0", $"the PackageReference '{ReflectorNet}' {Old} of this project", "remove that PackageReference");

        [Fact]
        public async Task AReferenceThroughAnOldExtension_IsOneError()
            => ShouldBeOneError(await Build(_feed.Project(McpPluginPackage + ExtensionPackage)),
                "ReflectorNet 5.99.0.0", $"the package '{ReflectorNet}' {Old}, which another package or project brings", "update or remove what brings it",
                $"dotnet nuget why \"Consumer.csproj\" {ReflectorNet}");

        [Fact]
        public async Task AReferenceToCommonOnly_IsOneError()
            => ShouldBeOneError(await Build(_feed.Project(CommonPackage + OldPackage)), "ReflectorNet 5.99.0.0");

        [Fact]
        public async Task AFile_IsOneError()
        {
            var file = Path.Combine(_feed.OldReflectorNetDirectory, "ReflectorNet.dll");
            ShouldBeOneError(await Build(_feed.Project(McpPluginPackage + $"<Reference Include=\"ReflectorNet\" HintPath=\"{file}\" />")),
                "the file " + file, "remove that reference");
        }

        [Fact]
        public async Task AProject_IsOneError()
        {
            var project = _feed.Project(McpPluginPackage + "<ProjectReference Include=\"ReflectorNet/ReflectorNet.csproj\" />");
            project.Add("ReflectorNet/ReflectorNet.csproj", Feed.ProjectText(_feed.Framework, "<AssemblyVersion>5.1.0</AssemblyVersion>", ""));
            project.Add("ReflectorNet/ReflectorNet.cs", Feed.OldReflectorNetText);
            ShouldBeOneError(await Build(project), "ReflectorNet 5.1.0.0", "the project ", Path.Combine(project.Name, "ReflectorNet", "ReflectorNet.csproj"));
        }

        /// <summary>The check also is in a project that gets the packages through a project of its own only.</summary>
        [Fact]
        public async Task AReferenceThroughAProject_IsOneError()
        {
            var project = _feed.Project("<ProjectReference Include=\"Library/Library.csproj\" />");
            project.Add("Library/Library.csproj", Feed.ProjectText(_feed.Framework, SwitchedOff, McpPluginPackage + OldPackage));
            project.Add("Library/Library.cs", "public class Library { }");
            ShouldBeOneError(await Build(project), Path.Combine(project.Name, "Consumer.csproj") + " : ", "which another package or project brings");
        }

        [Fact]
        public async Task EachTargetFramework_HasOneError()
        {
            var result = await Build(_feed.Project(McpPluginPackage + OldPackage, WindowsTargeting,
                framework: _feed.Framework + ";" + _feed.Framework + "-windows"));

            Assert.NotEqual(0, result.ExitCode);
            Assert.True(result.Errors.Count == 2, result.Output);
            Assert.All(result.Errors, error => Assert.Contains("error MCPP001:", error));
        }

        [Fact]
        public async Task OnlyTheTargetFrameworkWithIt_HasTheError()
        {
            var windows = _feed.Framework + "-windows";
            var result = await Build(_feed.Project(McpPluginPackage + OldPackage.Replace("/>", $" Condition=\"'$(TargetFramework)' == '{windows}'\" />"),
                WindowsTargeting, framework: _feed.Framework + ";" + windows));

            ShouldBeOneError(result, "TargetFramework=" + windows);
        }

        [Fact]
        public async Task TheFacade_IsNoError() => ShouldSucceed(await Build(_feed.Project(McpPluginPackage + FacadePackage)));

        /// <summary>The second fix of the message: the facade wins over what the extension asks for.</summary>
        [Fact]
        public async Task TheFacadeBesideAnOldExtension_IsNoError() => ShouldSucceed(await Build(_feed.Project(McpPluginPackage + ExtensionPackage + FacadePackage)));

        [Fact]
        public async Task NoReflectorNet_IsNoError() => ShouldSucceed(await Build(_feed.Project(McpPluginPackage)));

        /// <summary>Also what the check is for: without it, there is an error wherever a type is named.</summary>
        [Fact]
        public async Task SwitchedOff_TheCompilerReports()
        {
            var result = await Build(_feed.Project(McpPluginPackage + OldPackage, SwitchedOff));

            Assert.NotEqual(0, result.ExitCode);
            Assert.DoesNotContain("MCPP001", result.Output);
            Assert.All(result.Errors, error => Assert.Contains("error CS0433:", error));
            Assert.NotEmpty(result.Errors);
        }

        /// <summary>WPF's markup compiler builds a temporary project, where the references no longer say their package.</summary>
        [Fact]
        public async Task TheError_IsBeforeTheMarkupCompiler()
        {
            var project = _feed.Project(McpPluginPackage + OldPackage);
            project.Add("Consumer.csproj", Feed.ProjectText(_feed.Framework, "", McpPluginPackage + OldPackage,
                "<Target Name=\"MarkupCompilePass1\" BeforeTargets=\"PrepareResources\"><Message Importance=\"high\" Text=\"MarkupCompilePass1 ran\" /></Target>"));

            var result = await Build(project);
            ShouldBeOneError(result, "of this project");
            Assert.DoesNotContain("MarkupCompilePass1 ran", result.Output);

            Assert.Contains("MarkupCompilePass1 ran", (await Build(project, "-p:McpPluginCheckReflectorNet=false")).Output);
        }

        /// <summary>The targets are no asset for a framework that has no assembly.</summary>
        [Fact]
        public async Task AFrameworkWithoutAssembly_DoesNotRestore()
        {
            var result = await _feed.Project(CommonPackage, "<DisableImplicitFrameworkReferences>true</DisableImplicitFrameworkReferences>", framework: "netstandard2.0").Run("restore");

            Assert.NotEqual(0, result.ExitCode);
            Assert.True(result.Errors.Any(error => error.Contains("NU1202") && error.Contains("com.IvanMurzak.McpPlugin.Common")), result.Output);
        }

        /// <summary>What an IDE runs to know the references and the compiler's arguments.</summary>
        [Fact]
        public async Task ADesignTimeBuild_IsNoError()
        {
            var project = _feed.Project(McpPluginPackage + OldPackage);
            Assert.Equal(0, (await project.Run("restore")).ExitCode);
            var arguments = new[] { "-p:TargetFramework=" + _feed.Framework, "-p:SkipCompilerExecution=true", "-p:ProvideCommandLineArgs=true" };
            const string compile = "-t:BuildOnlySettings;Compile"; // the first says that it is a build

            ShouldSucceed(await project.Run("msbuild", arguments.Append(compile).Append("-p:DesignTimeBuild=true").ToArray()));
            ShouldSucceed(await project.Run("msbuild", arguments.Append("-t:Compile").ToArray()));
            ShouldBeOneError(await project.Run("msbuild", arguments.Append(compile).ToArray()));
        }

        public sealed record Result(int ExitCode, string Output)
        {
            /// <summary>The different error lines (the summary at the end repeats each).</summary>
            public IReadOnlyList<string> Errors { get; } = Output.Split('\n').Select(line => line.Trim())
                .Where(line => Regex.IsMatch(line, @"\berror \w+\s*:")).Distinct().ToList();
        }

        public sealed class Project
        {
            readonly Feed _feed;

            public Project(Feed feed, string directory)
            {
                _feed = feed;
                Directory = directory;
            }

            public string Directory { get; }

            /// <summary>The directory's name: MSBuild reports real paths, and a temporary directory may be behind a link.</summary>
            public string Name => Path.GetFileName(Directory);

            public void Add(string file, string text)
            {
                var path = Path.Combine(Directory, file);
                System.IO.Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, text);
            }

            public Task<Result> Run(string command, params string[] arguments)
                => _feed.Run(Directory, new[] { command, "Consumer.csproj" }.Concat(arguments));
        }

        /// <summary>A directory with the packages and a feed of them: McpPlugin and McpPlugin.Common of this build, stand-ins of the others.</summary>
        public sealed class Feed : IAsyncLifetime
        {
            public const string Version = "99.0.0-test";
            public const string OldReflectorNetText = "namespace com.IvanMurzak.ReflectorNet { public class Reflector { } }";

            readonly string _root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "mcpplugin-package-" + Guid.NewGuid().ToString("N"))).FullName;
            int _projects;

            /// <summary>The target framework that comes with the SDK in use.</summary>
            public string Framework { get; private set; } = string.Empty;

            public string OldReflectorNetDirectory => Path.Combine(_root, "Old", "bin", "Release", Framework);

            static string Metadata(string key)
                => typeof(Feed).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().Single(attribute => attribute.Key == key).Value!;

            public async Task InitializeAsync()
            {
                var sdk = await SdkVersion();
                Framework = $"net{sdk.Major}.0";
                File.WriteAllText(Path.Combine(_root, "global.json"), $"{{\"sdk\":{{\"version\":\"{sdk}\"}}}}");
                File.WriteAllText(Path.Combine(_root, "Directory.Build.props"), "<Project />");
                File.WriteAllText(Path.Combine(_root, "Directory.Build.targets"), "<Project />");
                File.WriteAllText(Path.Combine(_root, "Directory.Packages.props"), "<Project />");
                File.WriteAllText(Path.Combine(_root, "nuget.config"), "<configuration>"
                    + $"<config><add key=\"globalPackagesFolder\" value=\"{Path.Combine(_root, "packages")}\" /></config>"
                    + $"<fallbackPackageFolders><clear /><add key=\"restored\" value=\"{Metadata("NuGetPackageRoot")}\" /></fallbackPackageFolders>"
                    + $"<packageSources><clear /><add key=\"feed\" value=\"{Path.Combine(_root, "feed")}\" /></packageSources>"
                    + "</configuration>");

                // In the repository: its own SDK, what was built (of the framework that surely was), and nothing written there.
                foreach (var name in new[] { "McpPlugin.Common", "McpPlugin" })
                    await Pack(Path.Combine(Metadata("RepositoryDirectory"), name), name + ".csproj", "--no-build", "--no-restore", "-c", Metadata("Configuration"),
                        "-p:Version=" + Version, "-p:TargetFrameworks=" + Metadata("TargetFramework"), "-p:NuspecOutputPath=" + Path.Combine(_root, "nuspec", name));

                await PackStandIn("Old", $"<AssemblyName>ReflectorNet</AssemblyName><PackageId>{ReflectorNet}</PackageId><Version>{Old}</Version>", "", OldReflectorNetText);
                await PackStandIn("Facade", $"<AssemblyName>ReflectorNet</AssemblyName><PackageId>{ReflectorNet}</PackageId><Version>{Facade}</Version><AssemblyVersion>6.0.0.0</AssemblyVersion>",
                    McpPluginPackage, "[assembly: System.Runtime.CompilerServices.TypeForwardedTo(typeof(com.IvanMurzak.ReflectorNet.Reflector))]");
                await PackStandIn("Extension", "<PackageId>Old.Extension</PackageId><Version>1.0.0</Version>", OldPackage, Uses.Replace("Uses", "Extension"));
            }

            public Task DisposeAsync()
            {
                try { Directory.Delete(_root, recursive: true); }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
                return Task.CompletedTask;
            }

            /// <summary>The newest SDK of the runtime's major version, else the newest of all.</summary>
            async Task<System.Version> SdkVersion()
            {
                var installed = (await Run(_root, new[] { "--list-sdks" })).Output.Split('\n')
                    .Select(line => System.Version.TryParse(line.Split(' ')[0], out var version) ? version : null)
                    .OfType<System.Version>().OrderBy(version => version).ToList();
                return installed.LastOrDefault(version => version.Major == Environment.Version.Major) ?? installed.Last();
            }

            public static string ProjectText(string framework, string properties, string items, string targets = "")
                => $"<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFrameworks>{framework}</TargetFrameworks>"
                + $"<EnableDefaultCompileItems>false</EnableDefaultCompileItems><NuGetAudit>false</NuGetAudit>{properties}</PropertyGroup>"
                + $"<ItemGroup><Compile Include=\"*.cs\" />{items}</ItemGroup>{targets}</Project>";

            public Project Project(string items, string properties = "", string? framework = null)
            {
                var project = new Project(this, Directory.CreateDirectory(Path.Combine(_root, "project" + ++_projects)).FullName);
                project.Add("Consumer.csproj", ProjectText(framework ?? Framework, properties, items));
                project.Add("Uses.cs", Uses);
                return project;
            }

            async Task PackStandIn(string name, string properties, string items, string code)
            {
                var project = new Project(this, Directory.CreateDirectory(Path.Combine(_root, name)).FullName);
                project.Add(name + ".csproj", ProjectText(Framework, properties, items));
                project.Add(name + ".cs", code);
                await Pack(project.Directory, name + ".csproj", "-c", "Release");
            }

            async Task Pack(string directory, string project, params string[] arguments)
            {
                var result = await Run(directory, new[] { "pack", project, "-o", Path.Combine(_root, "feed") }.Concat(arguments));
                if (result.ExitCode != 0)
                    throw new InvalidOperationException($"Cannot pack {project}:\n{result.Output}");
            }

            public async Task<Result> Run(string directory, IEnumerable<string> arguments)
            {
                var start = new ProcessStartInfo("dotnet")
                {
                    WorkingDirectory = directory,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
                foreach (var argument in arguments)
                    start.ArgumentList.Add(argument);

                // What "dotnet test" sets for its own SDK must not reach another one, and no server must outlive the test.
                foreach (var name in start.Environment.Keys.Where(key => key.StartsWith("MSBUILD", StringComparison.OrdinalIgnoreCase)
                    || key.StartsWith("DOTNET_HOST", StringComparison.OrdinalIgnoreCase) || key.Equals("NUGET_PACKAGES", StringComparison.OrdinalIgnoreCase)).ToList())
                    start.Environment.Remove(name);
                start.Environment["MSBUILDDISABLENODEREUSE"] = "1";
                start.Environment["UseSharedCompilation"] = "false";
                start.Environment["DOTNET_CLI_USE_MSBUILD_SERVER"] = "0";
                start.Environment["DOTNET_CLI_UI_LANGUAGE"] = "en";
                start.Environment["DOTNET_NOLOGO"] = "1";
                start.Environment["MSBUILDTERMINALLOGGER"] = "off";

                using var process = Process.Start(start)!;
                var output = process.StandardOutput.ReadToEndAsync();
                var error = process.StandardError.ReadToEndAsync();
                var exit = process.WaitForExitAsync();
                if (await Task.WhenAny(exit, Task.Delay(TimeSpan.FromMinutes(5))) != exit)
                {
                    process.Kill(entireProcessTree: true);
                    throw new TimeoutException($"dotnet {string.Join(" ", start.ArgumentList)} in {directory} did not end.");
                }
                return new Result(process.ExitCode, await output + await error);
            }
        }
    }
}
