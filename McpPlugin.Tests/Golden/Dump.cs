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
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace com.IvanMurzak.McpPlugin.Tests.Golden
{
    /// <summary>A value as one line of text that does not go through the code under test.</summary>
    public static class Dump
    {
        public static string Of(object? value, int depth = 0)
        {
            switch (value)
            {
                case null: return "null";
                case string s: return "\"" + s + "\"";
                case bool b: return b ? "true" : "false";
                case char c: return "'" + (c == '\0' ? "\\0" : c.ToString()) + "'";
                case DateTime d: return $"DateTime {d:O} {d.Kind}";
                case DateTimeOffset o: return $"DateTimeOffset {o:O}";
                case Type t: return "type " + t.FullName;
                case MemberInfo m: return $"{m.MemberType} {m.DeclaringType?.FullName}.{m.Name}";
                case ParameterInfo parameter: return $"parameter {parameter.Member.Name}.{parameter.Name}";
                case Assembly a: return "assembly " + a.GetName().Name;
                case Delegate _: return "delegate";
                case JsonElement e: return $"json({e.ValueKind}) " + (e.ValueKind == JsonValueKind.Undefined ? "" : Compact(e));
                case JsonDocument doc: return "jsondoc " + Compact(doc.RootElement);
                case JsonNode n: return n.GetType().Name.Split('`')[0] + " " + n.ToJsonString();
                case System.Threading.CancellationToken _: return "cancellation token";
                case Exception ex: return ex.GetType().Name + "(" + ex.Message + ")";
            }
            var type = value.GetType();
            if (type.IsEnum) return $"{type.Name}.{value}";
            if (value is IFormattable f && (type.Namespace ?? "").StartsWith("System", StringComparison.Ordinal)) return $"{type.Name} {f.ToString(null, CultureInfo.InvariantCulture)}";
            if ((type.Namespace ?? "").StartsWith("System", StringComparison.Ordinal) && !(value is IEnumerable) && (type.IsPrimitive || type == typeof(Uri) || type == typeof(Version) || type.Namespace == "System.Net"))
                return $"{type.Name} {value}";
            if (depth > 5) return "…";
            if (value is IEnumerable items)
                return Name(type) + "[" + string.Join(", ", items.Cast<object?>().Take(20).Select(i => Of(i, depth + 1))) + "]";
            var members = type.GetFields(BindingFlags.Public | BindingFlags.Instance).Cast<MemberInfo>()
                .Concat(type.GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p => p.CanRead && p.GetIndexParameters().Length == 0))
                .OrderBy(m => m.Name, StringComparer.Ordinal)
                .Select(m => m.Name + "=" + Read(value, m, depth));
            return Name(type) + "{" + string.Join(", ", members) + "}";
        }

        static string Read(object owner, MemberInfo member, int depth)
        {
            try { return Of(member is FieldInfo f ? f.GetValue(owner) : ((PropertyInfo)member).GetValue(owner), depth + 1); }
            catch (Exception ex) { return "!" + (ex.InnerException ?? ex).GetType().Name; }
        }

        static string Compact(JsonElement e) => System.Text.Json.JsonSerializer.Serialize(e);

        public static string Name(Type type)
        {
            if (type.IsArray) return Name(type.GetElementType()!) + "[" + new string(',', type.GetArrayRank() - 1) + "]";
            var name = type.IsNested && !type.IsGenericParameter ? type.DeclaringType!.Name + "." + type.Name : type.Name;
            return type.IsGenericType ? name.Split('`')[0] + "<" + string.Join(",", type.GetGenericArguments().Select(Name)) + ">" : name;
        }
    }
}
