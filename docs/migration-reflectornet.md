# Moving from ReflectorNet to McpPlugin

ReflectorNet is discontinued. What McpPlugin needs of it is part of McpPlugin (the releases after 8.26.1), with the same namespaces and
type names. Its object layer is gone: [RQL](https://github.com/IvanMurzak/RQL) takes its place.

| You have | Do |
| --- | --- |
| A project that only writes tools (`[AiTool]`, `MainThread.Instance.Run`) | [Change the references](#change-the-references), rebuild |
| A module with reflection converters (`IReflectorModule`, `Reflector.Converters`) | That, and [replace the removed API](#removed-api) |
| Code that uses `SerializedMember`, `Reflector.Serialize`, `TryModify` … | That, and [replace the removed API](#removed-api) |
| A compiled plugin you cannot rebuild | [Put the facade beside it](#the-600-facade) |
| The build error `MCPP001` | [MCPP001](#mcpp001) |
| A line in the log | [Log lines](#log-lines) |

Engine pages: Unity — [from ReflectorNet](https://github.com/IvanMurzak/Unity-MCP/blob/main/docs/migration-reflectornet.md),
[custom tools](https://github.com/IvanMurzak/Unity-MCP/blob/main/docs/custom-tools.md) and
[RQL](https://github.com/IvanMurzak/Unity-MCP/blob/main/docs/dev/rql.md); Godot —
[from ReflectorNet](https://github.com/IvanMurzak/Godot-MCP/blob/main/docs/migration-reflectornet.md), [custom tools](https://github.com/IvanMurzak/Godot-MCP/blob/main/docs/custom-tools.md),
[references of the project](https://github.com/IvanMurzak/Godot-MCP/blob/main/docs/install.md) and
[RQL](https://github.com/IvanMurzak/Godot-MCP/blob/main/docs/rql.md).

## What moved

| Type | Assembly and package now |
| --- | --- |
| `Reflector` (JSON, JSON Schema, instances, default values), `JsonSerializer`, `JsonSchema`, the JSON converters, `TypeUtils`, `TypeMemberUtils`, `AssemblyUtils`, `MethodUtils`, `StringUtils`, `MimeType`, `Consts`, `Logs`, `MethodRef`, `MethodData`, the loggers, extension methods | `McpPlugin.Common` (`com.IvanMurzak.McpPlugin.Common`) |
| `MethodWrapper`, `MainThread` | `McpPlugin` (`com.IvanMurzak.McpPlugin`) |

`using com.IvanMurzak.ReflectorNet…;` lines stay as they are. Remove only those of namespaces that no longer have a type:
`com.IvanMurzak.ReflectorNet.Converter`.

## Change the references

**csproj.** `com.IvanMurzak.McpPlugin` brings `com.IvanMurzak.McpPlugin.Common`:

```diff
-<PackageReference Include="com.IvanMurzak.ReflectorNet" Version="5.7.0" />
 <PackageReference Include="com.IvanMurzak.McpPlugin" Version="<new version>" />
```

Do not keep ReflectorNet 5 beside the new McpPlugin: both have the types, and the build fails with [`MCPP001`](#mcpp001).

**Unity.** The plugin installs its NuGet packages itself and removes the old ReflectorNet. In an `.asmdef` with
`overrideReferences`, list the assemblies the types are in now:

```diff
 "precompiledReferences": [
-    "ReflectorNet.dll",
+    "McpPlugin.Common.dll",
     "McpPlugin.dll"
 ]
```

**Godot.** Remove `com.IvanMurzak.ReflectorNet` from the project's `.csproj`; the other references are those of the
[install page](https://github.com/IvanMurzak/Godot-MCP/blob/main/docs/install.md).

Rebuild everything that was compiled against ReflectorNet, extensions too.

## MCPP001

`error MCPP001: ReflectorNet {version} cannot be used together with this McpPlugin, which has its types now. It comes from {…}.`

The project's references hold a `ReflectorNet.dll` older than 6.0.0. The compiler would report `CS0433` (the type is in both assemblies)
wherever one of its types is named, so the build stops before it, with one error per target framework. The message says what brings the assembly:

| It comes from | Do |
| --- | --- |
| the PackageReference of this project | Remove it. The types moved to McpPlugin; the `using` lines stay as they are |
| the package, which another package or project brings | `dotnet nuget why <project> com.IvanMurzak.ReflectorNet` names that one: update it to a version made for this McpPlugin, or remove it |
| a project, a file | Remove the reference |
| something that was compiled against ReflectorNet 5 and that nobody can rebuild | Reference `com.IvanMurzak.ReflectorNet` 6.0.0, [the facade](#the-600-facade), in this project: it replaces the old one |

The check is in the package `com.IvanMurzak.McpPlugin.Common` (`buildTransitive`), which every package of McpPlugin brings. Unity does not
run it. To switch it off:

```xml
<PropertyGroup>
  <McpPluginCheckReflectorNet>false</McpPluginCheckReflectorNet>
</PropertyGroup>
```

## Removed API

| Removed | Instead |
| --- | --- |
| `IReflectionConverter`, `GenericReflectionConverter<T>` and the other classes of `ReflectorNet.Converter`; `Reflector.Converters` (`Registry`) | For values of tools in an engine plugin: an RQL adapter (`RqlTypeAdapter<T>`, registered by an `IRqlModule`). For JSON (prompts, resources, tools of a plugin without a tool binding): a `System.Text.Json` converter, `Reflector.JsonSerializer.AddConverter` (before the Reflector is first used), or `[JsonConverter]` on the type. Neither replaces the converter of a type that has one: numbers, enums, dates, `Guid`, `Version` … |
| `Reflector.Converters.BlacklistType(s)` | `MemberTable.Hide` / `ExplicitOnly` in an RQL adapter, `[JsonIgnore]` on a member; a whole type: `RqlEngine.ExcludeTypes` |
| `SerializedMember`, `SerializedMemberList` as a parameter of a tool | The type itself: the agent gives it as a JSON object (an RQL value in an engine plugin). Any value: `object`, `JsonElement` or `JsonNode` |
| `SerializedMember` as a result, `Reflector.Serialize` | Return the object. To write JSON yourself: `Reflector.JsonSerializer.Serialize` / `SerializeToNode` |
| `Reflector.Deserialize`, `DeserializeValueSerializedMember` | `Reflector.JsonSerializer.Deserialize` |
| `Reflector.TryModify`, `TryPatch`, `TryModifyAt` | RQL `set` (`rql-mutate`, `RqlEngine`), or assign the members |
| `Reflector.TryReadAt`, `View`, `Grep` | An RQL query (`rql-query`, `RqlEngine`) |
| `Reflector.FindMethod`, `MethodCall`, `AllMethods` | RQL `call`; for a `MethodInfo` you have, `MethodWrapper.Create` / `CreateFromInstance` and `InvokeDict` |
| `Reflector.AreEqual` | `object.Equals`; RQL `==` |
| `Reflector.Error`, `ExtensionsMethodInfo`, `ExtensionsMethodPointerRef`, `ExtensionsSerializedMemberList`, `Print`, `Printer` | Your own text |
| `TypeUtils.GetTypeWithNamePriority`, `GetTypeWithObjectPriority`, `GetTypeWithValuePriority` | `TypeUtils.GetType(name)` and `obj.GetType()` |
| `DeserializationException`, `TypeInstantiationException`, `SerializationContext`, `DeserializationContext`, `MemberApplicationReport` … | `System.Text.Json.JsonException` of the JSON serializer; the receipt of an RQL mutation |

`IReflectorModule` still runs: use `ctx.Reflector.JsonSerializer.AddConverter` and `ctx.Scan` there. Tools with a tool binding
(`IToolBinding`: Unity, Godot, Brutal) do not use those converters: they need an RQL adapter instead, or `[JsonConverter]` on the type. In a plugin without an engine,
values are JSON, converted by `Reflector.JsonSerializer`; RQL for tools is the package
[`com.IvanMurzak.McpPlugin.Rql`](https://github.com/IvanMurzak/MCP-Plugin-dotnet/blob/main/McpPlugin.Rql/README.md), on which McpPlugin does
not depend (RQL's license is PolyForm Shield 1.0.0).

An adapter in place of a reflection converter:

```csharp
public sealed class MyModule : IRqlModule
{
    public int Order => 100;
    public void Configure(RqlModuleContext ctx) => ctx.AddAdapter(new HealthAdapter());
}

sealed class HealthAdapter : RqlTypeAdapter<Health>
{
    public override string Description => "Health: {current, max}";
    protected override void Members(MemberTable<Health> m) => m.Hide("Cache");
}
```

## Log lines

Every line names the assembly, module or tool it is about. `{…}` stands for what is filled in.

### `Assembly '{Assembly}' cannot be loaded completely. Missing: {Missing}. Skipped: {Skipped}.`

Warning (debug for an assembly that uses neither McpPlugin nor ReflectorNet). Types of the assembly need types that do not exist: those tools are not registered, all others are. A skill whose property uses removed API is skipped too. `and the types that need what is missing`: the runtime left out more types, which it does not name. When it was compiled
against ReflectorNet and what is missing is ReflectorNet's, the line adds `Types of ReflectorNet's object layer (SerializedMember, reflection converters) no longer exist`:
replace what `Missing` names ([Removed API](#removed-api)) and rebuild. `Missing: ReflectorNet`: the assembly itself is not there;
[change the references](#change-the-references) and rebuild, or [add the facade](#the-600-facade).

### `'{Name}' is not registered: it needs '{Missing}', which cannot be loaded.`

Warning. One tool, prompt or resource has a parameter, result or attribute of a missing type. Change its signature and rebuild.

### `Reflector modules found: {Modules}. They still run, but value converters (Reflector.Converters) are no longer used for tools.`

Warning when a module was compiled against ReflectorNet, else information. Move its converters and rebuild it: for tools with a tool
binding (Unity, Godot, Brutal) to an RQL adapter (`IRqlModule`); for other tools, prompts and resources to
`Reflector.JsonSerializer.AddConverter`. When it registers only JSON converters or scan rules, rebuilding is enough.

### `Reflector module '{Module}' of assembly '{Assembly}' failed and was skipped: it uses something that this version of McpPlugin does not have ({Error}).`

Error. The module calls removed API (`get_Converters`: `Reflector.Converters`); nothing it does after that call is done. Remove what it
registers there and rebuild.

### `An old ReflectorNet is loaded ({ReflectorNet}) and used by: {Assemblies}.`

Warning. A `ReflectorNet.dll` of version 5 is beside the new McpPlugin. Its `MainThread`, `Reflector` and JSON converters are other types
than McpPlugin's, so what these assemblies set there has no effect, and where they hand such an object to McpPlugin the call fails with
`MissingMethodException`. Delete the old `ReflectorNet.dll` (the package) and rebuild the assemblies, or replace it with the
[facade](#the-600-facade).

### A tool's error names a missing method or type

`MissingMethodException` / `TypeLoadException`, for example about `get_Converters`: the tool is registered, its body uses removed API.
Replace it and rebuild.

## The 6.0.0 facade

`com.IvanMurzak.ReflectorNet` 6.0.0 has no code: its `ReflectorNet.dll` forwards the types that moved to `McpPlugin.Common` and
`McpPlugin`, on which the package depends. It is for assemblies compiled against ReflectorNet 5 that nobody rebuilds. Reference it only to
run such an assembly:

```xml
<PackageReference Include="com.IvanMurzak.ReflectorNet" Version="6.0.0" />
```

With it, code that uses only moved types works unchanged. Removed types fail with `TypeLoadException` and removed members with
`MissingMethodException` when they are reached; McpPlugin skips those tools and modules and [says so](#log-lines). On Mono (Unity) a class
that derives from a removed type, a reflection converter, can hide other types of its assembly from the scan: rebuild that plugin.
[`PublicTypes-5.7.0.txt`](https://github.com/IvanMurzak/ReflectorNet/blob/main/ReflectorNet.Tests/PublicTypes-5.7.0.txt) lists where every
public type of 5.7.0 is, or that it was removed.
