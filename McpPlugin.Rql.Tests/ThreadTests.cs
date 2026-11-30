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
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using com.IvanMurzak.McpPlugin.Common.Model;
using com.IvanMurzak.ReflectorNet;
using global::Rql.Execution;
using Shouldly;
using Xunit;

namespace com.IvanMurzak.McpPlugin.Rql.Tests
{
    public class ThreadTests
    {
        static readonly (string, System.Reflection.MethodInfo)[] Tools = { ("vector", Calls.Taking(typeof(Vec3))), ("item", Calls.Taking(typeof(Item))), ("node", Calls.Taking(typeof(FakeNode))) };

        static async Task<string> Listed(IToolManager manager) =>
            string.Join("\n", ((McpToolManager)manager).RunListTool(new RequestListTool()) is var list ? (await list).Value!.OrderBy(t => t.Name).Select(t => t.Name + " " + t.Description + " " + t.InputSchema.GetRawText()) : Array.Empty<string>());

        [Fact]
        public async Task ListingToolsDoesNotNeedTheMainThreadAfterInstall()
        {
            using var main = new MainThreadQueue();
            var host = new FakeHost { Main = main.Run };
            var manager = Calls.Manager(null, Tools);
            await main.Post(() => new RqlToolBinding(host).Install(manager, ToolTextEscaping.Minimal));
            using var release = new ManualResetEventSlim();
            var busy = main.Post(() => release.Wait(Calls.Limit)); // the main thread does something else
            var calls = host.MainCalls;
            var text = await Task.Run(() => Listed(manager)).WaitAsync(Calls.Limit);
            release.Set();
            await busy;
            text.ShouldContain("RQL: Vec3");
            text.ShouldNotContain("$defs");
            host.MainCalls.ShouldBe(calls);
        }

        // A tool added after Install: its signature is built when it is first asked for, here on a background thread that then
        // waits for the main thread, which meanwhile asks for the same signature.
        [Fact]
        public async Task AToolAddedLaterIsDescribedWhileTheMainThreadAsksForItToo()
        {
            using var main = new MainThreadQueue();
            using var describing = new ManualResetEventSlim();
            var host = new FakeHost();
            host.Main = action => { describing.Set(); main.Run(action); };
            var manager = Calls.Manager();
            new RqlToolBinding(host).Install(manager, ToolTextEscaping.Minimal);
            manager.AddTool("late", RunTool.CreateFromStaticMethod(new Reflector(), null, "late", Calls.Taking(typeof(Vec3))));

            Task<string>? background = null;
            var onMain = main.Post(() =>
            {
                background = Task.Run(() => Listed(manager));
                describing.Wait(Calls.Limit).ShouldBeTrue(); // the background thread is waiting for this one
                Listed(manager).GetAwaiter().GetResult().ShouldContain("RQL: Vec3");
            });
            await onMain.WaitAsync(Calls.Limit);
            (await background!.WaitAsync(Calls.Limit)).ShouldContain("RQL: Vec3");
        }

        [Fact]
        public async Task EverythingWorksFromTheMainThreadItself()
        {
            using var main = new MainThreadQueue();
            var host = new FakeHost { Main = main.Run };
            var manager = Calls.Manager(null, Tools);
            await main.Post(() =>
            {
                new RqlToolBinding(host).Install(manager, ToolTextEscaping.Minimal);
                Calls.Call(manager, "node", "{\"value\": \"fake.find('Lamp')\"}").GetAwaiter().GetResult().ShouldBe("Success: FakeNode#1(Lamp)");
            }).WaitAsync(Calls.Limit);
            (await Calls.Call(manager, "node", "{\"value\": \"fake.find('Lamp')\"}").WaitAsync(Calls.Limit)).ShouldBe("Success: FakeNode#1(Lamp)");
            (await Calls.Call(manager, "item", "{\"value\": {\"nope\": 1}}").WaitAsync(Calls.Limit)).ShouldEndWith("'value': no member 'nope' on Item. Expected Item {name string, count int}");
        }

