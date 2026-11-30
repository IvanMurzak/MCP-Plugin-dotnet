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
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using com.IvanMurzak.McpPlugin.Common.Model;
using global::Rql;
using global::Rql.Execution;
using Shouldly;
using Xunit;

namespace com.IvanMurzak.McpPlugin.Rql.Tests
{
    public class ResultTests
    {
        public class Tree { public string? name; public List<Tree>? children; public Dictionary<string, int>? counts; public FakeNode? node; }
        public class Failing { public int Id => 1; }

        sealed class FailingAdapter : RqlTypeAdapter<Failing> { protected override JsonNode? Encode(Failing value, EncodeContext context) => throw new InvalidOperationException("no JSON of it"); }

        static readonly System.Reflection.MethodInfo Method = Calls.Taking(typeof(int));

        static string Result(RqlToolBinding binding, object? value) => binding.Result(Method, value) is { } r ? r.Status + ": " + Calls.Text(r) : "null";

        static readonly Dictionary<string, (object? value, string expected)> Values = new()
        {
            ["null"] = (null, "null"),
            ["text"] = ("a|b\n\"c\"", "Success: a|b\n\"c\""),
            ["empty text"] = ("", "Success: "),
            ["number"] = (3, "Success: 3"),
            ["float"] = (1.5f, "Success: 1.5"),
            ["bool"] = (true, "Success: true"),
            ["enum"] = (Mode.Slow, "Success: Slow"),
            ["vector"] = (new Vec3(1, 2.5f, 3), "Success: (1, 2.5, 3)"),
            ["object"] = (new Item { name = "a", count = 2 }, "Success: {name:a,count:2}"),
            ["engine object"] = (FakeHost.Lamp, "Success: FakeNode#1(Lamp)"),
            ["list of text"] = (new[] { "a", "b,c" }, "Success: 2 results\na\nb,c"),
            ["empty list"] = (new List<int>(), "Success: 0 results"),
            ["rows"] = (new List<Item> { new() { name = "a", count = 1 }, new() { name = "b|c" }, new() { name = "" } }, "Success: 3 results\nname|count\na|1\n\"b|c\"|0\n\"\"|0"),
            ["one row"] = (new List<Item> { new() { name = "a" } }, "Success: 1 result\n{name:a,count:0}"),
            ["one column"] = (new[] { new { a = 1 }, new { a = 2 } }, "Success: 2 results\n{a:1}\n{a:2}"),
            ["engine objects"] = (new FakeObject[] { FakeHost.Lamp, FakeHost.Asset }, "Success: 2 results\n$ref|name\nFakeNode#1|Lamp\nFakeAsset#2|Wood"),
            ["nested"] = (new Tree { name = "a", children = new() { new() { name = "b" } }, counts = new() { ["x"] = 1 }, node = FakeHost.Lamp },
                "Success: {name:a,children:[{name:b,children:null,counts:null,node:null}],counts:{x:1},node:FakeNode#1(Lamp)}"),
            ["lists of lists"] = (new[] { new[] { 1, 2 }, new[] { 3 } }, "Success: 2 results\n[1,2]\n[3]"),
        };

        public static IEnumerable<object[]> ValueNames => Values.Keys.Select(k => new object[] { k });

        [Theory]
        [MemberData(nameof(ValueNames))]
        public void AValueReadsAsAQueryResult(string name)
        {
            var binding = new RqlToolBinding(new FakeHost());
            Result(binding, Values[name].value).ShouldBe(Values[name].expected);
            binding.TryPresent(Values[name].value, out var text).ShouldBeTrue();
            text.ShouldBe(name == "null" ? "null" : Values[name].expected.Substring("Success: ".Length));
        }

        [Fact]
        public void ALargeListIsShortenedAndSaysSo()
        {
            var text = Result(new RqlToolBinding(new FakeHost()), Enumerable.Range(0, 50_000).Select(i => new Item { name = "item number " + i, count = i }).ToList());
            var lines = text.Split('\n');
            lines[0].ShouldBe($"Success: {lines.Length - 2} results (of 50000)");
            lines.Length.ShouldBeInRange(100, 49_000);
            lines[2].ShouldBe("item number 0|0");
            lines[^1].ShouldBe($"item number {lines.Length - 3}|{lines.Length - 3}");
        }

