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
using System.Linq;
using System.Reflection;
#if NET5_0_OR_GREATER
using System.Runtime.Loader;
#endif
using com.IvanMurzak.ReflectorNet.Utils;
using Microsoft.Extensions.Logging;

namespace com.IvanMurzak.McpPlugin
{
    // What a plugin compiled against ReflectorNet 5 meets: ReflectorNet's types are part of McpPlugin, and its object layer
    // (SerializedMember, reflection converters, Reflector.Converters) is gone. Each case is one log line that says what to do.
    public partial class McpPluginBuilder
    {
        /// <summary>Where the log lines about the move send a plugin's author.</summary>
        internal const string MigrationGuideUrl = "https://github.com/IvanMurzak/MCP-Plugin-dotnet/blob/main/docs/migration-reflectornet.md";

        const string ReflectorNetName = AssemblyUtils.ReflectorNetName;

        readonly Dictionary<Assembly, UnloadableParts> _unloadable = new();

        /// <summary>What of one scanned assembly could not be loaded.</summary>
        sealed class UnloadableParts
        {
            /// <summary>The types and assemblies it needs that are missing.</summary>
            public readonly SortedSet<string> Missing = new(StringComparer.Ordinal);

            /// <summary>Its types and methods that were skipped, as far as the runtime names them.</summary>
            public readonly SortedSet<string> Skipped = new(StringComparer.Ordinal);

            /// <summary>The runtime left out types, which it does not name.</summary>
            public bool LeftOutTypes;
        }

        /// <summary>The types of <paramref name="assembly"/> that load; what is missing for the others goes into the report.</summary>
        Type[] LoadTypes(Assembly assembly)
        {
            var types = AssemblyUtils.GetAssemblyTypes(assembly, out var missing);
            if (missing.Count > 0)
            {
                var unloadable = UnloadableOf(assembly);
                unloadable.Missing.UnionWith(missing);
                unloadable.LeftOutTypes = true;
            }
            return types;
        }

        UnloadableParts UnloadableOf(Assembly assembly)
        {
            if (!_unloadable.TryGetValue(assembly, out var unloadable))
                _unloadable[assembly] = unloadable = new UnloadableParts();
            return unloadable;
        }

        void RecordUnloadable(Assembly assembly, Exception error, string? skipped)
        {
            var unloadable = UnloadableOf(assembly);
            unloadable.Missing.Add(AssemblyUtils.MissingName(error));
            if (skipped != null)
                unloadable.Skipped.Add(skipped);
        }

        void ReportUnloadable()
        {
            foreach (var entry in _unloadable)
            {
                var assembly = entry.Key;
                var unloadable = entry.Value;

                // An assembly that does not use McpPlugin or ReflectorNet has no tools to lose.
                var usesReflectorNet = AssemblyUtils.References(assembly, ReflectorNetName);
                var mayHaveTools = usesReflectorNet || AssemblyUtils.References(assembly, typeof(McpPluginBuilder).Assembly.GetName().Name!);
                var advice = usesReflectorNet && unloadable.Missing.Any(IsOfReflectorNet)
                    ? " Types of ReflectorNet's object layer (SerializedMember, reflection converters) no longer exist: rebuild the assembly against this version of McpPlugin. See " + MigrationGuideUrl
                    : string.Empty;

                _logger?.Log(mayHaveTools ? LogLevel.Warning : LogLevel.Debug,
                    "Assembly '{Assembly}' cannot be loaded completely. Missing: {Missing}. Skipped: {Skipped}.{Advice}",
                    assembly.GetName().Name, string.Join(", ", unloadable.Missing),
                    unloadable.Skipped.Count == 0 ? "the types that need them" : string.Join(", ", unloadable.LeftOutTypes ? unloadable.Skipped.Append("and the types that need what is missing") : unloadable.Skipped), advice);
            }
            _unloadable.Clear();
        }

        static bool IsOfReflectorNet(string missing)
            => missing == ReflectorNetName || missing.Contains("com.IvanMurzak.ReflectorNet.", StringComparison.Ordinal); // a type, or the message that names a member's

        /// <summary>One line for all modules: a warning when one was compiled against ReflectorNet, whose value converters are gone.</summary>
        void ReportModules(IReadOnlyCollection<IReflectorModule> modules)
        {
            var old = modules.Any(module => AssemblyUtils.References(module.GetType().Assembly, ReflectorNetName));
            _logger?.Log(old ? LogLevel.Warning : LogLevel.Information,
                "Reflector modules found: {Modules}. They still run, but value converters (Reflector.Converters) are no longer used for tools. "
                + "Tools with a tool binding (Unity, Godot, Brutal) need an RQL adapter (IRqlModule) instead; other tools, prompts and resources use a JSON converter: "
                + "Reflector.JsonSerializer.AddConverter. See {Url}",
                string.Join(", ", modules.Select(module => module.GetType().FullName)), MigrationGuideUrl);
        }

