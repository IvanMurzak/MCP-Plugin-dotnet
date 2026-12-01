/*
┌────────────────────────────────────────────────────────────────────────┐
│  Author: Ivan Murzak (https://github.com/IvanMurzak)                   │
│  Repository: GitHub (https://github.com/IvanMurzak/MCP-Plugin-dotnet)  │
│  Copyright (c) 2026 Ivan Murzak                                        │
│  Licensed under the Apache License, Version 2.0.                       │
│  See the LICENSE file in the project root for more information.        │
└────────────────────────────────────────────────────────────────────────┘
*/

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using com.IvanMurzak.McpPlugin.Common.Model;
using com.IvanMurzak.ReflectorNet;
using Microsoft.Extensions.Logging.Abstractions;
using global::Rql;
using global::Rql.Execution;
using TypeInfo = global::Rql.Execution.TypeInfo;

namespace com.IvanMurzak.McpPlugin.Rql.Tests
{
    // ---------------------------------------------------------------- an engine

    public class FakeObject { public int Id { get; set; } public string Name { get; set; } = ""; }
    public class FakeNode : FakeObject { public FakeNode? Parent { get; set; } public Vec3 Position { get; set; } }
    public class FakeAsset : FakeObject { }

    public struct Vec3
    {
        public float x, y, z;
        public Vec3(float x, float y, float z) { this.x = x; this.y = y; this.z = z; }
        public override string ToString() => FormattableString.Invariant($"({x}, {y}, {z})");
    }

    /// <summary>Plain data without an adapter: JSON shows "Min" and "Size" of it, a literal can also set "Center".</summary>
    public struct Box3 { public Vec3 Min { get; set; } public Vec3 Size { get; set; } public Vec3 Center { get => Min; set => Min = value; } public double Weight { get; set; } }

    /// <summary>An engine struct that is no plain data: it refers to an object.</summary>
    public struct Hit { public Vec3 Point { get; set; } public FakeNode? Node { get; set; } [Obsolete] public int Old { get; set; } public FakeNode? Near => Node; public float Length => 1; public float Broken { get => throw new InvalidOperationException(); set { } } }

    /// <summary>A copy of it writes to what it refers to.</summary>
    public struct Module { public Vec3 At { get; set; } }

    /// <summary>No engine object, yet never built from a literal.</summary>
    public class Service { public int Level { get; set; } public string? Secret { get; set; } }

    /// <summary>A handle: nothing of it can be written.</summary>
    public struct Rid { private readonly int _value; public Rid(int value) { _value = value; } public int Value => _value; }

    /// <summary>What a tool takes to name a node: a name, a path, a $ref (as NodeRef / GameObjectRef).</summary>
    public sealed class NodeName { public string Text = ""; }

    public sealed class Vec3Adapter : NumericTupleAdapter<Vec3>
    {
        public override string Description => "Vec3: [x, y, z]";
        protected override string Expected => "(x, y, z) or [x, y, z]";
        protected override int Width => 3;
        protected override bool Arithmetic => true;
        protected override float Part(Vec3 v, int i) => i switch { 0 => v.x, 1 => v.y, _ => v.z };
        protected override Vec3? Make(float[] f) => f.Length == 3 ? new Vec3(f[0], f[1], f[2]) : null;
    }

    public sealed class FakeObjectAdapter : RqlTypeAdapter<FakeObject>
    {
        protected override void Members(MemberTable<FakeObject> m) { m.Identity("Id"); m.Display("Name"); }
        public override LiteralKind? LiteralKindOf(Type type) => LiteralKind.Engine;
        protected override bool? Alive(FakeObject o) => o.Id >= 0;

        public override AdapterOutcome TryCoerce(object? value, Type target, RqlKernel kernel, out object? result, out string? reason)
        {
            result = null;
            reason = value is string s ? $"no object named '{s}'." : null;
            return value is string ? AdapterOutcome.Failed : AdapterOutcome.NotHandled;
        }
    }

