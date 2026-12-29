using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace ReadyM.Api.Generators.Archetypes;

/// <summary>
/// Emits the chunk-backed twin of a declaration: the same properties, reached off a chunk.
/// </summary>
/// <remarks>
/// The slots arrive in the order the component set lists them, which is the declaration's own
/// component first and then one per mixin it includes. An included archetype is flattened in the
/// order its own set lists them, so the order is always knowable here.
/// <para>
/// Every shape gets a view, whichever side the project is for.
/// </para>
/// </remarks>
internal static class ChunkViewEmitter
{
    public static void Emit(StringBuilder sb, DeclarationModel model, Compilation compilation, bool host, bool chunkWrites = true)
    {
        var boxable = compilation.GetTypeByMetadataName("Neo.IronLua.IBoxable") is not null;
        var view = ArchetypeNames.ViewOf(model.Symbol);
        var qualified = ArchetypeNames.QualifiedViewOf(model.Symbol);
        var slots = Slots(model);
        var fields = Held(slots).Select(slot => slot.Field).ToList();

        sb.AppendLine($$"""
/// <summary>The shape as a walk by view hands it over, read off the chunk. Valid only inside the loop that produced it.</summary>
{{model.Access}} readonly ref struct {{view}} : {{ChunkNames.ChunkView}}<{{qualified}}>{{(boxable ? ", global::Neo.IronLua.IBoxable" : "")}}
{
    {{(boxable ? "object global::Neo.IronLua.IBoxable.Box() => Keep();" : "")}}
""");

        foreach (var field in fields)
            sb.AppendLine($"""
    private readonly {ChunkNames.ComponentChunk} {field};
""");

        // A reference rather than a span: this is copied per entity, and the length is not
        // needed because the loop never walks past the chunk it bound.
        sb.AppendLine($"""
    private readonly ref readonly {ArchetypeNames.RawEntity} _entities;
    private readonly {ArchetypeNames.EntityHandle} _prototype;
    private readonly int _index;

""");

        EmitConstructor(sb, view, fields);
        EmitBinding(sb, model, qualified, slots);
        if (host)
            EmitOf(sb, model, qualified, slots);

        EmitAccessors(sb, model, slots, chunkWrites);

        sb.AppendLine("""
}
""");

        if (host)
            EmitAsView(sb, model, qualified, slots, compilation);
    }

    private static void EmitConstructor(StringBuilder sb, string view, IReadOnlyList<string> fields)
    {
        var parameters = fields.Select(field => $"{ChunkNames.ComponentChunk} {Parameter(field)}").ToList();

        parameters.Add($"ref readonly {ArchetypeNames.RawEntity} entities");
        parameters.Add($"{ArchetypeNames.EntityHandle} prototype");
        parameters.Add("int index");

        sb.AppendLine($$"""
    private {{view}}({{string.Join(", ", parameters)}})
    {
""");

        foreach (var field in fields)
            sb.AppendLine($"""
        {field} = {Parameter(field)};
""");

        sb.AppendLine("""
        _entities = ref entities;
        _prototype = prototype;
        _index = index;
    }
""");
    }

    private static void EmitBinding(StringBuilder sb, DeclarationModel model, string qualified, IReadOnlyList<Slot> slots)
    {
        var held = Held(slots);
        var arguments = held
            .Select(slot => $"new {ChunkNames.ComponentChunk}(slots[{slot.Index}])")
            .Concat(["in global::System.Runtime.InteropServices.MemoryMarshal.GetReference(entities)", "prototype", "0"]);

        var moved = held.Select(slot => slot.Field).Concat(["in _entities", "_prototype", "index"]);

        // An older referenced mixin may lack the single-entity accessor. Keep ordinary walks usable
        // and let the interface's default implementation explain that the mixin needs rebuilding.
        if (held.All(slot => slot.Include is null || CanBindComponent(slot.Include.Type, model.Symbol.ContainingAssembly)))
        {
            var single = held
                .Select(slot => $"{slot.Include?.Accessors ?? model.QualifiedAccessors}.{AccessorEmitter.BindComponentName}(handle)")
                .Concat(["in entity", "handle", "0"]);

            sb.AppendLine($"""

    static {qualified} {ChunkNames.ChunkView}<{qualified}>.BindEntity(in {ArchetypeNames.RawEntity} entity, {ArchetypeNames.EntityHandle} handle)
        => new({string.Join(", ", single)});
""");
        }

        sb.AppendLine($"""

    public static int SlotCount => {slots.Count};

    public static {ArchetypeNames.ComponentSet} Components => {model.QualifiedAccessors}.Components;

    public static {qualified} Bind(
        global::System.ReadOnlySpan<{ChunkNames.ChunkSlot}> slots,
        global::System.ReadOnlySpan<{ArchetypeNames.RawEntity}> entities,
        {ArchetypeNames.EntityHandle} prototype)
        => new({string.Join(", ", arguments)});

    [global::System.Runtime.CompilerServices.MethodImpl(global::System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    public {qualified} At(int index) => new({string.Join(", ", moved)});

    /// <summary>
    /// The way out to anything a chunk view cannot do, such as a structural change after the loop.
    /// </summary>
    public {ArchetypeNames.EntityHandle} Handle
        => _prototype.For(global::System.Runtime.CompilerServices.Unsafe.Add(ref global::System.Runtime.CompilerServices.Unsafe.AsRef(in _entities), _index));

    /// <summary>
    /// This entity as the shape, which is what a view cannot be: one outlives the loop, the other does not.
    /// </summary>
    /// <remarks>
    /// For collecting entities to act on afterwards. The shape reads through a handle rather than the
    /// chunk, so it costs a lookup per value; inside the loop the view is the cheaper way to read.
    /// </remarks>
    public {model.QualifiedName} Keep() => new(Handle);
""");
    }

