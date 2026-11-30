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
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using com.IvanMurzak.McpPlugin.Common.Model;
using com.IvanMurzak.ReflectorNet;
using Microsoft.Extensions.Logging.Abstractions;
using Shouldly;
using Xunit;

namespace com.IvanMurzak.McpPlugin.Tests.Mcp.Resource
{
    /// <summary>
    /// A resource's URI parameters are text: they become the method's parameter types through the reflector's JSON options.
    /// The conversion is ReflectorNet's, newer than 5.7.0: with 5.7.0 these tests are skipped.
    /// </summary>
    [Collection("McpPlugin")]
    public class ResourceUriParameterTests
    {
        public sealed class NewerReflectorNetTheoryAttribute : TheoryAttribute
        {
            public NewerReflectorNetTheoryAttribute()
            {
                if (typeof(Reflector).Assembly.GetName().Version <= new Version(5, 7, 0, 0))
                    Skip = "Needs a ReflectorNet newer than 5.7.0 (it converts raw argument values).";
            }
        }

        public enum Mode { Off, On }

        public struct Vec { public float x, y, z; }

        public sealed class VecConverter : JsonConverter<Vec>
        {
            public override Vec Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
            {
                if (reader.TokenType != JsonTokenType.String) throw new JsonException("a Vec is text");
                var v = reader.GetString()!.Trim('(', ')').Split(',');
                if (v.Length != 3) throw new JsonException($"'{reader.GetString()}' is not a Vec");
                var n = v.Select(t => float.Parse(t, CultureInfo.InvariantCulture)).ToArray();
                return new Vec { x = n[0], y = n[1], z = n[2] };
            }

            public override void Write(Utf8JsonWriter writer, Vec value, JsonSerializerOptions options) => throw new NotSupportedException();
        }

        public static class Resources
        {
            static ResponseResourceContent[] Text(FormattableString text) => new[] { ResponseResourceContent.CreateText("test://r", FormattableString.Invariant(text)) };

            public static ResponseResourceContent[] OfVec(Vec v) => Text($"{v.x}|{v.y}|{v.z}");
            public static ResponseResourceContent[] OfNullableVec(Vec? v) => Text($"{v!.Value.x}|{v.Value.y}|{v.Value.z}");
            public static ResponseResourceContent[] OfInt(int v) => Text($"{v}");
            public static ResponseResourceContent[] OfNullableInt(int? v) => Text($"{v}");
            public static ResponseResourceContent[] OfBool(bool v) => Text($"{v}");
            public static ResponseResourceContent[] OfMode(Mode v) => Text($"{v}");
            public static ResponseResourceContent[] OfGuid(Guid v) => Text($"{v}");
            public static ResponseResourceContent[] OfString(string v) => Text($"{v}");
            public static ResponseListResource[] List() => Array.Empty<ResponseListResource>();
        }

        static async Task<string?> Get(string method, string text)
        {
            var reflector = new Reflector();
            reflector.JsonSerializer.AddConverter(new VecConverter());
            var resources = new ResourceRunnerCollection(reflector, NullLogger.Instance)
            {
                ["r"] = new RunResource("test://r/{v}", "r",
                    RunResourceContent.CreateFromStaticMethod(reflector, NullLogger.Instance, typeof(Resources).GetMethod(method)!),
                    RunResourceList.CreateFromStaticMethod(reflector, NullLogger.Instance, typeof(Resources).GetMethod(nameof(Resources.List))!)),
            };
            var manager = new McpResourceManager(NullLogger<McpResourceManager>.Instance, reflector, resources);
            var response = await manager.RunResourceContent(new RequestResourceContent("test://r/" + text));
            return response.Value!.Single().Text;
        }

        [Theory]
        [InlineData(nameof(Resources.OfString), "(1, 2, 3)", "(1, 2, 3)")]
        [InlineData(nameof(Resources.OfMode), "on", "On")]
        public async Task AUriParameter_OfATypeThatNeedsNoConversion(string method, string text, string expected)
            => (await Get(method, text)).ShouldBe(expected);

        [NewerReflectorNetTheory]
        [InlineData(nameof(Resources.OfVec), "(1, 2.5, 3)", "1|2.5|3")]
        [InlineData(nameof(Resources.OfNullableVec), "(1, 2.5, 3)", "1|2.5|3")]
        [InlineData(nameof(Resources.OfInt), "42", "42")]
        [InlineData(nameof(Resources.OfNullableInt), "42", "42")]
        [InlineData(nameof(Resources.OfBool), "true", "True")]
        [InlineData(nameof(Resources.OfGuid), "0f8fad5b-d9cb-469f-a165-70867728950e", "0f8fad5b-d9cb-469f-a165-70867728950e")]
        public async Task AUriParameter_IsConvertedToTheParameterType(string method, string text, string expected)
            => (await Get(method, text)).ShouldBe(expected);

        [NewerReflectorNetTheory]
        [InlineData(nameof(Resources.OfVec), "red", "'red' is not a Vec")]
        [InlineData(nameof(Resources.OfInt), "red", "'red'")]
        public async Task ARefusedUriParameter_ReportsTheConvertersError(string method, string text, string error)
            => (await Should.ThrowAsync<ArgumentException>(() => Get(method, text))).Message.ShouldContain(error);
    }
}
