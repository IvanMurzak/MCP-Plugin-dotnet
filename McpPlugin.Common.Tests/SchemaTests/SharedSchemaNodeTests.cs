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
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using com.IvanMurzak.ReflectorNet.Json;
using com.IvanMurzak.ReflectorNet.Utils;
using Xunit;

namespace com.IvanMurzak.ReflectorNet.Tests.SchemaTests
{
    /// <summary>A schema node a converter shares (JsonAnySchema, a static one of a host) is copied into every schema that uses it.</summary>
    public class SharedSchemaNodeTests
    {
        static readonly Type[] JsonTypes = { typeof(JsonElement), typeof(JsonElement?), typeof(JsonNode), typeof(JsonObject), typeof(JsonArray), typeof(JsonValue) };

        public class Holder { public JsonElement Element { get; set; } public JsonNode? Node; public JsonObject? Object; public JsonArray? Array; public JsonValue? Value; public List<JsonElement>? Elements; }

        public static class Methods
        {
            public static void OneElement(JsonElement a) { }
            public static void NullableElement(JsonElement? a = null) { }
            public static void OneNode(JsonNode a) { }
            public static void OneObject(JsonObject a) { }
            public static void OneArray(JsonArray a) { }
            public static void OneValue(JsonValue a) { }
            public static void All(JsonElement a, JsonElement b, JsonNode c, JsonNode d, JsonObject e, JsonObject f, JsonArray g, JsonArray h, JsonValue i, JsonValue j) { }
            public static void Lists(List<JsonElement> a, JsonNode[] b, Dictionary<string, JsonElement> c, Dictionary<string, JsonValue> d) { }
            public static void Nested(Holder a, JsonElement b) { }
            public static JsonElement Element() => default;
            public static Task<JsonNode?> Node() => Task.FromResult<JsonNode?>(null);
            public static JsonObject Object() => new();
            public static JsonArray Array() => new();
            public static JsonValue? Value() => null;
            public static List<JsonElement> Elements(JsonElement a) => new();
        }

        public static IEnumerable<object[]> AllMethods => typeof(Methods).GetMethods(BindingFlags.Public | BindingFlags.Static).Select(x => new object[] { x.Name });

        [Theory]
        [MemberData(nameof(AllMethods))]
        public void AToolWithJsonTypes_CanBeCreatedAgainAndAgain_WithTheSameSchemas(string name)
        {
            var method = typeof(Methods).GetMethod(name)!;
            var first = MethodWrapper.Create(new Reflector(), null, method);
            var reflector = new Reflector();
            foreach (var wrapper in new[] { MethodWrapper.Create(reflector, null, method), MethodWrapper.Create(reflector, null, method) })
            {
                Assert.Equal(first.InputSchema!.ToJsonString(), wrapper.InputSchema!.ToJsonString());
                Assert.Equal(first.OutputSchema?.ToJsonString(), wrapper.OutputSchema?.ToJsonString());
            }
            Assert.DoesNotContain("parent", first.InputSchema!.ToJsonString() + first.OutputSchema?.ToJsonString());
            Assert.DoesNotContain("\"error\"", first.InputSchema!.ToJsonString() + first.OutputSchema?.ToJsonString());
        }

        [Fact]
        public void TheSchemaOfAJsonElementParameter()
        {
            Assert.Equal(
                """{"type":"object","properties":{"a":{"$ref":"#/$defs/System.Text.Json.JsonElement"}},"$defs":{"System.Text.Json.JsonElement":{"anyOf":[{"type":"object","additionalProperties":true},{"type":"array","items":{}},{"type":"string"},{"type":"number"},{"type":"boolean"},{"type":"null"}]}},"required":["a"]}""",
                new Reflector().GetArgumentsSchema(typeof(Methods).GetMethod(nameof(Methods.OneElement))!)!.ToJsonString());
        }

        [Fact]
        public void TheSharedSchema_StaysAsItIs()
        {
            var before = JsonArrayJsonConverter.JsonAnySchema.ToJsonString();
            foreach (var type in JsonTypes)
            {
                // A schema of its own carries $defs: they must not reach the shared node, nor the next schema.
                Assert.Equal(new Reflector().GetSchema(type).ToJsonString(), new Reflector().GetSchema(type).ToJsonString());
                new Reflector().GetSchema(type).AsObject()["x"] = 1;
            }
            Assert.Null(JsonArrayJsonConverter.JsonAnySchema.Parent);
            Assert.Equal(before, JsonArrayJsonConverter.JsonAnySchema.ToJsonString());
        }

        public struct Money { public int Cents; }

        sealed class SharingConverter : JsonSchemaConverter<Money>
        {
            public static readonly JsonNode Shared = new JsonObject { [JsonSchema.Type] = JsonSchema.Integer }, SharedRef = new JsonObject { [JsonSchema.Ref] = JsonSchema.RefValue + StaticId };
            public override JsonNode GetSchema() => Shared;
            public override JsonNode GetSchemaRef() => SharedRef;
            public override Money Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) => default;
            public override void Write(Utf8JsonWriter writer, Money value, JsonSerializerOptions options) { }
        }

        static void Pay([System.ComponentModel.Description("first")] Money a, [System.ComponentModel.Description("second")] Money b) { }

        [Fact]
        public void AHostConverterThatSharesItsNodes_IsFineToo()
        {
            var reflector = new Reflector();
            reflector.JsonSerializer.AddConverter(new SharingConverter());

            for (var i = 0; i < 2; i++)
            {
                var schema = reflector.GetArgumentsSchema(typeof(SharedSchemaNodeTests).GetMethod(nameof(Pay), BindingFlags.NonPublic | BindingFlags.Static)!)!;
                Assert.Equal("first", (string?)schema["properties"]!["a"]!["description"]);
                Assert.Equal("second", (string?)schema["properties"]!["b"]!["description"]);
            }
            Assert.Equal("""{"type":"integer"}""", SharingConverter.Shared.ToJsonString());
            Assert.Single(SharingConverter.SharedRef.AsObject());
        }
    }
}