        /// <summary>Whether code of a plugin failed because a member or type it uses is gone; <paramref name="missing"/> says which.</summary>
        static bool IsMissing(Exception error, out Exception missing)
        {
            missing = error;
            while ((missing is TargetInvocationException || missing is TypeInitializationException) && missing.InnerException is Exception inner)
                missing = inner;
            return missing is MissingMemberException || AssemblyUtils.IsLoadFailure(missing);
        }

        /// <summary>True, and logged, when a module compiled against ReflectorNet failed because a member or type it uses is gone.</summary>
        bool ReportRemovedMember(Type module, Exception error)
        {
            if (!IsMissing(error, out error))
                return false;
            if (!AssemblyUtils.References(module.Assembly, ReflectorNetName))
                return false;

            _logger?.LogError(
                "Reflector module '{Module}' of assembly '{Assembly}' failed and was skipped: it uses something that this version of McpPlugin does not have ({Error}). "
                + "Remove what it registers in Reflector.Converters (for tools with a tool binding, as in Unity, Godot and Brutal, an RQL adapter: IRqlModule; else Reflector.JsonSerializer.AddConverter) and rebuild it against this version of McpPlugin. See {Url}",
                module.FullName, module.Assembly.GetName().Name, AssemblyUtils.OneLine(error.Message), MigrationGuideUrl);
            _logger?.LogDebug(error, "Reflector module '{Module}'", module.FullName);
            return true;
        }

        /// <summary>
        /// Warns when a scanned assembly uses a ReflectorNet that still has its own types: they are not the types of this McpPlugin,
        /// so the MainThread or JSON converter it sets there is never seen. Looks only at what is loaded and at metadata.
        /// </summary>
        void ReportOldReflectorNet()
        {
            if (_logger == null)
                return;

            var loaded = AssemblyUtils.AllAssemblies
                .Where(assembly => assembly.FullName?.StartsWith(ReflectorNetName + ",", StringComparison.Ordinal) == true)
                .ToList();
            if (loaded.Count == 0)
                return;

            var users = _toolAssemblies.Concat(_promptAssemblies).Concat(_resourceAssemblies).Concat(_skillAssemblies).Concat(_reflectorModuleAssemblies)
                .Concat(_toolTypes.Concat(_promptTypes).Concat(_resourceTypes).Concat(_skillTypes).Select(type => type.Assembly))
                .Distinct()
                .Where(assembly => !_ignoreConfig.IsIgnored(assembly) && AssemblyUtils.References(assembly, ReflectorNetName))
                .Select(assembly => (Assembly: assembly, ReflectorNet: BoundTo(assembly, loaded)))
                .Where(user => HasOwnTypes(user.ReflectorNet))
                .ToList();
            if (users.Count == 0)
                return;

            _logger.LogWarning(
                "An old ReflectorNet is loaded ({ReflectorNet}) and used by: {Assemblies}. Its types are not those of this McpPlugin, so what these assemblies set there "
                + "(MainThread.Instance, JSON converters) has no effect. Replace com.IvanMurzak.ReflectorNet with its last version (type forwards), or remove it and rebuild against com.IvanMurzak.McpPlugin. See {Url}",
                users[0].ReflectorNet!.FullName, string.Join(", ", users.Select(user => user.Assembly.GetName().Name)), MigrationGuideUrl);
        }

        static Assembly? BoundTo(Assembly user, List<Assembly> loaded)
        {
#if NET5_0_OR_GREATER
            // Several load contexts may have one each: its own one, else the default one.
            var context = AssemblyLoadContext.GetLoadContext(user);
            return loaded.FirstOrDefault(assembly => AssemblyLoadContext.GetLoadContext(assembly) == context)
                ?? loaded.FirstOrDefault(assembly => AssemblyLoadContext.GetLoadContext(assembly) == AssemblyLoadContext.Default);
#else
            return loaded[0];
#endif
        }

        // The facade has no types, it references the assembly they moved to.
        static bool HasOwnTypes(Assembly? reflectorNet)
        {
            try
            {
                return reflectorNet != null
                    && !AssemblyUtils.References(reflectorNet, typeof(ReflectorNet.Reflector).Assembly.GetName().Name!)
                    && reflectorNet.GetType(typeof(ReflectorNet.Reflector).FullName!, throwOnError: false) != null;
            }
            catch (Exception ex) when (AssemblyUtils.IsLoadFailure(ex))
            {
                return false;
            }
        }
    }
}
