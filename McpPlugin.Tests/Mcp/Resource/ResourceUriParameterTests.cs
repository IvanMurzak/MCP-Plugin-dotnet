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
    /// </summary>
    [Collection("McpPlugin")]
    public class ResourceUriParameterTests
    {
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

        [Theory]
        [InlineData(nameof(Resources.OfVec), "(1, 2.5, 3)", "1|2.5|3")]
        [InlineData(nameof(Resources.OfNullableVec), "(1, 2.5, 3)", "1|2.5|3")]
        [InlineData(nameof(Resources.OfInt), "42", "42")]
        [InlineData(nameof(Resources.OfNullableInt), "42", "42")]
        [InlineData(nameof(Resources.OfBool), "true", "True")]
        [InlineData(nameof(Resources.OfGuid), "0f8fad5b-d9cb-469f-a165-70867728950e", "0f8fad5b-d9cb-469f-a165-70867728950e")]
        public async Task AUriParameter_IsConvertedToTheParameterType(string method, string text, string expected)
            => (await Get(method, text)).ShouldBe(expected);

        [Theory]
        [InlineData(nameof(Resources.OfVec), "red", "'red' is not a Vec")]
        [InlineData(nameof(Resources.OfInt), "red", "'red'")]
        public async Task ARefusedUriParameter_ReportsTheConvertersError(string method, string text, string error)
            => (await Should.ThrowAsync<ArgumentException>(() => Get(method, text))).Message.ShouldContain(error);

        // An encoded URI: what a client sends for a name with a space or another character URIs do not have.
        [Theory]
        [InlineData(nameof(Resources.OfString), "My%20Object", "My Object")]
        [InlineData(nameof(Resources.OfString), "Player/Left%20Hand/Ring%20%231", "Player/Left Hand/Ring #1")]
        [InlineData(nameof(Resources.OfString), "a%2Fb", "a/b")]
        [InlineData(nameof(Resources.OfString), "100%25", "100%")]
        [InlineData(nameof(Resources.OfString), "%25%32%30", "%20")] // once, not until nothing is left
        [InlineData(nameof(Resources.OfString), "%D0%9C%D0%B8%D1%80", "Мир")]
        [InlineData(nameof(Resources.OfString), "Мир%20%F0%9F%8C%8D", "Мир 🌍")]
        [InlineData(nameof(Resources.OfString), "a%3fb%3Db", "a?b=b")]
        [InlineData(nameof(Resources.OfVec), "(1,%202.5,%203)", "1|2.5|3")]
        [InlineData(nameof(Resources.OfInt), "%34%32", "42")]
        [InlineData(nameof(Resources.OfMode), "%4Fn", "On")]
        public async Task AnEncodedUriParameter_IsDecoded(string method, string text, string expected)
            => (await Get(method, text)).ShouldBe(expected);

        // Worked before, must keep working: a name as it is, which an agent repeats from the list without encoding it.
        [Theory]
        [InlineData("My Object")]
        [InlineData("Player/Left Hand/Ring #1")]
        [InlineData("Мир 🌍")]
        [InlineData("Мир")]
        [InlineData("50%")]
        [InlineData("50% off")]
        [InlineData("100%sure")]
        [InlineData("%zz")]
        [InlineData("a%2")]
        [InlineData("50%25 off")] // a space: not encoded, so %25 is not an escape either
        [InlineData("50%20%")]
        [InlineData("Ramp<25%50>")]
        [InlineData("a%41{b}")]
        [InlineData("a+b")]
        [InlineData("a+b c")]
        [InlineData("a\\b")]
        [InlineData("<T>{0}[1]|^`\"")]
        [InlineData("a&b=c?d#e;f,g@h:i!j$k'l(m)n*o~p_q-r.s")]
        public async Task AUriParameterThatIsNotEncoded_StaysAsItIs(string text)
            => (await Get(nameof(Resources.OfString), text)).ShouldBe(text);

        [Theory]
        [InlineData("a b%c")]
        [InlineData("My Object")]
        [InlineData("50%25")]
        [InlineData("a/b")]
        [InlineData("Мир 🌍")]
        [InlineData("<T>{0}[1]|^`\"\\")]
        public async Task AnyName_EncodedByTheClient_ComesBack(string name)
            => (await Get(nameof(Resources.OfString), Uri.EscapeDataString(name))).ShouldBe(name);

        [Theory]
        [InlineData("%FF", "%FF")] // not UTF-8
        [InlineData("a%20%FFb", "a %FFb")]
        public async Task AnEscapeThatIsNoText_StaysAsItIs(string text, string expected)
            => (await Get(nameof(Resources.OfString), text)).ShouldBe(expected);

        [Fact]
        public void TheUriParameter_IsTheUriAsItCame()
        {
            var manager = new McpResourceManager(NullLogger<McpResourceManager>.Instance, new Reflector(), new ResourceRunnerCollection(new Reflector(), null));
            var parameters = manager.ParseUriParameters("test://{scene}/{path}", "test://My%20Scene/A%2FB/C%20D");

            parameters["uri"].ShouldBe("test://My%20Scene/A%2FB/C%20D");
            parameters["path"].ShouldBe("C D"); // as without escapes: the last segment, the rest is the scene
            parameters["scene"].ShouldBe("My Scene/A/B");
        }
    }
}
