using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace ReadyM.Api.Generators.Archetypes;

/// <summary>
/// Emits the component behind a mixin or an archetype's own accessors.
/// </summary>
/// <remarks>
/// Generators cannot be chained, so an archetype cannot declare a component for another generator to
/// finish. Everything a component needs has to be emitted from here. Today that is a plain local
/// component; a networked one will need the mask, change tracking and serialization that
/// <c>DeriveINetworkedComponentGenerator</c> emits today, lifted into this emitter so both entry
/// points produce the same thing.
/// </remarks>
internal static class ComponentEmitter
{
    /// <summary>
    /// Carries no values: its presence is the whole message, which is that the entity was created as
    /// this archetype or as one including it. That is what makes an archetype with no components of
    /// its own queryable, and what makes asking whether an entity is one mean something.
    /// </summary>
    public static void EmitMarker(StringBuilder sb, string name)
        => sb.AppendLine($"""
internal struct {name} : {ArchetypeNames.Component};
""");

    /// <summary>The values alone, for a component whose other half is emitted by the replicated emitter.</summary>
    /// <remarks>
    /// A hand-written networked component declares its own fields and the emitter adds everything
    /// around them. A generated one has nobody to declare them, so they come from here, in a partial
    /// the other half completes. The contracts sit on that other half.
    /// </remarks>
    public static void EmitFields(StringBuilder sb, string name, IReadOnlyList<AccessorModel> accessors)
    {
        var index = accessors.FirstOrDefault(accessor => accessor.IsIndex);
        // The other half states IReadyComponent and the propagation contract. Indexing and
        // allocation follow the fields, so they belong on the half that declares them.
        var contracts = Contracts(accessors, index is null ? null : $"{ArchetypeNames.IndexedComponent}<{index.Type}>");

        // The other half declares the masks, so the struct has fields in two declarations. Under the
        // default sequential layout that leaves their order undefined, which the compiler warns about in
        // every mod (CS0282). Nothing reads this component by memory layout: it crosses the wire through
        // its generated serialization, field by field. A hand-written networked component says the same.
        sb.AppendLine($$"""
[global::System.Runtime.InteropServices.StructLayout(global::System.Runtime.InteropServices.LayoutKind.Auto)]
internal partial struct {{name}}{{contracts}}
{
""");

        foreach (var accessor in accessors)
            sb.AppendLine($"""
    public {accessor.Type} {accessor.Field};
""");

        EmitInit(sb, accessors);
        EmitIndexedValue(sb, index);

        sb.AppendLine("""
}
""");
    }

    /// <summary>The extra contracts a component carries beyond being a component.</summary>
    private static string Contracts(IReadOnlyList<AccessorModel> accessors, string? first)
    {
        var carried = new List<string>();

        if (first is not null)
            carried.Add(first);

        if (accessors.Any(accessor => accessor.IsNativeContainer))
            carried.Add(ArchetypeNames.NativeInit);

        return carried.Count == 0 ? string.Empty : " : " + string.Join(", ", carried);
    }

    /// <summary>
    /// Creates the collections the component holds. A native collection is a handle to memory
    /// nobody has taken yet, so reading or adding before this has run faults. The store calls it
    /// once, as the entity is created.
    /// </summary>
    private static void EmitInit(StringBuilder sb, IReadOnlyList<AccessorModel> accessors)
    {
        var collections = accessors.Where(accessor => accessor.IsNativeContainer).ToList();

        if (collections.Count == 0)
            return;

        sb.AppendLine($$"""

    public void Init({{ArchetypeNames.AllocatorKind}} allocatorKind)
    {
""");

        foreach (var accessor in collections)
            sb.AppendLine($"""
        {accessor.Field}.TryCreate(allocatorKind);
""");

        sb.AppendLine("""
    }
""");
    }

    public static void Emit(StringBuilder sb, string name, IReadOnlyList<AccessorModel> accessors)
    {
        var index = accessors.FirstOrDefault(accessor => accessor.IsIndex);
        var contracts = Contracts(accessors, index is null
            ? ArchetypeNames.Component
            : $"{ArchetypeNames.IndexedComponent}<{index.Type}>");

        sb.AppendLine($$"""
internal struct {{name}}{{contracts}}
{
""");

        foreach (var accessor in accessors)
            sb.AppendLine($"""
    public {accessor.Type} {accessor.Field};
""");

        EmitInit(sb, accessors);
        EmitIndexedValue(sb, index);

        sb.AppendLine("""
}
""");
    }

    /// <summary>Friflo asks the component itself for the value it is indexed by.</summary>
    private static void EmitIndexedValue(StringBuilder sb, AccessorModel? index)
    {
        if (index is null)
            return;

        sb.AppendLine($"""

    public {index.Type} GetIndexedValue() => {index.Field};
""");
    }
}