        // A value that is shortened says where and how to read the rest, in every form of a result.
        [Fact]
        public void AShortenedValueSaysSo()
        {
            var binding = new RqlToolBinding(new FakeHost());
            var text = new string('x', 40_000);
            foreach (var value in new object[] { new { text, count = 1 }, new[] { new { text, count = 1 } }, new[] { new { text, count = 1 }, new { text = "a", count = 2 } } })
            {
                var shown = Result(binding, value);
                shown.ShouldContain("…+");
                shown.Split("warning output-truncated: a value is limited to 32768 bytes").Length.ShouldBe(2);
                shown.ShouldContain("at text — hint: ");
            }
            Result(binding, new[] { new { a = 1, b = 2 }, new { a = 3, b = 4 } }).ShouldNotContain("warning");
        }

        [Fact]
        public void DeepAndCyclicValuesEnd()
        {
            var tree = new Tree { name = "0" };
            var cyclic = tree;
            for (var i = 1; i < 50; i++) cyclic = (cyclic.children = new() { new() { name = i.ToString() } })[0];
            cyclic.children = new() { tree };
            Result(new RqlToolBinding(new FakeHost()), tree).ShouldStartWith("Success: {name:\"0\",children:[{name:\"1\"");
        }

        public static class FailingTool { public static Failing Make() => new(); }

        [Fact]
        public async Task AValueThatCannotBePresentedIsAnError()
        {
            var host = new FakeHost();
            host.Rql!.AddAdapter(new FailingAdapter());
            var manager = Calls.Manager(null, ("make", typeof(FailingTool).GetMethod(nameof(FailingTool.Make))!));
            new RqlToolBinding(host).Install(manager, ToolTextEscaping.Minimal);
            var text = await Calls.Call(manager, "make", "{}");
            text.ShouldStartWith("Error: ");
            text.ShouldContain("no JSON of it");
        }

        [Fact]
        public void AFailedQueryResultShowsItsError()
        {
            var failed = new QueryResult { Ok = false, Items = new() { JsonNode.Parse("{\"a\":1,\"b\":2}"), JsonNode.Parse("{\"a\":1,\"b\":2}") } };
            failed.Diagnostics.Add(Diagnostic.Error("type-mismatch", "no such thing"));
            new RqlToolBinding(new FakeHost()).Show(failed).ShouldContain("no such thing");
        }

        // ------------------------------------------------------------ structured content

        [Theory]
        [InlineData("""{"result": [{"name": "a", "count": 1}, {"name": "b", "count": null}]}""", "name | count\na | 1\nb | ")]
        [InlineData("""{"result": null}""", "null")]
        [InlineData("""{"result": 1, "more": "x,y"}""", "result: 1\nmore: \"x,y\"")]
        [InlineData("""{"a": {"b": [1, {"c": true}], "d": {}}, "e": [], "k y": "plain"}""", "a: {b: [1, {c: true}]}\n\"k y\": plain")]
        [InlineData("""{"items": [{"a": 1}, {"b": "x"}], "deep": [{"a": [1]}, {"a": []}]}""", "items:\na | b\n1 | \n | x\ndeep: [{a: [1]}, {}]")]
        [InlineData("""["a", "", " b", "true", "1.5", "c:d"]""", "[a, \"\", \" b\", \"true\", \"1.5\", \"c:d\"]")]
        [InlineData("{}", "{}")]
        [InlineData("5", "5")]
        public void StructuredContentIsCompactText(string json, string expected)
        {
            var response = new ResponseCallTool { StructuredContent = JsonNode.Parse(json), Content = new() };
            var shown = new RqlToolBinding(new FakeHost()).Result(Method, response)!;
            shown.StructuredContent.ShouldBeNull();
            Calls.Text(shown).ShouldBe(expected);
        }

        [Theory]
        [InlineData(false, "a: 1\n--\na caption\n--\n<resource>\n--\n<image>")] // only the JSON copies of the data go
        [InlineData(true, "a: 1\n--\n<resource>\n--\n<image>")] // the host drops every text
        public void OtherBlocksOfAStructuredResultStay(bool texts, string expected)
        {
            var response = new ResponseCallTool
            {
                StructuredContent = JsonNode.Parse("{\"a\":1}"),
                Content = new()
                {
                    new ContentBlock { Type = Common.Consts.ContentType.Text, Text = "a caption" },
                    new ContentBlock { Type = Common.Consts.ContentType.Text, Text = "{\"a\":1}" },
                    new ContentBlock { Type = Common.Consts.ContentType.Text, MimeType = Common.Consts.MimeType.TextJson, Text = "{ \"a\": 1 }" },
                    new ContentBlock { Type = "resource", MimeType = Common.Consts.MimeType.TextJson, Text = "{\"a\":1}" },
                    new ContentBlock { Type = "image", Data = "AQ==", MimeType = Common.Consts.MimeType.ImagePng },
                },
            };
            Calls.Text(new RqlToolBinding(texts ? new TextsHost() : new FakeHost()).Result(Method, response)!).ShouldBe(expected);
        }