    private static bool CanBindComponent(INamedTypeSymbol shape, IAssemblySymbol assembly)
        => SymbolEqualityComparer.Default.Equals(shape.ContainingAssembly, assembly)
           || shape.ContainingNamespace.GetTypeMembers(AccessorEmitter.ClassNameOf(shape.Name))
               .Any(accessors => !accessors.GetMembers(AccessorEmitter.BindComponentName).IsEmpty);

    /// <summary>
    /// A view over the component a caller already holds, in place: the chunk it is made of is one component long, read at
    /// index 0, and the entity is the caller's own reference.
    /// </summary>
    /// <remarks>
    /// A helper for converting from the internal component API to the views, which only the game integration does, so
    /// it is emitted for a host project only and is always internal. Only for a shape whose view holds exactly its own
    /// one component: it names that component's type, which only the assembly that declared it should do, so a view
    /// over several components, or of a shape that only includes others, has none.
    /// </remarks>
    private static void EmitOf(
        StringBuilder sb,
        DeclarationModel model,
        string qualified,
        IReadOnlyList<Slot> slots)
    {
        if (OwnComponent(slots) is not { } slot)
            return;

        var component = ComponentOf(model, slot);

        sb.AppendLine($"""

    /// <summary>
    /// Over the component where it lies, for a caller that already holds it. Valid only as long as it is.
    /// </summary>
    /// <remarks>
    /// <paramref name="world"/> is any handle of the world the entity lives in: the view uses only the entity API it carries.
    /// The component and the entity must be the same entity's, and the view must not live across a structural change to it.
    /// </remarks>
    /// <exclude />
    {ArchetypeNames.Hidden}
    internal static {qualified} Of(ref {component} component, in {ArchetypeNames.RawEntity} entity, {ArchetypeNames.EntityHandle} world)
        => new({ChunkNames.ComponentChunk}.Of(ref component), in entity, world, 0);
""");
    }

    /// <summary>The one slot a view holds when it holds exactly one and it is the shape's own, or null.</summary>
    private static Slot? OwnComponent(IReadOnlyList<Slot> slots)
    {
        var held = Held(slots);

        return held.Count == 1 && held[0].Include is null ? held[0] : null;
    }

    /// <summary>
    /// The way to a view from the component itself, after a view over one component, and only for the shape that
    /// itself declares that component. The extension is <c>AsView</c>, or <c>As{Shape}View</c> where several shapes
    /// in this compilation each declare the same component through <c>[ExplicitComponent]</c>, because two
    /// extensions of one name on one component would not be callable.
    /// </summary>
    private static void EmitAsView(
        StringBuilder sb,
        DeclarationModel model,
        string qualified,
        IReadOnlyList<Slot> slots,
        Compilation compilation)
    {
        // The same shapes as Of: the one view over its own single component.
        if (OwnComponent(slots) is not { } own)
            return;

        var component = ComponentOf(model, own);

        var method = model.ExplicitComponent is not null && DeclaredOverCount(component, compilation) > 1
            ? $"As{ArchetypeNames.ViewOf(model.Symbol)}"
            : "AsView";

        sb.AppendLine($$"""

/// <exclude />
{{ArchetypeNames.Hidden}}
internal static class {{ArchetypeNames.ViewOf(model.Symbol)}}Of
{
    /// <exclude />
    {{ArchetypeNames.Hidden}}
    public static {{qualified}} {{method}}(this ref {{component}} component, in {{ArchetypeNames.Entity}} entity, {{ArchetypeNames.EntityHandle}} world)
        => {{qualified}}.Of(ref component, in entity.RawEntity, world);
}
""");
    }

    /// <summary>The component a held slot reads.</summary>
    private static string ComponentOf(DeclarationModel model, Slot slot)
    {
        var owner = slot.Include is null ? model : DeclarationModel.For(slot.Include.Type);

        return owner.QualifiedComponent;
    }

    /// <summary>
    /// How many shapes in this compilation declare the given component as their own, which only an
    /// <c>[ExplicitComponent]</c> can do for more than one. Scanned each time it is asked, which is only for a shape
    /// that explicitly declares a single component.
    /// </summary>
    private static int DeclaredOverCount(string component, Compilation compilation)
    {
        var declared = 0;

        foreach (var type in Declared(compilation.Assembly.GlobalNamespace))
        {
            var other = DeclarationModel.For(type);

            if (other.ExplicitComponent is null || other.QualifiedComponent != component)
                continue;

            var held = Held(Slots(other));

            if (held.Count == 1 && held[0].Include is null)
                declared++;
        }

        return declared;
    }

