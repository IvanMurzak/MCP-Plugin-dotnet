/*
┌────────────────────────────────────────────────────────────────────────┐
│  Author: Ivan Murzak (https://github.com/IvanMurzak)                   │
│  Repository: GitHub (https://github.com/IvanMurzak/MCP-Plugin-dotnet)  │
│  Copyright (c) 2025 Ivan Murzak                                        │
│  Licensed under the Apache License, Version 2.0.                       │
│  See the LICENSE file in the project root for more information.        │
└────────────────────────────────────────────────────────────────────────┘
*/

#nullable enable
using System;
using System.Collections.Generic;
using System.Text.Json;
using com.IvanMurzak.McpPlugin.Server.Tools;
using Xunit;

namespace com.IvanMurzak.McpPlugin.Server.Tests
{
    public class ToolArgumentValidatorTests
    {
        const string Schema = """
            {"type":"object","properties":{
              "query":{"type":"string"},
              "max_targets":{"type":"integer"},
              "ratio":{"type":"number"},
              "dry_run":{"type":["boolean","null"]},
              "target":{"anyOf":[{"type":"object"},{"type":"null"}]},
              "complex":{"$ref":"#/$defs/Thing"},
              "log_type":{"type":"string","enum":["Log","Warning","Error"]},
              "label":{"type":["string","null"]}
            },"required":["query","label"]}
            """;

        static string? Validate(string argumentsJson, StringComparer? comparer = null)
            => Validate("rql-query", Schema, argumentsJson, comparer);

        static string? Validate(string toolName, string schemaJson, string argumentsJson, StringComparer? comparer = null)
        {
            var schema = JsonDocument.Parse(schemaJson).RootElement;
            var arguments = new Dictionary<string, JsonElement>(comparer ?? StringComparer.Ordinal);
            foreach (var property in JsonDocument.Parse(argumentsJson).RootElement.EnumerateObject())
                arguments[property.Name] = property.Value.Clone();
            return ToolArgumentValidator.Validate(toolName, schema, arguments);
        }

        [Theory]
        [InlineData("{\"query\":\"x\",\"label\":null}")] // a required argument whose schema allows null
        [InlineData("{\"query\":{\"a\":1},\"label\":\"l\"}")] // the plugin passes an object to a string as its JSON text
        [InlineData("{\"query\":\"x\",\"label\":\"l\",\"dry_run\":1}")] // the plugin reads a boolean from a number
        [InlineData("{\"query\":\"x\",\"label\":\"l\",\"log_type\":2}")] // ... and an enum from its number
        [InlineData("{\"label\":\"l\",\"query\":\"x\",\"max_targets\":5}")]
        [InlineData("{\"label\":\"l\",\"query\":\"x\",\"max_targets\":\"5\"}")] // the plugin reads numbers from strings
        [InlineData("{\"label\":\"l\",\"query\":\"x\",\"max_targets\":5.0}")]
        [InlineData("{\"label\":\"l\",\"query\":\"x\",\"ratio\":0.5,\"dry_run\":true}")]
        [InlineData("{\"label\":\"l\",\"query\":\"x\",\"dry_run\":null,\"target\":null}")]
        [InlineData("{\"label\":\"l\",\"query\":\"x\",\"target\":{\"a\":1}}")]
        [InlineData("{\"label\":\"l\",\"query\":\"x\",\"complex\":123,\"unknown\":[1]}")] // not stated plainly: left to the plugin
        [InlineData("{\"label\":\"l\",\"query\":\"x\",\"max_targets\":null}")] // a null optional argument means "not given"
        public void ValidArguments_Pass(string arguments)
            => Assert.Null(Validate(arguments));

        [Fact]
        public void MissingRequired_NamesTheArgumentAndItsType()
        {
            var error = Validate("{\"label\":\"l\"}");
            Assert.Equal("[invalid_params] Invalid params for tool 'rql-query': missing required argument 'query' (a string).", error);
        }

        [Fact]
        public void NullRequired_IsAWrongType_NotMissing()
        {
            var error = Validate("{\"query\":null,\"label\":\"l\"}");
            Assert.Equal("[invalid_params] Invalid params for tool 'rql-query': argument 'query' must be a string, got null.", error);
        }

        [Theory]
        [InlineData("42", "a number (42)")]
        [InlineData("true", "a boolean (true)")]
        [InlineData("null", "null")]
        public void PresentRequiredOfTheWrongType_IsNeverReportedAsMissing(string query, string got)
        {
            var error = Validate("{\"query\":" + query + ",\"label\":\"l\"}");
            Assert.Contains($"argument 'query' must be a string, got {got}", error);
            Assert.DoesNotContain("required", error);
        }

