using System.Text;
using ReadyM.SDK.Attributes;

namespace ReadyM.SDK.Lua;

/// <summary>What a script declared, as the C# a mod author would have written, for the SDK's own generators to complete.</summary>
internal static class LuaModSource
{
    public static string Types(string ns, IEnumerable<LuaDeclared> types)
    {
        var source = Header(ns).AppendLine("using ReadyM.Api.Multiplayer.Generators;");
        foreach (var declared in types)
        {
            if (declared is LuaRpc rpc)
            {
                LuaRpcSource.Contracts(source, ns, rpc);
                continue;
            }

            if (declared is LuaEnum enumeration)
            {
                source.AppendLine($"public enum {declared.Name} {{ {string.Join(", ", enumeration.Names)} }}");
                continue;
            }

            if (declared is LuaShape shape)
            {
                LuaShapeSource.Write(source, ns, shape);
                continue;
            }

            if (declared is LuaStruct data)
            {
                source.AppendLine("[DeriveINetworkSerializable]");
                source.AppendLine($"public partial struct {data.Name} : global::ReadyM.Api.Multiplayer.Serialization.INetworkSerializable");
                source.AppendLine("{");
                foreach (var member in data.Fields)
                    source.AppendLine($"    public {Name(ns, member.Type)} {member.Name};");
                source.AppendLine("}");
                continue;
            }

            if (declared is not LuaEvent e)
                throw new InvalidOperationException($"{declared.GetType().Name} has no C# form");
            var reject = e.Reject is { } reason ? $", Reject = typeof({Name(ns, reason)})" : "";
            source.AppendLine($"[NetworkedEvent(EventScope.{e.Scope}, Policy.{e.Policy}{reject})]");
            source.AppendLine($"public partial struct {declared.Name}");
            source.AppendLine("{");
            foreach (var member in e.Fields)
                source.AppendLine($"    {(member.Role is null ? "" : $"[{member.Role}] ")}public {Name(ns, member.Type)} {member.Name} {{ get; set; }}");
            source.AppendLine("}");
        }

        return source.ToString();
    }

    /// <summary>
    /// The mod's entry and script lifetime. The script is held by a type of this assembly's own, so that two Lua mods do not
    /// register the same service.
    /// </summary>
    public static string Mod(string ns, string id, string side, IReadOnlyList<LuaDeclared> declarations)
    {
        var source = Header(ns);
        LuaRpc[] contracts = side == "Server" ? [.. declarations.OfType<LuaRpc>()] : [];
        var bindings = string.Join("\n        ", contracts.Select(rpc =>
            $"mod.BindRpc({Quoted(rpc.Name)}, services.Resolve<{rpc.Name}Handlers>());"));
        source.AppendLine($$"""
            public sealed class LuaScript : global::System.IDisposable
            {
                public void Dispose() => Mod.Dispose();
                public global::ReadyM.SDK.Lua.LuaMod Mod { get; } = global::ReadyM.SDK.Lua.LuaMods.Of({{Quoted(id)}});
            }

            [ModEntry]
            public sealed partial class LuaModEntry
            {
                private void Register(global::ReadyM.Api.DI.IDependencyRegistrar services)
                {
                    var script = new LuaScript();
                    services.RegisterSingleton(script);
                    script.Mod.Register<LuaModEntry>(services);
                }

                private void Init(global::ReadyM.Api.DI.IDependencyResolver services)
                {
                    var mod = services.Resolve<LuaScript>().Mod;
                    {{bindings}}
                    mod.Start(services, new LuaEntities(services.Resolve<global::ReadyM.SDK.{{side}}.Entities.IEntities>()), {{Quoted(side.ToLowerInvariant())}});
                }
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
                        foreach (var one in query.InScope(within).Entities())
                            found.Add(one);
                        return found;
                    }

                    if (dimension is { } inside)
                    {
                        {{(side == "Server" ? "foreach (var one in query.InDimension(inside).Entities()) found.Add(one); return found;" : "throw new global::System.InvalidOperationException(\"A client is in one dimension\");")}}
                    }

                    foreach (var one in query.Entities())
                        found.Add(one);
                    return found;
                }
            }
            """);

        if (side == "Server")
        {
            var interfaces = LuaSeeding.Kinds.Select(kind => $"global::ReadyM.SDK.Server.Seeding.I{kind}Seeder");
            source.AppendLine("[Service]");
            source.AppendLine($"public sealed partial class LuaSeeders(LuaScript script) : {string.Join(", ", interfaces)}");
            source.AppendLine("{");
            foreach (var kind in LuaSeeding.Kinds)
                source.AppendLine($"    public void Seed(global::ReadyM.SDK.Archetypes.Core.{kind} shape) => script.Mod.Seed({Quoted(kind)}, shape);");
            source.AppendLine("}");
        }

        foreach (var rpc in contracts)
            LuaRpcSource.Handlers(source, ns, rpc);

        // The loader scans what the entry's assembly references, and nothing else in it names the common one
        if (declarations.FirstOrDefault() is { } common)
            source.AppendLine($"internal static class LuaCommon {{ public static readonly global::System.Type Declared = typeof({Name(ns, common)}); }}");

        return source.ToString();
    }

    private static StringBuilder Header(string ns)
        => new StringBuilder().AppendLine("using ReadyM.SDK.Attributes;").AppendLine($"namespace {ns};");

    private static string Quoted(string text) => Microsoft.CodeAnalysis.CSharp.SymbolDisplay.FormatLiteral(text, quote: true);

    internal static string Name(string ns, object type) => type switch
    {
        LuaDeclared declared => $"global::{ns}.{declared.Name}",
        LuaContainer { Key: { } key } map => $"global::ReadyM.Native.Container.NativeDictionary<{Name(ns, key)}, {Name(ns, map.Element)}, global::ReadyM.Native.Container.{Hash(key)}>",
        LuaContainer list => $"global::ReadyM.Native.Container.NativeList<{Name(ns, list.Element)}>",
        _ => Name((Type)type),
    };

    private static string Hash(object key) => key switch
    {
        Type t when t == typeof(int) => "IntHash",
        Type t when t == typeof(uint) => "UIntHash",
        Type t when t == typeof(byte) => "ByteHash",
        Type t when t == typeof(ReadyM.Native.Container.NativeString64) => "NativeStringHash64",
        Type t when t == typeof(ReadyM.Native.Container.NativeString256) => "NativeStringHash256",
        _ => throw new ArgumentException($"No native dictionary hash for {key}"),
    };

    private static string Name(Type type) => Nullable.GetUnderlyingType(type) is { } inner
        ? Name(inner) + "?"
        : "global::" + type.FullName!.Replace('+', '.');
}
