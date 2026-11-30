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
using com.IvanMurzak.McpPlugin.Common.Model;

namespace com.IvanMurzak.McpPlugin.Tests.Golden
{
    /// <summary>Every message type of the hub contract, written and read back with the options of one side of the connection.</summary>
    public static class SignalRGolden
    {
        public static void Write(GoldenFile golden, JsonSerializerOptions options)
        {
            foreach (var type in typeof(RequestCallTool).Assembly.GetTypes()
                .Where(t => t.IsPublic && t.IsClass && !t.IsAbstract && !t.ContainsGenericParameters && t.Namespace == typeof(RequestCallTool).Namespace && t.GetConstructor(Type.EmptyTypes) != null)
                .OrderBy(t => t.FullName, StringComparer.Ordinal))
            {
                var empty = Activator.CreateInstance(type)!;
                var full = Fill(Activator.CreateInstance(type)!, 0);
                golden.Line($"{type.Name} | {Json(empty, options)} | {Json(full, options)}");
                golden.Line($"  read {Read(Json(full, options), type, options)}");
                golden.Line($"  camel {Read(Json(full, new JsonSerializerOptions(options) { PropertyNamingPolicy = JsonNamingPolicy.CamelCase }), type, options)}");
            }
        }

        static string Json(object value, JsonSerializerOptions options)
        {
            try { return JsonSerializer.Serialize(value, value.GetType(), options); }
            catch (Exception ex) { return "!" + ex.GetType().Name + ": " + ex.Message; }
        }

        static string Read(string json, Type type, JsonSerializerOptions options)
        {
            try { return Json(JsonSerializer.Deserialize(json, type, options)!, options); }
            catch (Exception ex) { return "!" + ex.GetType().Name + ": " + ex.Message; }
        }

        static object Fill(object target, int depth)
        {
            foreach (var property in target.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p => p.CanWrite && p.GetIndexParameters().Length == 0))
            {
                var value = Make(property.PropertyType, property.Name, depth);
                if (value != null)
                    try { property.SetValue(target, value); } catch (TargetInvocationException) { }
            }
            return target;
        }

        static object? Make(Type type, string name, int depth)
        {
            type = Nullable.GetUnderlyingType(type) ?? type;
            if (type == typeof(string)) return "v-" + name;
            if (type == typeof(bool)) return true;
            if (type == typeof(int) || type == typeof(long)) return Convert.ChangeType(7, type);
            if (type == typeof(DateTime)) return new DateTime(2024, 1, 2, 3, 4, 5, DateTimeKind.Utc);
            if (type == typeof(TimeSpan)) return TimeSpan.FromSeconds(3);
            if (type.IsEnum) return Enum.GetValues(type).GetValue(Enum.GetValues(type).Length - 1);
            if (type == typeof(JsonElement)) return JsonDocument.Parse("{\"a\":[1,\"b\",null]}").RootElement.Clone();
            if (type == typeof(System.Text.Json.Nodes.JsonNode)) return System.Text.Json.Nodes.JsonNode.Parse("{\"a\":[1,\"b\",null]}");
            if (depth > 2) return null;
            if (type.IsArray) { var item = Make(type.GetElementType()!, name, depth + 1); var array = Array.CreateInstance(type.GetElementType()!, item == null ? 0 : 1); if (item != null) array.SetValue(item, 0); return array; }
            if (type.IsGenericType && (type.GetGenericTypeDefinition() == typeof(List<>) || type.GetGenericTypeDefinition() == typeof(IReadOnlyList<>) || type.GetGenericTypeDefinition() == typeof(IList<>)))
            {
                var list = (System.Collections.IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(type.GetGenericArguments()))!;
                if (Make(type.GetGenericArguments()[0], name, depth + 1) is { } item) list.Add(item);
                return list;
            }
            if (type.IsGenericType && type.GetGenericArguments().Length == 2 && type.GetGenericArguments()[0] == typeof(string) && type.Name.Contains("Dictionary"))
            {
                var map = (System.Collections.IDictionary)Activator.CreateInstance(typeof(Dictionary<,>).MakeGenericType(type.GetGenericArguments()))!;
                if (Make(type.GetGenericArguments()[1], name, depth + 1) is { } item) map["k"] = item;
                return map;
            }
            if (type.IsClass && !type.IsAbstract && type.GetConstructor(Type.EmptyTypes) != null && type.Namespace!.StartsWith("com.", StringComparison.Ordinal)) return Fill(Activator.CreateInstance(type)!, depth + 1);
            return null;
        }
    }
}
