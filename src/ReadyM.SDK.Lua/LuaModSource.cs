using System.Text;
using ReadyM.SDK.Attributes;

namespace ReadyM.SDK.Lua;

/// <summary>What a script declared, as the C# a mod author would have written, for the SDK's own generators to complete.</summary>
internal static class LuaModSource
{
    public static string Types(string ns, IEnumerable<LuaDeclared> types)
    {
        var source = Header(ns);
        foreach (var declared in types)
        {
            var (attribute, kind, partial, members) = declared switch
            {
                LuaEvent e => ($"[NetworkedEvent(EventScope.{e.Scope}, Policy.{e.Policy})]", "partial struct", "", e.Members),
                LuaShape s => ($"[Archetype(Networked = {(s.Networked ? "true" : "false")})]", "readonly partial struct", "partial ", s.Members),
                _ => throw new InvalidOperationException($"{declared.GetType().Name} has no C# form"),
            };
            source.AppendLine(attribute);
            source.AppendLine($"public {kind} {declared.Name}");
            source.AppendLine("{");
            foreach (var member in members)
                source.AppendLine($"    {(member.Role is null ? "" : $"[{member.Role}] ")}public {partial}{Name(ns, member.Type)} {member.Name} {{ get; set; }}");
            source.AppendLine("}");
        }

        return source.ToString();
    }

    /// <summary>
    /// The mod's entry and its handlers. The script is held by a type of this assembly's own, so that two Lua mods do not
    /// register the same service.
    /// </summary>
    public static string Mod(string ns, string id, string side, LuaDeclarations declarations)
    {
        var source = Header(ns);
        source.AppendLine($$"""
            public sealed class LuaScript
            {
                public global::ReadyM.SDK.Lua.LuaMod Mod { get; } = global::ReadyM.SDK.Lua.LuaMods.Of({{Quoted(id)}});
            }

            [ModEntry]
            public sealed partial class LuaModEntry
            {
                private void Register(global::ReadyM.Api.DI.IDependencyRegistrar services) => services.RegisterSingleton(new LuaScript());

                private void Init(global::ReadyM.Api.DI.IDependencyResolver services) => services.Resolve<LuaScript>().Mod.Start(services, new LuaEntities(services.Resolve<global::ReadyM.SDK.{{side}}.Entities.IEntities>()));
            }

            // Each side's IEntities is a type of its own, so what is not in their shared half is written against this side's
            internal sealed class LuaEntities(global::ReadyM.SDK.{{side}}.Entities.IEntities entities) : global::ReadyM.SDK.Lua.ILuaEntities
            {
                public global::ReadyM.SDK.Entities.IEntitiesBase Base => entities;

                public global::System.Collections.Generic.List<object> Query<T>(global::ReadyM.SDK.Archetypes.Scope? scope, global::ReadyM.Api.Idents.DimensionId? dimension)
                    where T : struct, global::ReadyM.SDK.Archetypes.IArchetypeQueryable
                {
                    var found = new global::System.Collections.Generic.List<object>();
                    var query = entities.Query<T>();
                    if (scope is { } within)
                    {
                        foreach (var one in query.InScope(within))
                            found.Add(one);
                        return found;
                    }

                    if (dimension is { } inside)
                    {
                        {{(side == "Server" ? "foreach (var one in query.InDimension(inside)) found.Add(one); return found;" : "throw new global::System.InvalidOperationException(\"A client is in one dimension\");")}}
                    }

                    using var walk = query.Identities();
                    while (walk.MoveNext())
                        found.Add(walk.Current);
                    return found;
                }

                public bool Delete<T>(T shape) where T : struct, global::ReadyM.SDK.Archetypes.IArchetypeQueryable => entities.Delete(shape);
            }
            """);

        if (declarations.UpdateFunctions.Count > 0)
            source.AppendLine(Updating("LuaUpdate", "UpdateOrderAttribute.DefaultPriority", late: false));
        if (declarations.LateUpdateFunctions.Count > 0)
            source.AppendLine(Updating("LuaLateUpdate", "int.MaxValue", late: true));

        if (declarations.Handlers.Count == 0)
            return source.ToString();

        source.AppendLine("[Service]");
        source.AppendLine("public sealed partial class LuaHandlers(LuaScript script)");
        source.AppendLine("{");
        for (var i = 0; i < declarations.Handlers.Count; i++)
        {
            var handler = declarations.Handlers[i];
            var type = Name(ns, handler.Event is LuaDeclared ? handler.Event : LuaReading.TypeOf(handler.Event, "on"));
            var filter = handler.Stage == Stage.Filter;
            source.AppendLine($"    [EventHandler(Stage.{handler.Stage})]");
            source.AppendLine($"    public void Handler{i}({(filter ? "ref" : "in")} {type} networkEvent, global::ReadyM.SDK.Events.EventContext context)");
            source.AppendLine(filter
                ? $"        => networkEvent = ({type})script.Mod.Filter({i}, networkEvent, context);"
                : $"        => script.Mod.Handle({i}, networkEvent, context);");
        }

        source.AppendLine("}");
        return source.ToString();
    }

    private static string Updating(string name, string priority, bool late) => $$"""
        [Service]
        public sealed partial class {{name}}(LuaScript script)
        {
            [UpdateOrder({{priority}})]
            private void Update() => script.Mod.Update(Time, late: {{(late ? "true" : "false")}});
        }
        """;

    private static StringBuilder Header(string ns)
        => new StringBuilder().AppendLine("using ReadyM.SDK.Attributes;").AppendLine($"namespace {ns};");

    private static string Quoted(string text) => Microsoft.CodeAnalysis.CSharp.SymbolDisplay.FormatLiteral(text, quote: true);

    private static string Name(string ns, object type) => type is LuaDeclared declared ? $"global::{ns}.{declared.Name}" : Name((Type)type);

    private static string Name(Type type) => Nullable.GetUnderlyingType(type) is { } inner
        ? Name(inner) + "?"
        : "global::" + type.FullName!.Replace('+', '.');
}
