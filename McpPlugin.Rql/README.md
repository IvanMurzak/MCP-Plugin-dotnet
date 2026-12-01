# com.IvanMurzak.McpPlugin.Rql

[RQL](https://www.nuget.org/packages/com.IvanMurzak.Rql/) as the value layer of
[McpPlugin](https://www.nuget.org/packages/com.IvanMurzak.McpPlugin/) tools, for plugins of game engines:

- `RqlToolBinding` (`IToolBinding`): describes a tool's argument types in RQL, converts what the agent sends (literals,
  `ref("Node3D#12")`, the engine's find function) and shows results as RQL query results;
- `RqlJsonConverter` (System.Text.Json): the engine's own types where no tool binding converts: prompt arguments, tools
  without a binding, structured content, and resource arguments;
- `RqlHost`: what differs between engines, in one class to derive from;
- `[RqlArgument]`: a parameter's description under RQL.

```csharp
sealed class GodotRqlHost : RqlHost
{
    protected override RqlEngine Engine => GodotRql.Engine;
    protected override void RunOnMainThread(Action action) => MainThread.Instance.Run(action); // inline on the main thread
    protected override bool IsEngineObject(Type type) => typeof(GodotObject).IsAssignableFrom(type);
    protected override string RefExample => "Node3D#12";
    protected override string? FindFunction => "godot.find";
    // … texts, JSON and thread rules are virtual members with defaults
}

var host = new GodotRqlHost();
reflector.JsonSerializer.AddConverter(new RqlJsonConverter(host));                      // before the Reflector's first use
new RqlToolBinding(host).Install(plugin.McpManager.ToolManager, ToolTextEscaping.Minimal); // on the main thread
```

What a result shows can be given back as an argument: text that would read as something else is quoted, objects are references
(`Node3D#12(Lamp)`, `{"$ref": …}`), a value of another type than the method (member, element) declares names its `$type`. A reference that does not resolve, or
an object literal that does not fit, is refused: it never becomes a name or a path.

Types a game or tool wrote for System.Text.Json mean the same here (RQL's "Serializer attributes"): a `[JsonConverter]` on a type,
enum or member reads the argument and writes the result, wherever the value occurs; `[JsonIgnore]` members are neither shown nor
taken; keys may be `[JsonPropertyName]`s. The engine's own types and RQL adapters win. Override `RqlHost.JsonOptions` with the
Reflector's options, which converters then get, and `RqlHost.Logger` to hear of Newtonsoft.Json converters (not run: add an
RQL adapter). `engine.SerializerAttributes = false` switches this off.

Arguments that are numbers, bools, texts, enums, dates or ids (and lists of them) and results of plain data need no main
thread (names of enums where the engine has no `EnumAliases`, dates and ids where it has no `CoerceText`: those are asked there), so such tools work while it hangs; code of the engine or the game (expressions, adapters, converters, computed
getters, lazy sequences, liveness) runs on the main thread. An adapter that only configures members, such as one for
`typeof(object)`, runs none for a value. See `RqlHost.EngineForPlainValues`.

Works without code generation (IL2CPP): use `AccessorMode.Reflection` for the engine
there. No static state: several plugins in one process each have their own host.

## License

This package is licensed under the Apache License 2.0. It depends on `com.IvanMurzak.Rql`, which is licensed under the
**PolyForm Shield License 1.0.0**: free to use, including in commercial products, except to provide a product that competes
with the licensor's products. `com.IvanMurzak.McpPlugin` itself does not depend on RQL.