        [Fact]
        public void NumberForString_IsRejected()
        {
            var error = Validate("{\"query\":123,\"label\":\"l\"}");
            Assert.Equal("[invalid_params] Invalid params for tool 'rql-query': argument 'query' must be a string, got a number (123).", error);
        }

        [Theory]
        [InlineData("{\"label\":\"l\",\"query\":\"x\",\"max_targets\":\"abc\"}", "argument 'max_targets' must be an integer, got a string")]
        [InlineData("{\"label\":\"l\",\"query\":\"x\",\"max_targets\":1.5}", "argument 'max_targets' must be an integer, got a number (1.5)")]
        [InlineData("{\"query\":\"x\",\"dry_run\":\"maybe\"}", "argument 'dry_run' must be a boolean or null, got a string")]
        [InlineData("{\"query\":\"x\",\"log_type\":true}", "argument 'log_type' must be a string, got a boolean (true)")]
        [InlineData("{\"query\":\"x\",\"target\":7}", "argument 'target' must be an object or null, got a number (7)")]
        public void WrongType_IsRejected(string arguments, string expected)
            => Assert.Contains(expected, Validate(arguments));

        [Fact]
        public void EveryProblem_IsListed()
        {
            var error = Validate("{\"label\":\"l\",\"max_targets\":true}");
            Assert.Contains("missing required argument 'query'", error);
            Assert.Contains("argument 'max_targets' must be an integer, got a boolean (true)", error);
        }

        [Fact]
        public void ArgumentNames_MatchCaseInsensitively_LikeTheRestApi()
            => Assert.Null(Validate("{\"Query\":\"x\",\"Label\":\"l\",\"MAX_TARGETS\":3}", StringComparer.OrdinalIgnoreCase));

        [Fact]
        public void MissingRequiredArgumentNotStatedPlainly_IsLeftToThePlugin()
        {
            // ReflectorNet lists `EchoPayload? payload` (no default) as required, and the plugin accepts it missing.
            var schema = JsonDocument.Parse("{\"type\":\"object\",\"properties\":{\"payload\":{\"$ref\":\"#/$defs/P\"}},\"required\":[\"payload\",\"unlisted\"]}").RootElement;
            Assert.Null(ToolArgumentValidator.Validate("t", schema, new Dictionary<string, JsonElement>()));
            Assert.Null(ToolArgumentValidator.Validate("t", schema, new Dictionary<string, JsonElement> { ["payload"] = JsonDocument.Parse("null").RootElement }));
        }

        [Fact]
        public void NullForARequiredNullableArgument_Passes()
        {
            var schema = JsonDocument.Parse("{\"type\":\"object\",\"properties\":{\"note\":{\"type\":\"string\",\"nullable\":true}},\"required\":[\"note\"]}").RootElement;
            var arguments = new Dictionary<string, JsonElement> { ["note"] = JsonDocument.Parse("null").RootElement };
            Assert.Null(ToolArgumentValidator.Validate("t", schema, arguments));
        }

        // The shape ReflectorNet 5.5.1+ lists (`string? filter`, `int? limit`, `Payload? payload`, ...): nullable
        // parameters without a default are not required, and no type names "null".
        const string NullableSchema = """
            {"type":"object","properties":{
              "query":{"type":"string"},
              "filter":{"type":"string"},
              "limit":{"$ref":"#/$defs/System.Int32"},
              "count":{"type":"integer"},
              "choice":{"anyOf":[{"type":"string"},{"type":"integer"}]},
              "options":{"type":"object","properties":{"name":{"type":"string"}},"required":["name"]},
              "payload":{"$ref":"#/$defs/Payload"}
            },"$defs":{
              "System.Int32":{"type":"integer"},
              "Payload":{"type":"object","properties":{"name":{"type":"string"},"inner":{"$ref":"#/$defs/Payload"}},"required":["name"]}
            },"required":["query"]}
            """;

        static string? ValidateNullable(string argumentsJson) => Validate("t", NullableSchema, argumentsJson);