        [Fact]
        public async Task ManyThreadsConvertDescribeAndPresentAtOnce()
        {
            using var main = new MainThreadQueue();
            var host = new FakeHost { Main = main.Run };
            var binding = new RqlToolBinding(host);
            var reflector = new Reflector();
            reflector.JsonSerializer.AddConverter(new RqlJsonConverter(host));
            var types = new[] { typeof(Vec3), typeof(Item), typeof(FakeNode), typeof(List<Vec3>), typeof(Dictionary<string, Item>), typeof(Box3) };
            var expected = types.ToDictionary(t => t, t => Describe(new RqlToolBinding(new FakeHost()), t));
            static string Describe(RqlToolBinding binding, Type type) => binding.Describe("t", Calls.Taking(type), "d") is { } s ? s.Description + s.InputSchema.ToJsonString() : "";

            await Task.WhenAll(Enumerable.Range(0, 16).Select(worker => Task.Run(() =>
            {
                for (var i = 0; i < 200; i++)
                {
                    var type = types[(worker + i) % types.Length];
                    Describe(binding, type).ShouldBe(expected[type]);
                    if (i % 50 == 0) binding.Reset();
                    binding.Escaping = (ToolTextEscaping)(i % 3);
                    var method = Calls.Taking(typeof(Vec3));
                    binding.TryConvert(method, method.GetParameters()[0], JsonDocument.Parse($"[{worker}, {i}, 3]").RootElement, out var value).ShouldBeTrue();
                    value.ShouldBe(new Vec3(worker, i, 3));
                    Should.Throw<ArgumentException>(() => binding.TryConvert(method, method.GetParameters()[0], JsonDocument.Parse($"[{i}]").RootElement, out _)).Message.ShouldStartWith("'value': expected (x, y, z)");
                    Calls.Text(binding.Result(method, value)!).ShouldBe($"({worker}, {i}, 3)");
                    System.Text.Json.JsonSerializer.Serialize(value, reflector.JsonSerializerOptions).ShouldBe($"\"({worker}, {i}, 3)\"");
                    System.Text.Json.JsonSerializer.Deserialize<FakeNode>("\"ref('FakeNode#1')\"", reflector.JsonSerializerOptions).ShouldBeSameAs(FakeHost.Lamp);
                }
            }))).WaitAsync(Calls.Limit);
        }

        [Fact]
        public async Task TwoPluginsInOneProcessKeepTheirOwnRules()
        {
            var other = new TextsHost();
            other.Rql!.ResolveStableRef = (type, id) => new FakeNode { Id = int.Parse(id), Name = "other" };
            var one = Calls.Manager(null, Tools);
            var two = Calls.Manager(null, Tools);
            new RqlToolBinding(new FakeHost()).Install(one, ToolTextEscaping.Minimal);
            new RqlToolBinding(other).Install(two, ToolTextEscaping.Ascii);
            for (var i = 0; i < 2; i++) // the same methods, in turn
            {
                (await Calls.Call(one, "node", "{\"value\": \"ref('FakeNode#1')\"}")).ShouldBe("Success: FakeNode#1(Lamp)");
                (await Calls.Call(two, "node", "{\"value\": \"ref('FakeNode#1')\"}")).ShouldBe("Success: FakeNode#1(other)");
                (await Calls.Call(one, "vector", "{\"value\": [1]}")).ShouldEndWith(". Expected Vec3 — Vec3: [x, y, z]");
                (await Calls.Call(two, "vector", "{\"value\": [1]}")).ShouldEndWith(" >> Vec3 — Vec3: [x, y, z]");
                (await Listed(one)).ShouldContain("FakeNode — ref(\"FakeNode#12\") from a query");
                (await Listed(two)).ShouldContain("FakeNode — fake.find(\"FakeNode\")");
            }
        }

        [Fact]
        public async Task AToolWhoseDescriptionFailsKeepsReflectorNetsAndTheOthersAreBound()
        {
            var host = new FakeHost();
            host.Rql!.AddAdapter(new FailingItemAdapter());
            var manager = Calls.Manager(null, Tools);
            new RqlToolBinding(host).Install(manager, ToolTextEscaping.Minimal);
            var lines = (await Listed(manager)).Split('\n');
            lines.Single(l => l.StartsWith("item ")).ShouldContain("$defs");
            string.Join("\n", lines).ShouldContain("\nvector Argument types");
        }

        sealed class FailingItemAdapter : RqlTypeAdapter<Item> { public override string Description => throw new InvalidOperationException("no text"); }

        [Fact]
        public void AnErrorOfTheMainThreadReachesTheCaller()
        {
            var binding = new RqlToolBinding(new FakeHost { Main = _ => throw new TimeoutException("the main thread is blocked") });
            var method = Calls.Taking(typeof(Vec3));
            foreach (var call in new Action[]
            {
                () => binding.Describe("t", method, null),
                () => binding.TryConvert(method, method.GetParameters()[0], JsonDocument.Parse("[1,2,3]").RootElement, out _),
                () => binding.Result(method, new Vec3()),
            })
                Should.Throw<TimeoutException>(call).Message.ShouldBe("the main thread is blocked");
        }
    }
}
