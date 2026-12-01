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
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using com.IvanMurzak.McpPlugin.Common;
using com.IvanMurzak.McpPlugin.Common.Model;
using com.IvanMurzak.ReflectorNet;
using com.IvanMurzak.ReflectorNet.Json;
using com.IvanMurzak.ReflectorNet.Model;
using com.IvanMurzak.ReflectorNet.Utils;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using JsonSerializer = System.Text.Json.JsonSerializer;

namespace com.IvanMurzak.McpPlugin.Tests.Golden
{
    /// <summary>
    /// What an agent sees of a reflected tool, prompt or resource, for a wide set of types: schemas, how every form of an argument
    /// is read, errors, results and the SignalR JSON. Recorded when this was the ReflectorNet package; changed since only
    /// where its object layer went (mostly <c>serialized-member-arguments</c>).
    /// </summary>
    [Collection("McpPlugin")]
    public class ToolJsonGoldenTests
    {
        static readonly JsonSerializerOptions Plain = new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

        static object? _received;

        // ── methods under test ─────────────────────────────────────────────────────────────

        public static class Methods
        {
            public static void Take<T>(T value) => _received = value;
            public static void TakeDefault<T>(T value = default!) => _received = value;
            public static T Give<T>() => (T)_received!;
            public static Task<T> GiveTask<T>() => Task.FromResult((T)_received!);
            public static ValueTask<T> GiveValueTask<T>() => new ValueTask<T>((T)_received!);
            public static ResponseCallValueTool<T> GiveTool<T>() => null!;
        }

        public static class Signatures
        {
            public static void None() { }
            public static void Mixed(string required, string? nullable, int number, int? nullableNumber, Color color = Color.Green, string text = "dflt", bool flag = true, float ratio = 0.5f, int? none = null) { }
            [Description("described")] public static void Described([Description("the who")] Person who, [Description("how many")] int count, [Description("nullable vec")] Vec3? at = null) { }
            public static void Requested([RequestID] string id, int value) { }
            public static void StringOrObject([JsonStringOrObject] string patch, [JsonStringOrObject] string? optional = null) { }
            public static void Lists(List<Person> people, List<string?> names, Dictionary<string, int>? map, Person?[] more) { }
            public static void Defaults(Vec3 v = default, Sides s = Sides.Left, Color? c = Color.Blue, decimal d = 1.5m, char ch = 'x', long l = long.MaxValue, double nan = double.NaN, DateTime when = default, object? o = null) { }
            public static void Same(Person a, Person b, List<Person> c) { }
            public static void Token(int a, CancellationToken token = default) { }
            public static void Params(params int[] values) { }
            public static void ByRef(ref int a, in Vec3 b) { }
            public static void Optional([System.Runtime.InteropServices.Optional] int a, [System.Runtime.InteropServices.Optional] Vec3 b) { }
            public static void Void() { }
            public static Task Async() => Task.CompletedTask;
            public static ValueTask AsyncValue() => default;
            public static string NotNull() => "";
            public static string? MaybeNull() => null;
            public static Task<string?> AsyncMaybeNull() => Task.FromResult<string?>(null);
            public static Task<int?> AsyncNullableInt() => Task.FromResult<int?>(null);
            public static ValueTask<Person> AsyncPerson() => default;
            public static int? NullableInt() => null;
            public static ResponseCallTool Raw() => ResponseCallTool.Success();
            public static Task<ResponseCallTool> AsyncRaw() => Task.FromResult(ResponseCallTool.Success());
            public static ResponseCallValueTool<Person> Wrapped() => null!;
            public static Task<ResponseCallValueTool<List<Vec3>?>> AsyncWrapped() => null!;
            public static (int count, string name) Tuple() => default;
        }