    /// <summary>The shapes written in this compilation: the ones that get a view generated for them.</summary>
    private static IEnumerable<INamedTypeSymbol> Declared(INamespaceSymbol containing)
    {
        foreach (var type in containing.GetTypeMembers())
            if (type.GetAttributes().Any(attribute => attribute.AttributeClass?.ToDisplayString()
                    is ArchetypeNames.ArchetypeAttribute or ArchetypeNames.MixinAttribute))
                yield return type;

        foreach (var child in containing.GetNamespaceMembers())
            foreach (var type in Declared(child))
                yield return type;
    }

    private static void EmitAccessors(StringBuilder sb, DeclarationModel model, IReadOnlyList<Slot> slots, bool writes)
    {
        var own = slots.FirstOrDefault(slot => slot is { Include: null, IsMarker: false });

        if (own is not null)
            foreach (var accessor in model.Accessors)
                Property(sb, accessor, model.QualifiedAccessors, own.Field, model.IndexedBy is not null, writes,
                    inheritsFrom: ArchetypeNames.DocSource(model.Symbol, accessor.Name));

        foreach (var (include, accessor) in model.FlattenedAccessors())
        {
            var slot = slots.FirstOrDefault(candidate =>
                !candidate.IsMarker && candidate.Include?.TypeName == include.TypeName);

            if (slot is not null)
                Property(sb, accessor, include.Accessors, slot.Field,
                    DeclarationModel.For(include.Type).IndexedBy is not null, writes, include.Named(accessor.Name), include.IsHidden,
                    ArchetypeNames.DocSource(include.Type, accessor.Name));
        }

        if (own is not null)
            foreach (var forward in model.Forwards.Where(forward => writes || forward.Changes is null))
                AccessorEmitter.ForwardedFromChunk(sb, forward, model.QualifiedAccessors, own.Field);

        foreach (var computed in model.Computed)
            AccessorEmitter.ForwardedFromChunk(sb, computed, model.QualifiedAccessors, field: "",
                docSource: ArchetypeNames.DocSource(model.Symbol, computed.Name));

        foreach (var (include, forward) in model.FlattenedForwards())
        {
            // As with a value, a view that does not write has nothing that changes a collection
            if (!writes && forward.Changes is not null)
                continue;

            var slot = slots.FirstOrDefault(candidate =>
                !candidate.IsMarker && candidate.Include?.TypeName == include.TypeName);

            if (slot is not null)
                AccessorEmitter.ForwardedFromChunk(
                    sb, forward, include.Accessors, slot.Field, include.Named(forward), include.IsHidden,
                    forward.IsComputed ? ArchetypeNames.DocSource(include.Type, forward.Name) : null);
        }
    }

    private static void Property(
        StringBuilder sb,
        AccessorModel accessor,
        string accessors,
        string field,
        bool indexed,
        bool writes,
        string? name = null,
        bool hidden = false,
        string? inheritsFrom = null)
    {
        // A value the shape keeps to itself is not put on its chunk view either.
        if (!accessor.IsExposed)
            return;

        var called = name ?? accessor.Name;

        sb.AppendLine();

        if (inheritsFrom is not null)
            sb.AppendLine($"""
    /// <inheritdoc cref="{inheritsFrom}"/>
""");

        if (hidden)
            sb.AppendLine($"""
    {ArchetypeNames.Hidden}
""");

        if (!accessor.HasSetter || indexed || !writes)
        {
            sb.AppendLine($"""
    public {accessor.Type} {called} => {accessors}.Get{accessor.Name}({field}, _index);
""");
            return;
        }

        sb.AppendLine($$"""
    public {{accessor.Type}} {{called}}
    {
        get => {{accessors}}.Get{{accessor.Name}}({{field}}, _index);
        set => {{accessors}}.Set{{accessor.Name}}({{field}}, _index, Handle, value);
    }
""");
    }

    /// <summary>The component set's order, which is what the query asks the owning side for.</summary>
    private static IReadOnlyList<Slot> Slots(DeclarationModel model)
        => model.ComponentOwners().Select((owner, index) => new Slot(index, owner)).ToList();

    /// <summary>The slots the view actually holds: a marker takes an index but no field.</summary>
    private static IReadOnlyList<Slot> Held(IReadOnlyList<Slot> slots)
        => slots.Where(slot => !slot.IsMarker).ToList();

    private static string Parameter(string field) => field.TrimStart('_');

    private sealed class Slot(int index, ComponentOwner owner)
    {
        public int Index { get; } = index;

        public IncludeModel? Include { get; } = owner.Include;

        /// <summary>A marker takes a slot but holds nothing, so the view never reads it.</summary>
        public bool IsMarker { get; } = owner.IsMarker;

        // Named by position rather than by the include, because two declarations in different
        // namespaces can share a simple name and the fields would collide.
        public string Field { get; } = owner.Include is null ? "_own" : $"_slot{index}";
    }
}
