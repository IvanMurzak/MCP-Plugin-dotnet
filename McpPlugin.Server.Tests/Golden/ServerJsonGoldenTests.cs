/*
┌────────────────────────────────────────────────────────────────────────┐
│  Author: Ivan Murzak (https://github.com/IvanMurzak)                   │
│  Repository: GitHub (https://github.com/IvanMurzak/MCP-Plugin-dotnet)  │
│  Copyright (c) 2025 Ivan Murzak                                        │
│  Licensed under the Apache License, Version 2.0.                       │
│  See the LICENSE file in the project root for more information.        │
└────────────────────────────────────────────────────────────────────────┘
*/

using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using com.IvanMurzak.ReflectorNet.Json;
using com.IvanMurzak.McpPlugin.Common;
using com.IvanMurzak.McpPlugin.Server.Tools;
using com.IvanMurzak.McpPlugin.Tests.Golden;
using com.IvanMurzak.ReflectorNet;
using Microsoft.AspNetCore.SignalR;
using Xunit;

namespace com.IvanMurzak.McpPlugin.Server.Tests.Golden
{
    /// <summary>The server's half of the tool JSON: which arguments it lets through to the plugin for the schemas the plugin makes, and its SignalR JSON.</summary>
    public class ServerJsonGoldenTests
    {
        public static class Methods
        {
            public static void Take<T>(T value) { }
            public static void TakeDefault<T>(T value = default!) { }
        }

        static JsonElement Element(string json) => JsonDocument.Parse(json).RootElement.Clone();

        [Fact]
        public void Arguments()
        {
            var golden = new GoldenFile();
            foreach (var type in GoldenTypes.Schemas)
                foreach (var name in new[] { nameof(Methods.Take), nameof(Methods.TakeDefault) })
                {
                    golden.Section($"{name} {Dump.Name(type)}");
                    JsonElement schema;
                    try { schema = Element(new Reflector().GetArgumentsSchema(typeof(Methods).GetMethod(name)!.MakeGenericMethod(type)).ToJsonString()); }
                    catch (System.Exception ex) { golden.Line("no schema: " + ex.Message); continue; }
                    golden.Line("omitted | " + (ToolArgumentValidator.Validate("tool", schema, null) ?? "ok"));
                    golden.Grouped(GoldenTypes.Values, json => ToolArgumentValidator.Validate("tool", schema, new Dictionary<string, JsonElement> { ["value"] = Element(json) }) ?? "ok");
                }
            golden.Check("validator");
        }

        [Fact]
        public void SignalR()
        {
            var golden = new GoldenFile();
            var options = new JsonHubProtocolOptions();
            SignalR_JsonConfiguration.ConfigureJsonSerializer(new Reflector(), options);
            golden.Line("converters " + string.Join(",", options.PayloadSerializerOptions.Converters.Select(c => (c is TypedScalarJsonConverter typed ? typed.Scalar : c).GetType().Name)));
            SignalRGolden.Write(golden, options.PayloadSerializerOptions);
            golden.Check("server-signalr");
        }
    }
}
