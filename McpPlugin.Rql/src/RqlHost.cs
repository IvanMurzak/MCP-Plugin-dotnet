/*
┌────────────────────────────────────────────────────────────────────────┐
│  Author: Ivan Murzak (https://github.com/IvanMurzak)                   │
│  Repository: GitHub (https://github.com/IvanMurzak/MCP-Plugin-dotnet)  │
│  Copyright (c) 2026 Ivan Murzak                                        │
│  Licensed under the Apache License, Version 2.0.                       │
│  See the LICENSE file in the project root for more information.        │
└────────────────────────────────────────────────────────────────────────┘
*/

#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using com.IvanMurzak.McpPlugin.Common.Model;
using com.IvanMurzak.ReflectorNet.Utils;
using Microsoft.Extensions.Logging;
using global::Rql.Execution;
using TypeInfo = global::Rql.Execution.TypeInfo;

namespace com.IvanMurzak.McpPlugin.Rql
{
    /// <summary>
    /// What <see cref="RqlToolBinding"/> and <see cref="RqlJsonConverter"/> need to know of one engine: its RQL engine, its main
    /// thread, which types are its own and the texts that name its functions. One instance per RQL engine of a plugin; it
    /// keeps no global state, so several plugins in one process do not affect each other. Members are read from any thread.
    /// </summary>
    public abstract partial class RqlHost
    {
        // ------------------------------------------------------------ engine and threads

        /// <summary>The engine whose adapters describe, convert and present values. Read on the main thread for each use.</summary>
        protected internal abstract RqlEngine Engine { get; }

        /// <summary>
        /// The engine for values that need no main thread: arguments that are numbers, bools, texts, enums, dates, ids (and lists
        /// of them) or <see cref="IsPlainValue">plain values</see>, and results of plain data. Read on any thread; by default the engine last read on the
        /// main thread (<see cref="Engine"/> before that). What the host says of types (<see cref="RqlEngine.TypeDisplayName"/>, excluded types, <see cref="RqlTypeAdapter.ConfigureMembers"/>, the literal kinds of
        /// <see cref="MutationPolicy"/>) is asked on that thread then, from the type alone; where converting throws, the main thread is used. A tool must not
        /// return collections that another thread goes on changing.
        /// </summary>
        protected internal virtual RqlEngine EngineForPlainValues => _lastEngine ?? Engine;

        /// <summary>
        /// Runs <paramref name="action"/> on the main thread and waits for it; inline when called there (a caller waiting for
        /// itself would never return). Without a main thread: <c>action()</c>. An exception may arrive wrapped.
        /// </summary>
        protected internal abstract void RunOnMainThread(Action action);

        /// <summary>
        /// As <see cref="RunOnMainThread"/>, also while a modal window holds the main thread, where the engine can do that. For
        /// describing tools: a failed description is kept for good.
        /// </summary>
        protected internal virtual void RunThroughModalWindows(Action action) => RunOnMainThread(action);

        // ------------------------------------------------------------ types written for a serializer

        /// <summary>
        /// The serializer options that the <c>[JsonConverter]</c>s of types and members get, where <see cref="Engine"/> has none
        /// (<see cref="RqlEngine.JsonOptions"/>): override with the Reflector's, <c>reflector.JsonSerializerOptions</c>. Null: the serializer's defaults.
        /// </summary>
        protected internal virtual JsonSerializerOptions? JsonOptions => null;

        /// <summary>
        /// Told once per type what RQL does not do with it (a Newtonsoft.Json converter is not run), where <see cref="Engine"/> has
        /// no <see cref="RqlEngine.TypeWarning"/>; null: nobody is.
        /// </summary>
        protected internal virtual ILogger? Logger => null;

        // ------------------------------------------------------------ types

        /// <summary>
        /// Whether <paramref name="type"/> is a class of live engine objects (a node, a component, an asset): an argument names
        /// one (<see cref="HowToGive"/>), its members are not listed, and JSON holds its <c>$ref</c>.
        /// </summary>
        protected internal abstract bool IsEngineObject(Type type);

        /// <summary>
        /// Whether JSON of <paramref name="type"/> (never a Nullable) is RQL's (<see cref="RqlJsonConverter"/>): the engine
        /// objects and value types, no enums, no arrays. Asked when a schema is made: must not need <see cref="Engine"/>.
        /// </summary>
        protected internal virtual bool IsEngineType(Type type) => IsEngineObject(type);

        /// <summary>
        /// Whether a value of <paramref name="type"/> is plain data that JSON converts on the calling thread (a list of vectors
        /// would otherwise wait for the main thread once per element). The engine and its adapters must allow that.
        /// </summary>
        protected internal virtual bool IsPlainValue(Type type) => false;

        // ------------------------------------------------------------ texts of a tool's description

        /// <summary>A <c>$ref</c> of the engine as texts show it, e.g. <c>Node3D#12</c>.</summary>
        protected internal abstract string RefExample { get; }

        /// <summary>The RQL function that finds an object by its name, e.g. <c>godot.find</c>; null when there is none.</summary>
        protected internal abstract string? FindFunction { get; }

        /// <summary>The line above the types of a tool's arguments.</summary>
        protected internal virtual string Preamble =>
            "Argument types — give these arguments as RQL values (as in rql-mutate): {key: value, …}, [a, b], \"text\", 1.5, true, " +
            $"ref(\"{RefExample}\") from a query result{(FindFunction == null ? "" : $", {FindFunction}(\"Name\")")}; leave out keys you do not need:";