    public sealed class FakeAssetAdapter : RqlTypeAdapter<FakeAsset>
    {
        public override string Description => "an asset: \"res://…\"";
    }

    public sealed class ModuleAdapter : RqlTypeAdapter<Module> { protected override void Members(MemberTable<Module> m) => m.Untyped.WritesThrough(); }

    public sealed class ServiceAdapter : RqlTypeAdapter<Service>
    {
        protected override void Members(MemberTable<Service> m) => m.ExplicitOnly("Secret");
        public override LiteralKind? LiteralKindOf(Type type) => LiteralKind.Engine;
    }

    public sealed class Options { public int Size { get; set; } public int Hidden { get; set; } }
    public sealed class OptionsAdapter : RqlTypeAdapter<Options> { protected override void Members(MemberTable<Options> m) => m.ExplicitOnly("Hidden"); }

    public sealed class NodeNameAdapter : RqlTypeAdapter<NodeName>
    {
        public override string Description => "a node: its name or path";

        public override AdapterOutcome TryCoerce(object? value, Type target, RqlKernel kernel, out object? result, out string? reason)
        {
            reason = value is string { Length: 0 } ? "a node has a name" : null;
            result = value is string s ? new NodeName { Text = s } : value is FakeNode n ? new NodeName { Text = "#" + n.Id } : null;
            return reason != null ? AdapterOutcome.Failed : result == null ? AdapterOutcome.NotHandled : AdapterOutcome.Ok;
        }
    }

    // ---------------------------------------------------------------- its host

    /// <summary>A host with the base class's rules; <see cref="Texts"/> is one whose every hook is overridden.</summary>
    public class FakeHost : RqlHost
    {
        public FakeHost(AccessorMode mode = AccessorMode.Compiled) { Rql = NewEngine(mode); }

        public RqlEngine? Rql;
        public Action<Action> Main = action => action();
        public int MainCalls;

        public static RqlEngine NewEngine(AccessorMode mode = AccessorMode.Compiled)
        {
            var engine = new RqlEngine(mode) { RuntimeName = "fake" };
            foreach (var adapter in new RqlTypeAdapter[] { new Vec3Adapter(), new FakeObjectAdapter(), new FakeAssetAdapter(), new NodeNameAdapter(), new ModuleAdapter(), new ServiceAdapter(), new OptionsAdapter() }) engine.AddAdapter(adapter);
            engine.ResolveStableRef = (type, id) => id switch { "1" => Lamp, "2" => Asset, _ => null };
            engine.AddFunction("fake.find", args => args.Length == 1 && args[0] is "Lamp" ? Lamp : new RqlError("not-found", $"no node '{args[0]}'"));
            engine.Mutations.Enabled = true;
            return engine;
        }

        public static readonly FakeNode Lamp = new() { Id = 1, Name = "Lamp" };
        public static readonly FakeAsset Asset = new() { Id = 2, Name = "Wood" };

        protected internal override RqlEngine Engine => Rql ?? throw new InvalidOperationException("no engine");
        protected internal override void RunOnMainThread(Action action) { Interlocked.Increment(ref MainCalls); Main(action); }
        protected internal override bool IsEngineObject(Type type) => typeof(FakeObject).IsAssignableFrom(type);
        protected internal override bool IsEngineType(Type type) => IsEngineObject(type) || type == typeof(Vec3) || type == typeof(Box3) || type == typeof(Hit) || type == typeof(Rid) || type == typeof(Module);
        protected internal override bool IsPlainValue(Type type) => type == typeof(Vec3) || type == typeof(Box3) || type == typeof(PlainValueTests.Failing);
        protected internal override string RefExample => "FakeNode#1";
        protected internal override string? FindFunction => "fake.find";
    }

    /// <summary>Every text and rule of its own (as the engines' differ): JSON shows members, refusals keep the expression's error …</summary>
    public sealed class TextsHost : FakeHost
    {
        public TextsHost(AccessorMode mode = AccessorMode.Compiled) : base(mode) { }

