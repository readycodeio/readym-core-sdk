using System.Text;
using static ReadyM.SDK.Lua.LuaModSource;

namespace ReadyM.SDK.Lua;

/// <summary>Write ordinary SDK declarations. Their generated handlers keep the SDK's own lifetime and ordering.</summary>
internal static class LuaShapeSource
{
    internal static void Write(StringBuilder source, string ns, LuaShape shape)
    {
        var delivery = shape.Delivery is { } mode ? $", Delivery = Delivery.{mode}" : "";
        if (shape.Mixin)
            source.AppendLine($"[ArchetypeMixin(Replication.{shape.Replication}{delivery})]");
        else
        {
            var replication = shape.Replication is { } rule ? $", Replication = Replication.{rule}" : "";
            source.AppendLine($"[Archetype(Networked = {(shape.Networked ? "true" : "false")}{replication}{delivery})]");
        }

        if (shape.Extends is { } target)
            source.AppendLine($"[Extends(typeof({Name(ns, target)}))]");
        if (shape.IncludeArchetype is { } parent)
            source.AppendLine($"[IncludeArchetype(typeof({Name(ns, parent)}))]");
        foreach (var include in shape.Includes)
        {
            var prefix = include.Prefix is { } text ? $", \"{text}\"" : "";
            source.AppendLine($"[Include(typeof({Name(ns, include.Type)}){prefix})]");
        }
        foreach (var tag in shape.Tags)
            source.AppendLine($"[Tag(typeof({Name(ns, tag)}))]");

        var scope = shape.Scope ? " : global::ReadyM.SDK.Archetypes.IScope" : "";
        source.AppendLine($"public readonly partial struct {shape.Name}{scope}");
        source.AppendLine("{");
        foreach (var field in shape.Fields)
            WriteField(source, ns, field);
        Hook("OnCreated", "CreateHandler");
        Hook("OnDeleted", "DeleteHandler");
        source.AppendLine("}");

        void Hook(string name, string attribute)
        {
            if (!shape.Members.ContainsKey(name))
                return;
            // Bind once after loading. The common assembly has no dependency on the Lua runtime.
            source.AppendLine($"    internal static global::System.Action<{shape.Name}> Lua{name};");
            source.AppendLine($"    [{attribute}] private void {name}() => Lua{name}?.Invoke(this);");
        }
    }

    private static void WriteField(StringBuilder source, string ns, LuaMember field)
    {
        if (field.Options is { } options)
        {
            if (options.Predictable)
                source.AppendLine("    [Predictable]");
            if (options.Index)
                source.AppendLine("    [Index]");
            if (options.Quantize is { } q)
                source.AppendLine(FormattableString.Invariant($"    [Quantize({q.Min:R}f, {q.Max:R}f, {q.Bits})]"));
            if (options.Angle is { } bits)
                source.AppendLine($"    [QuantizeAngle({bits})]");
            if (options.Half)
                source.AppendLine("    [HalfPrecision]");
        }
        var access = field.Type is LuaContainer ? "private" : "public";
        source.AppendLine($"    {access} partial {Name(ns, field.Type)} {field.Name} {{ get; set; }}");
    }
}