        [Theory]
        [InlineData("{\"query\":\"q\"}")] // optional arguments left out
        [InlineData("{\"query\":\"q\",\"filter\":null}")] // "type":"string", not required: null means left out
        [InlineData("{\"query\":\"q\",\"count\":null}")] // "type":"integer"
        [InlineData("{\"query\":\"q\",\"choice\":null}")] // anyOf without a null alternative
        [InlineData("{\"query\":\"q\",\"options\":null}")] // "type":"object"
        [InlineData("{\"query\":\"q\",\"limit\":null}")] // $ref to an integer (int?)
        [InlineData("{\"query\":\"q\",\"payload\":null}")] // $ref to an object
        [InlineData("{\"query\":\"q\",\"filter\":null,\"count\":null,\"choice\":null,\"options\":null,\"limit\":null,\"payload\":null}")]
        public void NullForAnOptionalArgument_PassesLikeLeftOut(string arguments)
            => Assert.Null(ValidateNullable(arguments));

        [Theory]
        [InlineData("{\"query\":\"q\",\"options\":{\"name\":null}}")] // nested members are not checked, null or not
        [InlineData("{\"query\":\"q\",\"options\":{\"name\":5}}")]
        [InlineData("{\"query\":\"q\",\"options\":{}}")]
        [InlineData("{\"query\":\"q\",\"payload\":{\"name\":\"n\",\"inner\":null}}")] // via $defs
        public void ValuesInsideAnArgument_AreLeftToThePlugin(string arguments)
            => Assert.Null(ValidateNullable(arguments));

        [Fact]
        public void NullForARequiredPlainlyTypedArgument_IsStillRejected()
            => Assert.Equal("[invalid_params] Invalid params for tool 't': argument 'query' must be a string, got null.",
                ValidateNullable("{\"query\":null,\"filter\":null}"));

        [Fact]
        public void OptionalArgumentOfTheWrongType_IsStillRejected()
            => Assert.Contains("argument 'count' must be an integer, got a string", ValidateNullable("{\"query\":\"q\",\"count\":\"abc\"}"));

        [Fact]
        public void SchemaWithoutProperties_PassesAnything()
        {
            var schema = JsonDocument.Parse("{\"type\":\"object\"}").RootElement;
            var arguments = new Dictionary<string, JsonElement> { ["x"] = JsonDocument.Parse("1").RootElement };
            Assert.Null(ToolArgumentValidator.Validate("t", schema, arguments));
        }

        static string? ValidateDescribed(string description, string value, string type = "string")
            => Validate("t", "{\"type\":\"object\",\"properties\":{\"v\":{\"type\":\"" + type + "\",\"description\":" + JsonSerializer.Serialize(description) + "}}}", "{\"v\":" + value + "}");

        // DEV-349: McpPlugin.Rql lists an RQL value as text; a number or a boolean is one as well.
        [Theory]
        [InlineData("RQL: any")]
        [InlineData("RQL: Vec3")]
        [InlineData("How far. RQL: int")]
        [InlineData("By name. RQL: {string: [Vec3]}")]
        [InlineData("RQL: Box<int, Fast|Slow>")]
        [InlineData("Not RQL: the RQL: float")]
        public void AnRqlValue_MayBeANumberOrABoolean(string description)
        {
            foreach (var value in new[] { "5", "-1.5", "true", "false", "\"text\"", "[1]", "{}" })
                Assert.Null(ValidateDescribed(description, value));
        }

        [Theory]
        [InlineData("")]
        [InlineData("A text")]
        [InlineData("The RQL query")]
        [InlineData("RQL: ")]
        [InlineData("RQL: a query to run")]
        [InlineData("RQL: Node | first 1")]
        [InlineData("XRQL: int")]
        [InlineData("RQL: int (how many)")]
        [InlineData("RQL: int\n")]
        [InlineData("rql: int")]
        public void APlainText_IsStillNoNumber(string description)
        {
            foreach (var value in new[] { "5", "true" })
                Assert.Contains("argument 'v' must be a string", ValidateDescribed(description, value));
        }

        [Fact]
        public void OnlyTextMayBeAnRqlValue()
            => Assert.Contains("argument 'v' must be an integer", ValidateDescribed("RQL: int", "\"x\"", "integer"));

        // The plugin reads every 64-bit integer from its text.
        [Theory]
        [InlineData("18446744073709551615", true)]
        [InlineData("-9223372036854775808", true)]
        [InlineData("18446744073709551616", false)]
        public void AnIntegerAsText_IsAnyOf64Bits(string text, bool accepted)
            => Assert.Equal(accepted, ValidateNullable("{\"query\":\"q\",\"count\":\"" + text + "\"}") == null);
    }
}