        protected internal override string? HowToGive(Type type, TypeInfo info) => IsEngineObject(type) ? $"fake.find(\"{type.Name}\")" : null;
        protected internal override bool AcceptsRefObject(Type type) => true;
        protected internal override bool ExplainsPlainText => false;
        protected internal override string RefByNameHint(string name) => $"; find it with fake.find(\"{name}\")";
        protected internal override string Refusal(string? reason, string expected) => $"{reason} >> {expected}";
        protected internal override bool IsDataBlock(ContentBlock block, JsonNode data) => block.Type == Common.Consts.ContentType.Text;
        protected internal override bool IsPlainJson(JsonElement json) => base.IsPlainJson(json) || Regex.IsMatch(json.GetString()!, @"^\([-0-9., ]+\)$");
        protected internal override bool AcceptsNumberAsText(Type type) => true;
        protected internal override bool IsJsonKey(Type type) => type == typeof(Vec3);
        protected internal override string? ExpectedJson(TypeInfo info) => info.Type.Name;
        protected internal override string? JsonSchemaDescription(Type type) => "fake " + type.Name;
        protected internal override IReadOnlyList<KeyValuePair<string, MemberAccessor>>? JsonMembers(TypeInfo info) =>
            info.Type == typeof(Box3) ? NamedMembers(info, "min=Min", "Size", "Weight") : LiteralMembers(info);
    }

    // ---------------------------------------------------------------- the tools

    public enum Mode { Fast, Slow }
    public class Item { public string? name; public int count; }

    /// <summary>A main thread: work posted to it runs in order; a caller on it runs its work inline.</summary>
    public sealed class MainThreadQueue : IDisposable
    {
        private readonly BlockingCollection<Action> _work = new();
        private readonly Thread _thread;

        public MainThreadQueue()
        {
            _thread = new Thread(() => { foreach (var work in _work.GetConsumingEnumerable()) work(); }) { IsBackground = true };
            _thread.Start();
        }

        public bool IsCurrent => Thread.CurrentThread == _thread;

        public void Run(Action action)
        {
            if (IsCurrent) { action(); return; }
            Post(action).GetAwaiter().GetResult();
        }

        public Task Post(Action action)
        {
            var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            _work.Add(() =>
            {
                try { action(); done.SetResult(true); }
                catch (Exception e) { done.SetException(e); }
            });
            return done.Task;
        }

        public void Dispose() => _work.CompleteAdding();
    }

    public static class Calls
    {
        public static readonly TimeSpan Limit = TimeSpan.FromSeconds(30);

        public static T Take<T>(T value) => value;

        /// <summary>A method with one parameter of <paramref name="type"/> that returns it.</summary>
        public static MethodInfo Taking(Type type) => typeof(Calls).GetMethod(nameof(Take))!.MakeGenericMethod(type);

        public static bool TryConvert(RqlToolBinding binding, Type type, string json, out object? value)
        {
            var method = Taking(type);
            return binding.TryConvert(method, method.GetParameters()[0], JsonDocument.Parse(json).RootElement, out value);
        }

        public static McpToolManager Manager(Reflector? reflector = null, params (string name, MethodInfo method)[] methods)
        {
            reflector ??= new Reflector();
            var tools = new ToolRunnerCollection(reflector, null);
            foreach (var (name, method) in methods) tools[name] = RunTool.CreateFromStaticMethod(reflector, null, name, method);
            return new McpToolManager(NullLogger<McpToolManager>.Instance, reflector, tools);
        }

        public static async Task<string> Call(McpToolManager manager, string tool, string argsJson)
        {
            var args = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(argsJson)!;
            var response = (await manager.RunCallTool(new RequestCallTool(Guid.NewGuid().ToString(), tool, args))).Value!;
            return response.Status + ": " + Text(response);
        }

        public static string Text(ResponseCallTool response) => string.Join("\n--\n", response.Content.Select(c => c.Type == Common.Consts.ContentType.Text ? c.Text : "<" + c.Type + ">"));
    }
}
