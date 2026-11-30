/*
┌────────────────────────────────────────────────────────────────────────┐
│  Author: Ivan Murzak (https://github.com/IvanMurzak)                   │
│  Repository: GitHub (https://github.com/IvanMurzak/MCP-Plugin-dotnet)  │
│  Copyright (c) 2026 Ivan Murzak                                        │
│  Licensed under the Apache License, Version 2.0.                       │
│  See the LICENSE file in the project root for more information.        │
└────────────────────────────────────────────────────────────────────────┘
*/

#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Text.Json;
using Shouldly;
using Xunit;

namespace com.IvanMurzak.McpPlugin.Rql.Tests
{
    /// <summary>The binding keeps no collectible context alive: with everything inside it (Godot), or only the tools' types.</summary>
    [Collection("unload")]
    public class UnloadTests
    {
        [Theory, InlineData(true), InlineData(false)]
        public void ItUnloads(bool inside)
        {
            var context = Run(inside);
            for (var i = 0; context.IsAlive && i < 30; i++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
            }
            context.IsAlive.ShouldBeFalse();
        }

        // The plugin's binding outlives the assembly of a tool that it described.
        [Fact]
        public void ADescribedToolUnloads()
        {
            var host = new FakeHost();
            var binding = new RqlToolBinding(host);
            var context = Describe(binding, host);
            for (var i = 0; context.IsAlive && i < 30; i++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
            }
            context.IsAlive.ShouldBeFalse();
            GC.KeepAlive(binding);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static WeakReference Describe(RqlToolBinding binding, FakeHost host)
        {
            var context = new Context(false);
            var assembly = context.LoadFromAssemblyPath(typeof(UnloadTests).Assembly.Location);
            var method = assembly.GetType(typeof(UnloadScenario).FullName!)!.GetMethod(nameof(UnloadScenario.Tool))!;
            var described = binding.Describe("t", method, null);
            described.ShouldNotBeNull();
            binding.Describe("t", method, null).ShouldBeSameAs(described);
            host.Rql = FakeHost.NewEngine(); // the host's new engine, whose type model knows nothing of it
            _ = host.EngineNow;
            context.Unload();
            return new WeakReference(context);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static WeakReference Run(bool inside)
        {
            var context = new Context(inside);
            var assembly = context.LoadFromAssemblyPath(typeof(UnloadTests).Assembly.Location);
            try { assembly.GetType(typeof(UnloadScenario).FullName!)!.GetMethod(nameof(UnloadScenario.Run))!.Invoke(null, null); }
            catch (TargetInvocationException e) { throw new InvalidOperationException(e.InnerException!.ToString()); }
            context.Unload();
            return new WeakReference(context);
        }

        private sealed class Context : AssemblyLoadContext
        {
            private readonly bool _inside;
            public Context(bool inside) : base(isCollectible: true) { _inside = inside; }
            protected override Assembly? Load(AssemblyName name)
            {
                var path = Path.Combine(AppContext.BaseDirectory, name.Name + ".dll");
                var ours = name.Name!.StartsWith("McpPlugin", StringComparison.Ordinal) || name.Name.StartsWith("Rql", StringComparison.Ordinal) || name.Name.StartsWith("com.IvanMurzak", StringComparison.Ordinal);
                return _inside && ours && File.Exists(path) ? LoadFromAssemblyPath(path) : null;
            }
        }
    }

    /// <summary>Alone: what looks at every loaded type holds their assemblies until it is done.</summary>
    [CollectionDefinition("unload", DisableParallelization = true)]
    public sealed class UnloadCollection { }

    public static class UnloadScenario
    {
        public enum Kind { One, Two }
        public class Thing { public int Count { get; set; } public Kind Kind { get; set; } public List<Thing>? Parts { get; set; } public Dictionary<string, Kind>? Map { get; set; } public DateTime At { get; set; } }

        public static int Tool(Thing thing) => thing.Count;

        public abstract class Base { public int N { get; set; } }
        public class Derived : Base { }

        public static void Run()
        {
            var binding = new RqlToolBinding(new FakeHost());
            for (var i = 0; i < 2; i++)
            {
                foreach (var value in new object[] { new Thing { Count = 1, Parts = new() { new() } }, new[] { new Thing(), new Thing() }, Kind.Two, new List<Kind> { Kind.One }, new { a = 1 }, FakeHost.Lamp, new Vec3(1, 2, 3), 5 })
                    binding.TryPresent(value, out _).ShouldBeTrue();
                // What names types and looks them up.
                binding.TryPresent(new Derived { N = 1 }, typeof(Base), out var text).ShouldBeTrue();
                text.ShouldStartWith("{$type:");
                Calls.TryConvert(binding, typeof(Base), JsonSerializer.Serialize(text), out var back).ShouldBeTrue();
                back.ShouldBeOfType<Derived>();
                // For any value a name finds the copy that stays: the other one shows none.
                binding.TryPresent(new Derived { N = 1 }, typeof(object), out var any).ShouldBeTrue();
                Calls.TryConvert(binding, typeof(object), JsonSerializer.Serialize("{$type: \"" + typeof(Derived).FullName + "\"}"), out _).ShouldBeTrue();
                Calls.TryConvert(binding, typeof(NodeName), "\"Enemy#2\"", out _).ShouldBeTrue();
                foreach (var (type, json) in new[] { (typeof(Thing), "{\"Count\": 1, \"Kind\": \"Two\", \"Map\": {\"a\": \"One\"}}"), (typeof(Kind), "\"One\""), (typeof(List<Thing>), "[{\"Count\": 2}]"), (typeof(Vec3), "[1, 2, 3]"), (typeof(int), "5") })
                    Calls.TryConvert(binding, type, json, out _).ShouldBeTrue();
            }
        }
    }
}