        /// <summary>
        /// What the agent reads of a type besides its adapter's description (<see cref="TypeInfo.Description"/>), joined with
        /// "; ": how to give an engine object (by a <c>Type#id</c> reference unless overridden). A type with neither text is shown by the keys of its literals.
        /// </summary>
        protected internal virtual string? HowToGive(Type type, TypeInfo info) =>
            IsEngineObject(type) && string.IsNullOrEmpty(info.Description) ? $"ref(\"{info.ShortName}#12\") from a query" : null;

        // ------------------------------------------------------------ arguments

        /// <summary>
        /// Whether the JSON object <c>{"$ref": "Node3D#12", …}</c>, the form results show objects in, may be that object where
        /// <paramref name="type"/> is expected, so that it is converted on the main thread and never given to the type's JSON converter; RQL decides
        /// what it is. Not for a type whose own data may have a <c>$ref</c> key (a dictionary).
        /// </summary>
        protected internal virtual bool AcceptsRefObject(Type type) => IsEngineObject(type);

        /// <summary>
        /// Whether a refused text that names something ("res://x.tres", "Root/Lamp") is refused with the reason it is none as
        /// plain text; otherwise always with the reason it is none as an expression.
        /// </summary>
        protected internal virtual bool ExplainsPlainText => true;

        /// <summary>Added to the reason when a refused argument holds <c>ref("Name")</c>, a name where a <c>$ref</c> belongs.</summary>
        protected internal virtual string RefByNameHint(string name) =>
            $"; ref() takes a $ref from a query result (\"{RefExample}\"), not a name" + (FindFunction == null ? "" : $": find it with {FindFunction}(\"{name}\")");

        /// <summary>The text of a refused value: the reason and the type the agent should give (as the tool's description shows it).</summary>
        protected internal virtual string Refusal(string? reason, string expected) => $"{reason?.TrimEnd('.')}. Expected {expected}";

        // ------------------------------------------------------------ results

        /// <summary>
        /// Whether <paramref name="block"/>, which a tool returned next to structured content, only repeats that content
        /// (<paramref name="data"/>), which the result's text replaces; any other block stays.
        /// </summary>
        protected internal virtual bool IsDataBlock(ContentBlock block, JsonNode data) =>
            block.Type == Common.Consts.ContentType.Text && (block.MimeType == Common.Consts.MimeType.TextJson || block.Text == data.ToJsonString());

        // ------------------------------------------------------------ JSON (RqlJsonConverter)

        /// <summary>
        /// Whether <paramref name="json"/> given for a plain value (<see cref="IsPlainValue"/>) is converted on the calling thread:
        /// it is no text, which may be an expression that reads the scene. Override to add text that never is ("(1, 2, 3)").
        /// </summary>
        protected internal virtual bool IsPlainJson(JsonElement json) => json.ValueKind != JsonValueKind.String;

        /// <summary>Whether a JSON number or bool that is no value of <paramref name="type"/> may be the text of one (a name).</summary>
        protected internal virtual bool AcceptsNumberAsText(Type type) => false;

        /// <summary>Whether a value of <paramref name="type"/> can be the key of a JSON object (its result text, read back as RQL).</summary>
        protected internal virtual bool IsJsonKey(Type type) => false;

        /// <summary>What a refused JSON value names as expected; null = the type as a tool's description shows it.</summary>
        protected internal virtual string? ExpectedJson(TypeInfo info) => null;

        /// <summary>The description the reflected schema has instead of the type's .NET members; null = the reflected schema.</summary>
        protected internal virtual string? JsonSchemaDescription(Type type) => null;

        /// <summary>
        /// The members JSON shows of a value that is no engine object, by JSON name (<see cref="LiteralMembers"/>,
        /// <see cref="NamedMembers"/>); null = the value as a query result shows it. Asked once per type.
        /// </summary>
        protected internal virtual IReadOnlyList<KeyValuePair<string, MemberAccessor>>? JsonMembers(TypeInfo info) => null;

        /// <summary>
        /// For <see cref="JsonMembers"/>: what a literal of the type sets, plus the engine objects it refers to; null when
        /// nothing can be set or a copy writes through to shared state.
        /// </summary>
        protected IReadOnlyList<KeyValuePair<string, MemberAccessor>>? LiteralMembers(TypeInfo info)
        {
            if (info.WritesThrough) return null;
            var members = info.ImplicitMembers.Where(m => m.Member == null || !LoadedAttributes.Has<ObsoleteAttribute>(m.Member))
                .Where(m => m.InLiterals || IsEngineObject(m.Type)).ToList();
            return members.Any(m => m.InLiterals) ? members.Select(m => new KeyValuePair<string, MemberAccessor>(m.Name, m)).ToList() : null;
        }

        /// <summary>For <see cref="JsonMembers"/>: these members, "as=member" where the JSON name is another one.</summary>
        protected static IReadOnlyList<KeyValuePair<string, MemberAccessor>> NamedMembers(TypeInfo info, params string[] names) =>
            names.Select(n => n.Split('=')).Select(n => new KeyValuePair<string, MemberAccessor>(n[0], info.Find(n[n.Length - 1])
                ?? throw new ArgumentException($"{info.FriendlyName} has no member '{n[n.Length - 1]}'"))).ToList();
    }
}