        static MethodInfo Closed(string name, Type type) => typeof(Methods).GetMethod(name)!.MakeGenericMethod(type);
        static RunTool Tool(Reflector reflector, MethodInfo method) => RunTool.CreateFromStaticMethod(reflector, NullLogger.Instance, "tool", method);
        static string Json(JsonNode? node) => node?.ToJsonString(Plain) ?? "null";

        // A value that breaks the code under test is part of the golden: its exception is.
        static string Try(Func<string> get)
        {
            try { return get(); }
            catch (Exception ex) { var e = ex is TargetInvocationException t ? t.InnerException! : ex; return $"!{e.GetType().Name}: {e.Message}"; }
        }

        // ── schemas ────────────────────────────────────────────────────────────────────────

        [Fact]
        public void InputSchemas()
        {
            var golden = new GoldenFile();
            foreach (var type in GoldenTypes.Schemas)
            {
                golden.Line($"{Dump.Name(type)} | {Try(() => Json(Tool(new Reflector(), Closed(nameof(Methods.Take), type)).InputSchema))}");
                golden.Line($"{Dump.Name(type)} = default | {Try(() => Json(Tool(new Reflector(), Closed(nameof(Methods.TakeDefault), type)).InputSchema))}");
            }
            golden.Section("signatures");
            foreach (var method in typeof(Signatures).GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly))
                golden.Line($"{method.Name} | {Try(() => { var t = Tool(new Reflector(), method); return (t.Description ?? "-") + " | " + Json(t.InputSchema); })}");
            golden.Check("input-schemas");
        }