        [Fact]
        public void AResponseWithoutStructuredContentIsNotTouched()
        {
            var response = ResponseCallTool.Image(new byte[] { 1 }, Common.Consts.MimeType.ImagePng, "caption");
            var before = response.Content.ToList();
            new RqlToolBinding(new FakeHost()).Result(Method, response).ShouldBeNull();
            response.Content.ShouldBe(before);
        }

        // ------------------------------------------------------------ escaping

        [Theory]
        [InlineData(ToolTextEscaping.Minimal, "\"é+<|x\"", "é+<x")]
        [InlineData(ToolTextEscaping.Ascii, "\"\\u00e9+<|x\"", "\"\\u00e9+<x\"")]
        [InlineData(ToolTextEscaping.Json, "\"\\u00E9\\u002B\\u003C|x\"", "\"\\u00E9\\u002B\\u003Cx\"")]
        public void QuotedTextFollowsTheEscaping(ToolTextEscaping escaping, string row, string inline)
        {
            var binding = new RqlToolBinding(new FakeHost());
            binding.Escaping.ShouldBe(ToolTextEscaping.Minimal);
            binding.Install(null, escaping);
            binding.Escaping.ShouldBe(escaping);
            Result(binding, new List<Item> { new() { name = "é+<|x" }, new() { name = "b" } }).ShouldBe($"Success: 2 results\nname|count\n{row}|0\nb|0");
            Calls.Text(binding.Result(Method, ResponseCallTool.SuccessStructured(JsonNode.Parse("{\"a\":\"é+<x\"}")))!).ShouldBe("a: " + inline);
        }

        // ------------------------------------------------------------ an engine's own result

        sealed class OwnResultBinding : RqlToolBinding
        {
            public OwnResultBinding(RqlHost host) : base(host) { }
            public override ResponseCallTool? Result(System.Reflection.MethodInfo method, object? value) =>
                value is Version v && TryPresent(new Item { name = "v", count = v.Major }, out var text) ? ResponseCallTool.Success("version " + text) : base.Result(method, value);
        }

        [Fact]
        public void ABindingCanShowItsOwnResultType()
        {
            var binding = new OwnResultBinding(new FakeHost());
            Result(binding, new Version(3, 1)).ShouldBe("Success: version {name:v,count:3}");
            Result(binding, 5).ShouldBe("Success: 5");
        }

        // A JsonValue made of a .NET value is a text only once it is written.
        [Fact]
        public void StructuredContentThatAToolBuilt_IsShown()
        {
            var binding = new RqlToolBinding(new FakeHost());
            var one = new JsonObject { ["at"] = DateTime.UnixEpoch, ["id"] = Guid.Empty, ["letter"] = 'x', ["span"] = JsonValue.Create(TimeSpan.Zero), ["mode"] = JsonValue.Create(Mode.Slow), ["link"] = JsonValue.Create(new Uri("http://a/")) };
            var expected = binding.Result(Method, ResponseCallTool.SuccessStructured(JsonNode.Parse(one.ToJsonString())))!;
            Calls.Text(binding.Result(Method, ResponseCallTool.SuccessStructured(one))!).ShouldBe(Calls.Text(expected));

            var row = new Func<JsonNode>(() => new JsonObject { ["at"] = DateTime.UnixEpoch, ["id"] = Guid.Empty });
            var rows = new JsonArray(row(), row());
            Calls.Text(binding.Result(Method, ResponseCallTool.SuccessStructured(rows))!).ShouldBe("at | id\n\"1970-01-01T00:00:00Z\" | 00000000-0000-0000-0000-000000000000\n\"1970-01-01T00:00:00Z\" | 00000000-0000-0000-0000-000000000000");
        }

        // As RQL's own cells.
        [Fact]
        public void ARowTellsNullFromItsText()
        {
            var rows = new[] { new { a = (string?)"null", b = 1 }, new { a = (string?)null, b = 2 }, new { a = (string?)" x", b = 3 } };
            Result(new RqlToolBinding(new FakeHost()), rows).ShouldBe("Success: 3 results\na|b\n\"null\"|1\nnull|2\n\" x\"|3");
        }
    }
}
