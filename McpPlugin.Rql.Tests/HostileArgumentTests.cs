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
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using Shouldly;
using Xunit;

namespace com.IvanMurzak.McpPlugin.Rql.Tests
{
    /// <summary>An argument of any depth is an error the agent can read; overflowing the stack would end the engine.</summary>
    public class HostileArgumentTests
    {
        public class Nested { public Nested? Next { get; set; } public object? Any { get; set; } public List<object>? List { get; set; } }

        private static string Rep(string s, int n) => new StringBuilder(s.Length * n).Insert(0, s, n).ToString();

        /// <summary>RQL texts of n levels.</summary>
        private static readonly Dictionary<string, Func<int, string>> Texts = new Dictionary<string, Func<int, string>>
        {
            ["methods"] = n => "\"a\"" + Rep(".b()", n), ["method arguments"] = n => Rep("a.b(", n) + "1" + Rep(")", n), ["functions"] = n => Rep("len(", n) + "1" + Rep(")", n),
            ["references"] = n => Rep("ref(", n) + "\"FakeNode#1\"" + Rep(")", n), ["parentheses"] = n => Rep("(", n) + "1" + Rep(")", n), ["operators"] = n => "1" + Rep(" + 1", n), ["negations"] = n => Rep("not ", n) + "true",
            ["lists"] = n => Rep("[", n) + "1" + Rep("]", n), ["objects"] = n => Rep("{Next: ", n) + "null" + Rep("}", n), ["lists of objects"] = n => Rep("[{Any: ", n) + "1" + Rep("}]", n),
            ["typed objects"] = n => Rep("{$type: Nested, Next: ", n) + "null" + Rep("}", n), ["open lists"] = n => Rep("[", n), ["open objects"] = n => Rep("{a:", n),
        };

        private static readonly Type[] Types = { typeof(Vec3), typeof(Nested), typeof(FakeNode), typeof(object), typeof(List<object>), typeof(Dictionary<string, object>), typeof(List<List<int>>) };

        public static IEnumerable<object[]> Cases => from name in Texts.Keys from n in new[] { 400, 100_000 } select new object[] { name, n };

        private static string Json(string text) => JsonSerializer.Serialize(text);

        private static string Call(Type type, string argument)
        {
            var manager = Calls.Manager(null, ("take", Calls.Taking(type)));
            manager.ToolBinding = new RqlToolBinding(new FakeHost());
            // The stack of an engine's worker thread.
            string? result = null;
            var thread = new Thread(() => result = Calls.Call(manager, "take", "{\"value\":" + argument + "}").GetAwaiter().GetResult(), 256 * 1024);
            thread.Start();
            thread.Join(Calls.Limit).ShouldBeTrue("the call does not end");
            return result.ShouldNotBeNull();
        }

        private static void ShouldBeRefused(string answer, string what, int most = 2_000)
        {
            answer.ShouldStartWith("Error: ", Case.Sensitive, what);
            answer.ShouldContain("'value'", Case.Sensitive, what);
            answer.Length.ShouldBeLessThan(most, what);
        }

        [Theory, MemberData(nameof(Cases))]
        public void ADeepTextIsRefused(string name, int n)
        {
            foreach (var type in Types)
            {
                // Operators alone are a text where any value is taken ("12-3", a line of dashes).
                var operators = name is "operators" or "negations";
                if (type == typeof(object) && operators) continue;
                var answer = Call(type, Json(Texts[name](n)));
                ShouldBeRefused(answer, type.Name, operators ? int.MaxValue : 2_000); // a name that is none is told by the host's own text
                if (!operators) answer.ShouldMatch("deeper than|more than|nested too deep", type.Name);
            }
        }

        // The same texts in JSON: a JSON string of a list or an object is the value of its place.
        [Theory, MemberData(nameof(Cases))]
        public void ADeepTextInJsonEnds(string name, int n)
        {
            var text = Json(Texts[name](n));
            foreach (var type in Types)
                foreach (var json in new[] { "[" + text + "]", "{\"Next\":" + text + "}", "{\"Any\":[" + text + "]}", "{\"List\":" + text + "}" })
                    Call(type, json).Length.ShouldBeLessThan(2_000 + 10 * text.Length);
            foreach (var json in new[] { "{\"Next\":" + text + "}", "{\"List\":" + text + "}" }) ShouldBeRefused(Call(typeof(Nested), json), json.Substring(0, 12));
        }

        // What is no expression to anyone stays the text it is.
        [Theory, InlineData("--------------------------------------------------------------------------------"), InlineData("a/b/c/d/e/f/g/h/i/j/k/l/m/n/o/p/q/r/s/t/u/v/w/x/y/z/a/b/c/d/e/f/g/h/i/j/k/l/m/n/o/p/q/r/s/t/u/v/w/x/y/z/a/b/c/d/e/f/g/h/i/j/k/l/m/n/o/p/q/r/s/t/u/v/w/x/y/z/a/b/c/d/e/f/g/h/i/j/k/l/m/n/o/p/q/r/s/t/u/v/w/x/y/z/a/b/c/d/e/f/g/h/i/j/k/l/m/n/o/p/q/r/s/t/u/v/w/x/y/z")]
        [InlineData("---------------------------------------- Build (Release) ----------------------------------------"), InlineData("[----------------------------------------] x"), InlineData("!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!! wow (x)")]
        public void ALineIsAText(string text)
        {
            Call(typeof(object), Json(text)).ShouldBe("Success: " + text);
            Call(typeof(NodeName), Json(text)).ShouldStartWith("Success: ");
        }

        // JSON as deep as a transport takes (64 levels).
        [Fact]
        public void DeepJsonIsRefused()
        {
            const int n = 60;
            foreach (var json in new[] { Rep("[", n) + Rep("]", n), Rep("{\"Next\":", n) + "null" + Rep("}", n), Rep("{\"Any\":[", n / 2) + "1" + Rep("]}", n / 2), Rep("[", n) + Json(Rep("[", 100_000)) + Rep("]", n) })
                foreach (var type in new[] { typeof(object), typeof(Nested), typeof(Vec3), typeof(List<object>) })
                    ShouldBeRefused(Call(type, json), type.Name);
            // JSON itself is no RQL.
            foreach (var type in new[] { typeof(JsonNode), typeof(JsonElement) }) Call(type, Rep("[", n) + Rep("]", n)).ShouldStartWith("Success: ");
        }

        [Fact]
        public void WhatIsNotTooDeepIsTaken()
        {
            foreach (var name in new[] { "lists", "objects", "parentheses", "operators" })
                Call(typeof(object), Json(Texts[name](20))).ShouldStartWith("Success: ");
            Call(typeof(Nested), Rep("{\"Next\":", 12) + "null" + Rep("}", 12)).ShouldStartWith("Success: ");
        }
    }
}