        [Fact]
        public void OutputSchemas()
        {
            var golden = new GoldenFile();
            foreach (var type in GoldenTypes.Schemas)
                foreach (var name in type == typeof(Person) || type == typeof(int?) || type == typeof(int[]) || type == typeof(string)
                    ? new[] { nameof(Methods.Give), nameof(Methods.GiveTool), nameof(Methods.GiveTask), nameof(Methods.GiveValueTask) }
                    : new[] { nameof(Methods.Give), nameof(Methods.GiveTool) })
                    golden.Line($"{name} {Dump.Name(type)} | {Try(() => Json(Tool(new Reflector(), Closed(name, type)).OutputSchema))}");
            golden.Section("signatures");
            foreach (var method in typeof(Signatures).GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly))
                golden.Line($"{method.Name} | {Try(() => Json(Tool(new Reflector(), method).OutputSchema))}");
            golden.Check("output-schemas");
        }

        [Fact]
        public void TypeSchemas()
        {
            var golden = new GoldenFile();
            var shared = new Reflector(); // one reflector for all: no schema depends on what was asked before
            foreach (var type in GoldenTypes.Schemas)
            {
                golden.Line($"{Dump.Name(type)} | id {Try(() => type.GetTypeId())} | schema id {Try(() => type.GetSchemaTypeId())} | short {Try(() => type.GetTypeShortName())} | found {Try(() => Dump.Of(TypeUtils.GetType(type.GetTypeId())))} | primitive {TypeUtils.IsPrimitive(type)}");
                golden.Line($"  schema {Try(() => Json(shared.GetSchema(type)))}");
                golden.Line($"  ref    {Try(() => Json(shared.GetSchemaRef(type)))}");
                golden.Line($"  fields {Try(() => Names(shared.GetSerializableFields(type)))} | props {Try(() => Names(shared.GetSerializableProperties(type)))}");
                golden.Line($"  new    {Try(() => Dump.Of(shared.CreateInstance(type)))} | default {Try(() => Dump.Of(shared.GetDefaultValue(type)))}");
            }
            golden.Section("arguments and returns");
            foreach (var method in typeof(Signatures).GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly))
                foreach (var justRef in new[] { false, true })
                    golden.Line($"{method.Name} {justRef} | {Try(() => Json(shared.GetArgumentsSchema(method, justRef)))} | {Try(() => Json(shared.GetReturnSchema(method, justRef)))}");
            golden.Check("type-schemas");
        }

        static string Names(IEnumerable<MemberInfo>? members) => members == null ? "null" : string.Join(",", members.Select(m => m.Name));

        // ── arguments ──────────────────────────────────────────────────────────────────────

        static JsonElement Element(string json) => JsonDocument.Parse(json).RootElement.Clone();

        // What Run answers: what the method received, or the error the agent reads.
        static string Answer(Func<Task<ResponseCallTool>> run)
        {
            _received = "<not called>";
            try
            {
                var response = run().GetAwaiter().GetResult();
                return response.Status == ResponseStatus.Success ? Dump.Of(_received) : $"!{response.ErrorKind}/{response.HttpStatusCode}: {response.GetMessage()}";
            }
            catch (Exception ex) { return $"!!{ex.GetType().Name}: {ex.Message}"; }
        }

        // The type as a parameter without and with a default value.
        static bool TryTools(GoldenFile golden, Type type, out RunTool tool, out RunTool withDefault)
        {
            tool = withDefault = null!;
            try
            {
                tool = Tool(new Reflector(), Closed(nameof(Methods.Take), type));
                withDefault = Tool(new Reflector(), Closed(nameof(Methods.TakeDefault), type));
                return true;
            }
            catch (Exception ex)
            {
                golden.Line($"no tool: {ex.Message}");
                return false;
            }
        }

        [Fact]
        public void Arguments()
        {
            var golden = new GoldenFile();
            foreach (var type in GoldenTypes.All)
            {
                golden.Section(Dump.Name(type));
                if (!TryTools(golden, type, out var tool, out var withDefault))
                    continue;
                golden.Line($"omitted | {Answer(() => tool.Run("r", new Dictionary<string, JsonElement>()))} | default {Answer(() => withDefault.Run("r", new Dictionary<string, JsonElement>()))} | no arguments {Answer(() => tool.Run("r", (IReadOnlyDictionary<string, JsonElement>?)null))}");
                golden.Grouped(GoldenTypes.Values.Where(json => GoldenTypes.SameEverywhere(type, json)), json => Answer(() => tool.Run("r", new Dictionary<string, JsonElement> { ["value"] = Element(json) })));
                golden.Line($"other case | {Answer(() => tool.Run("r", new Dictionary<string, JsonElement> { ["VALUE"] = Element("1") }))}");
                golden.Line($"unknown | {Answer(() => tool.Run("r", new Dictionary<string, JsonElement> { ["other"] = Element("1") }))}");
            }
            golden.Check("arguments");
        }

        [Fact]
        public void Conversions() // the options themselves, without a tool's argument rules
        {
            var golden = new GoldenFile();
            var reflector = new Reflector();
            foreach (var type in GoldenTypes.All)
            {
                golden.Section(Dump.Name(type));
                golden.Grouped(GoldenTypes.Values.Where(json => GoldenTypes.SameEverywhere(type, json)), json => Try(() => Dump.Of(reflector.JsonSerializer.Deserialize(json, type))));
            }
            golden.Check("conversions");
        }

        static IEnumerable<object?> Raw()
        {
            yield return null; yield return true; yield return 1; yield return 1L; yield return (byte)7; yield return 1.5; yield return 1.5f; yield return 2.5m; yield return 'c'; yield return double.NaN;
            yield return ""; yield return "1"; yield return "1.5"; yield return "true"; yield return "Green"; yield return "purple"; yield return "text"; yield return "[1,2]"; yield return "{\"x\":1}"; yield return "{\"Name\":\"n\"}"; yield return "2024-02-03"; yield return "null";
            yield return Color.Green; yield return Sides.Both; yield return StringComparison.Ordinal; yield return new DateTime(2024, 2, 3, 4, 5, 6, DateTimeKind.Utc); yield return Guid.Empty; yield return TimeSpan.FromSeconds(1); yield return new Uri("https://e.com"); yield return typeof(int); yield return new System.Version(1, 2);
            yield return new Vec3 { x = 1 }; yield return new Person { Name = "p" }; yield return new Circle { Radius = 1 }; yield return new { Name = "anonymous", x = 1 }; yield return (1, "t"); yield return new Money { Amount = 1 }; yield return new object();
            yield return new[] { 1, 2 }; yield return new float[] { 1, 2, 3 }; yield return new[] { "a" }; yield return new List<int> { 1 }; yield return new List<object?> { 1, "2", null }; yield return new Dictionary<string, object?> { ["x"] = 1, ["Name"] = "d" }; yield return new Dictionary<string, int> { ["a"] = 1 }; yield return new[] { new Vec3() };
            yield return new JsonObject { ["x"] = 1 }; yield return new JsonArray(1, 2); yield return JsonValue.Create(3); yield return JsonDocument.Parse("[1]"); yield return Element("2"); yield return Element("null"); yield return new BigInteger(5); yield return (Half)1.5; yield return new Action(() => { });
        }

        [Fact]
        public void RawArguments() // positional, from code
        {
            var golden = new GoldenFile();
            foreach (var type in GoldenTypes.All)
            {
                golden.Section(Dump.Name(type));
                if (!TryTools(golden, type, out var tool, out var withDefault))
                    continue;
                golden.Line($"omitted | {Answer(() => tool.Run("r", CancellationToken.None))} | default {Answer(() => withDefault.Run("r", CancellationToken.None))}");
                golden.Grouped(Raw().Where(raw => !(raw is string || raw is TimeSpan || raw is System.Version) || GoldenTypes.SameEverywhere(type, raw.ToString()!)), raw => Answer(() => tool.Run("r", CancellationToken.None, new[] { raw })), raw => Dump.Of(raw));
                golden.Line($"too many | {Answer(() => tool.Run("r", CancellationToken.None, new object?[] { 1, 2 }))}");
            }
            golden.Check("raw-arguments");
        }

        [Fact]
        public void SerializedMemberShapedArguments()
        {
            // The shapes ReflectorNet's object layer read as a SerializedMember: now they are refused or read as the type itself.
            var golden = new GoldenFile();
            foreach (var type in new[] { typeof(Person), typeof(Vec3), typeof(int), typeof(string), typeof(List<int>), typeof(int[]), typeof(Color), typeof(DateTime), typeof(IShape), typeof(object), typeof(Dictionary<string, int>), typeof(Address) })
            {
                var tool = Tool(new Reflector(), Closed(nameof(Methods.Take), type));
                golden.Section(Dump.Name(type));
                foreach (var json in new[]
                {
                    "{\"typeName\":\"System.Int32\",\"value\":5}", "{\"name\":\"n\",\"typeName\":\"com.IvanMurzak.McpPlugin.Tests.Golden.Person\",\"value\":{\"Name\":\"v\"}}",
                    "{\"typeName\":\"com.IvanMurzak.McpPlugin.Tests.Golden.Person\",\"props\":[{\"name\":\"Age\",\"typeName\":\"System.Int32\",\"value\":3}]}", "{\"typeName\":\"System.Int32[]\",\"value\":[{\"typeName\":\"System.Int32\",\"value\":1}]}",
                    "{\"fields\":[{\"name\":\"x\",\"typeName\":\"System.Single\",\"value\":2}]}", "{\"value\":{\"x\":1}}", "{\"value\":\"5\"}", "{\"typeName\":\"No.Such.Type\",\"value\":1}", "{\"typeName\":\"System.String\",\"value\":\"s\"}", "{\"name\":\"n\"}", "{\"typeName\":\"\",\"value\":null}",
                })
                    golden.Line($"{json} | {Answer(() => tool.Run("r", new Dictionary<string, JsonElement> { ["value"] = Element(json) }))}");
            }
            golden.Check("serialized-member-arguments");
        }

        // ── results ────────────────────────────────────────────────────────────────────────

        static IEnumerable<object?> Results()
        {
            foreach (var raw in Raw()) yield return raw;
            yield return new Person { Name = "Ann", Nick = "n", Home = new Address { Street = "s", City = "c", Number = 4 }, Favorite = Color.Blue, Tags = { "a", "b" } };
            yield return new Node { Id = "a", Next = new Node { Id = "b" }, Children = new List<Node> { new Node() }, Named = new Dictionary<string, Node> { ["k"] = new Node() } };
            var cyclic = new Node { Id = "loop" }; cyclic.Next = cyclic; yield return cyclic;
            yield return new Frozen(1, null); yield return new Wrapped(3); yield return new Point(1); yield return new Pair("k", null); yield return new NoDefaultCtor(1, "l"); yield return new Generic<Person> { Value = new Person() }; yield return new Extra { Known = 1, Rest = new Dictionary<string, JsonElement> { ["r"] = Element("[1]") } };
            yield return new Temperature { Celsius = 12.5 }; yield return new AllScalars { U64 = ulong.MaxValue, F32 = float.PositiveInfinity, F64 = 0.1, Dec = 1.10m, Letter = 'q', When = new DateTime(2024, 1, 2, 3, 4, 5, DateTimeKind.Unspecified), Link = new Uri("https://e.com") };
            yield return new StringList { "a" }; yield return new Bag { ["k"] = 1 }; yield return new CustomEnumerable(); yield return new WithObject { Any = new Vec3(), Json = Element("1"), Node = new JsonObject(), Type = typeof(List<int>) };
            yield return new List<Vec3?> { null, new Vec3() }; yield return new int[,] { { 1, 2 }, { 3, 4 } }; yield return new Complex(1, 2); yield return System.Net.IPAddress.Loopback; yield return new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, 80);
            yield return DateOnly.FromDateTime(new DateTime(2024, 2, 3)); yield return new TimeOnly(1, 2, 3); yield return DateTimeOffset.UnixEpoch; yield return (IntPtr)5; yield return (UIntPtr)6; yield return new InvalidOperationException("boom", new ArgumentException("inner"));
            yield return typeof(Outer.Inner); yield return typeof(Person).Assembly; yield return typeof(Person).GetProperty("Name"); yield return typeof(Node).GetField("x"); yield return typeof(Signatures).GetMethod("Mixed"); yield return typeof(Frozen).GetConstructors()[0]; yield return typeof(Signatures).GetMethod("Mixed")!.GetParameters()[0];
            yield return new MethodRef(typeof(Signatures).GetMethod("Described")!); yield return new MethodData(new Reflector(), typeof(Signatures).GetMethod("Described")!);
            yield return new LogEntry { Message = "m", Depth = 1, Type = LogType.Error };
            yield return ResponseCallTool.Success("raw"); yield return ResponseCallTool.Error("bad"); yield return ResponseCallValueTool<Vec3>.Error("typed");
        }

        [Fact]
        public void ToolResults()
        {
            var golden = new GoldenFile();
            var reflector = new Reflector();
            var tool = Tool(reflector, Closed(nameof(Methods.Give), typeof(object)));
            foreach (var result in Results())
            {
                _received = result;
                golden.Line($"{Dump.Of(result)} | {Try(() => { var r = tool.Run("r", new Dictionary<string, JsonElement>()).GetAwaiter().GetResult(); return $"{r.Status} {r.ErrorKind} {r.HttpStatusCode} {Json(r.StructuredContent)} {string.Join("~", r.Content.Select(c => c.Text))}"; })}");
                golden.Line($"  json {Try(() => reflector.JsonSerializer.Serialize(result, result?.GetType() ?? typeof(object)))}");
                golden.Line($"  to   {Try(() => result.ToJson(reflector) ?? "null")}");
            }
            golden.Check("tool-results");
        }

        // ── prompts and resources ──────────────────────────────────────────────────────────

        [Fact]
        public void Prompts()
        {
            var golden = new GoldenFile();
            foreach (var type in GoldenTypes.Common)
            {
                var prompt = RunPrompt.CreateFromStaticMethod(new Reflector(), "prompt", NullLogger.Instance, Closed(nameof(Methods.Take), type));
                golden.Section(Dump.Name(type));
                golden.Line($"schema {Try(() => Json(prompt.InputSchema))}");
                golden.Grouped(GoldenTypes.Values.Where((json, i) => i % 3 == 0 && GoldenTypes.SameEverywhere(type, json)), json =>
                {
                    _received = "<not called>";
                    return Try(() => { var r = prompt.Run("r", new Dictionary<string, JsonElement> { ["value"] = Element(json) }).GetAwaiter().GetResult(); return (r.Status == ResponseStatus.Success ? "ok " : "") + Dump.Of(_received) + " " + string.Join("~", r.Messages?.Select(m => m.Content?.Text) ?? Enumerable.Empty<string>()); });
                });
            }
            golden.Section("results");
            foreach (var result in Results().Where(r => !(r is ResponseCallTool)))
            {
                _received = result;
                var prompt = RunPrompt.CreateFromStaticMethod(new Reflector(), "prompt", NullLogger.Instance, Closed(nameof(Methods.Give), typeof(object)));
                golden.Line($"{Dump.Of(result)} | {Try(() => { var r = prompt.Run("r", new Dictionary<string, JsonElement>()).GetAwaiter().GetResult(); return $"{r.Status} {string.Join("~", r.Messages?.Select(m => m.Role + " " + m.Content?.Text) ?? Enumerable.Empty<string>())}"; })}");
            }
            golden.Check("prompts");
        }

        public static class ResourceMethods
        {
            public static ResponseResourceContent[] Read<T>(string uri, T value) { _received = value; return new[] { ResponseResourceContent.CreateText(uri, "t", "text/plain") }; }
        }

        [Fact]
        public void Resources()
        {
            var golden = new GoldenFile();
            foreach (var type in GoldenTypes.Common)
            {
                var resource = RunResourceContent.CreateFromStaticMethod(new Reflector(), NullLogger.Instance, typeof(ResourceMethods).GetMethod(nameof(ResourceMethods.Read))!.MakeGenericMethod(type));
                golden.Section(Dump.Name(type));
                golden.Grouped(new[] { "", "1", "1.5", "-1", "true", "x", "Green", "purple", "null", "2024-02-03", "3f2504e0-4f89-11d3-9a0c-0305e82c3301", "00:00:01", "1.2.3", "[1,2]", "{\"x\":1}", "{\"Name\":\"n\"}", "12.5C", "https://e.com" }.Where(text => GoldenTypes.SameEverywhere(type, text)), text =>
                {
                    _received = "<not called>";
                    return Try(() => { var r = resource.Run(new Dictionary<string, object?> { ["uri"] = "test://x", ["value"] = text }).GetAwaiter().GetResult(); return Dump.Of(_received) + " " + r[0].Text; });
                });
            }
            golden.Check("resources");
        }

        // ── SignalR ────────────────────────────────────────────────────────────────────────

        [Fact]
        public void SignalR()
        {
            var golden = new GoldenFile();
            var options = new Microsoft.AspNetCore.SignalR.JsonHubProtocolOptions();
            SignalR_JsonConfiguration.ConfigureJsonSerializer(new Reflector(), options);
            golden.Line("converters " + string.Join(",", options.PayloadSerializerOptions.Converters.Select(c => (c is TypedScalarJsonConverter typed ? typed.Scalar : c).GetType().Name)));
            SignalRGolden.Write(golden, options.PayloadSerializerOptions);
            foreach (var result in Results())
                golden.Line($"{Dump.Of(result)} | {Try(() => JsonSerializer.Serialize(result, result?.GetType() ?? typeof(object), options.PayloadSerializerOptions))}");
            golden.Check("signalr");
        }
    }
}
