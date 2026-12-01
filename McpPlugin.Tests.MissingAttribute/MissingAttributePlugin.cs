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
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;

namespace com.IvanMurzak.McpPlugin.Tests
{
    /// <summary>MissingAttributePlugin, loaded where there is no MissingAttributes.dll. Compiled into the test projects that use it.</summary>
    internal static class MissingAttributePlugin
    {
        public static string Path { get; } = System.IO.Path.GetFullPath(System.IO.Path.Combine(Metadata("Directory"), "Plugin", "bin", Metadata("Configuration"), "net8.0", "MissingAttributePlugin.dll"));

        // Everything else, McpPlugin too, is that of the test process.
        public static Assembly Load() => new AssemblyLoadContext("missing attributes", isCollectible: true).LoadFromAssemblyPath(Path);

        /// <summary>As Godot does: there is no file.</summary>
        public static Assembly LoadFromBytes()
        {
            using var file = File.OpenRead(Path);
            return new AssemblyLoadContext("missing attributes", isCollectible: true).LoadFromStream(file);
        }

        static string Metadata(string key)
            => typeof(MissingAttributePlugin).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().Single(x => x.Key == "MissingAttributePlugin" + key).Value!;
    }
}
