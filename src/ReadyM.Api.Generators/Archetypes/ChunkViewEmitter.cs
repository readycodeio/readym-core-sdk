using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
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
    public static void Emit(SourceWriter writer, DeclarationModel model, Compilation compilation, bool host, bool chunkWrites = true)
    {
        var view = ArchetypeNames.ViewOf(model.Symbol);
        var qualified = ArchetypeNames.QualifiedViewOf(model.Symbol);
        var slots = Slots(model);
        var fields = Held(slots).Select(slot => slot.Field).ToList();

        writer.Line("/// <summary>Walks this shape by chunk. Valid only inside the loop that produced it.</summary>");

        using (writer.Braces($"{model.Access} readonly ref struct {view} : {ChunkNames.ChunkView}<{qualified}>"))
        {
            foreach (var field in fields)
                writer.Line($"private readonly {ChunkNames.ComponentChunk} {field};");

            // A reference rather than a span: this is copied per entity, and the length is not
            // needed because the loop never walks past the chunk it bound.
            writer.Line($"private readonly ref readonly {ArchetypeNames.RawEntity} _entities;");
            writer.Line($"private readonly {ArchetypeNames.EntityHandle} _prototype;");
            writer.Line("private readonly int _index;");
            writer.Line();

            EmitConstructor(writer, view, fields);
            EmitBinding(writer, model, qualified, slots);
            if (host)
                EmitOf(writer, model, qualified, slots);

            EmitAccessors(writer, model, slots, chunkWrites);
        }

        if (host)
            EmitAsView(writer, model, qualified, slots, compilation);
    }

    /// <summary>
    /// What actually puts this shape on the chunk path. A foreach over EntityQuery&lt;X&gt; finds no
    /// GetEnumerator on the type itself, so it binds an extension, and this one beats the SDK's
    /// general one because a non-generic candidate is preferred over a generic one. The view type
    /// never appears in anything an author writes.
    /// </summary>
    public static void EmitQueryBinding(SourceWriter writer, DeclarationModel model, ImmutableArray<SdkRuntime.QueryTarget> queries)
    {
        var qualified = ArchetypeNames.QualifiedViewOf(model.Symbol);
        var bound = queries.Where(target => target.Supports(1)).ToList();

        // A shared project is for no side, so there is no query to bind.
        if (bound.Count == 0)
            return;

        writer.Line("/// <exclude />");
        writer.Line("[global::System.ComponentModel.EditorBrowsable(global::System.ComponentModel.EditorBrowsableState.Never)]");

        using (writer.Braces($"{model.Access} static class {ArchetypeNames.ChunkQueryOf(model.Symbol)}"))
        {
            // One per half the side is for, whether or not the project references it. A project testing both sees
            // two, and the parameter types differ so they never collide.
            foreach (var query in bound)
            {
                writer.Line($"public static {ChunkNames.ChunkQuery}<{qualified}>.Enumerator GetEnumerator(");
                writer.Line($"    this {query.Qualified}<{model.QualifiedName}> query)");
                writer.Line($"    => query.Chunks<{qualified}>();");
                writer.Line();
            }
        }
    }

    private static void EmitConstructor(SourceWriter writer, string view, IReadOnlyList<string> fields)
    {
        var parameters = fields.Select(field => $"{ChunkNames.ComponentChunk} {Parameter(field)}").ToList();

        parameters.Add($"ref readonly {ArchetypeNames.RawEntity} entities");
        parameters.Add($"{ArchetypeNames.EntityHandle} prototype");
        parameters.Add("int index");

        using (writer.Braces($"private {view}({string.Join(", ", parameters)})"))
        {
            foreach (var field in fields)
                writer.Line($"{field} = {Parameter(field)};");

            writer.Line("_entities = ref entities;");
            writer.Line("_prototype = prototype;");
            writer.Line("_index = index;");
        }
    }

    private static void EmitBinding(SourceWriter writer, DeclarationModel model, string qualified, IReadOnlyList<Slot> slots)
    {
        var arguments = Held(slots)
            .Select(slot => $"new {ChunkNames.ComponentChunk}(slots[{slot.Index}])")
            .Concat(["in global::System.Runtime.InteropServices.MemoryMarshal.GetReference(entities)", "prototype", "0"]);

        writer.Line();
        writer.Line($"public static int SlotCount => {slots.Count};");
        writer.Line();
        writer.Line($"public static {ArchetypeNames.ComponentSet} Components => {model.QualifiedAccessors}.Components;");
        writer.Line();
        writer.Line($"public static {qualified} Bind(");
        writer.Line($"    global::System.ReadOnlySpan<{ChunkNames.ChunkSlot}> slots,");
        writer.Line($"    global::System.ReadOnlySpan<{ArchetypeNames.RawEntity}> entities,");
        writer.Line($"    {ArchetypeNames.EntityHandle} prototype)");
        writer.Line($"    => new({string.Join(", ", arguments)});");
        writer.Line();

        var moved = Held(slots).Select(slot => slot.Field).Concat(["in _entities", "_prototype", "index"]);

        writer.Line("[global::System.Runtime.CompilerServices.MethodImpl(global::System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]");
        writer.Line($"public {qualified} At(int index) => new({string.Join(", ", moved)});");
        writer.Line();
        writer.Line("/// <summary>");
        writer.Line("/// The way out to anything a chunk view cannot do, such as a structural change after the loop.");
        writer.Line("/// </summary>");
        writer.Line($"public {ArchetypeNames.EntityHandle} Handle");
        writer.Line($"    => _prototype.For(global::System.Runtime.CompilerServices.Unsafe.Add(ref global::System.Runtime.CompilerServices.Unsafe.AsRef(in _entities), _index));");
        writer.Line();
        writer.Line("/// <summary>");
        writer.Line("/// This entity as the shape, which is what a view cannot be: one outlives the loop, the other does not.");
        writer.Line("/// </summary>");
        writer.Line("/// <remarks>");
        writer.Line("/// For collecting entities to act on afterwards. The shape reads through a handle rather than the");
        writer.Line("/// chunk, so it costs a lookup per value; inside the loop the view is the cheaper way to read.");
        writer.Line("/// </remarks>");
        writer.Line($"public {model.QualifiedName} Keep() => new(Handle);");
    }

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
        SourceWriter writer,
        DeclarationModel model,
        string qualified,
        IReadOnlyList<Slot> slots)
    {
        if (OwnComponent(slots) is not { } slot)
            return;

        var component = ComponentOf(model, slot);

        writer.Line();
        writer.Line("/// <summary>");
        writer.Line("/// Over the component where it lies, for a caller that already holds it. Valid only as long as it is.");
        writer.Line("/// </summary>");
        writer.Line("/// <remarks>");
        writer.Line("/// <paramref name=\"world\"/> is any handle of the world the entity lives in: the view uses only the entity API it carries.");
        writer.Line("/// The component and the entity must be the same entity's, and the view must not live across a structural change to it.");
        writer.Line("/// </remarks>");
        writer.Line("/// <exclude />");
        writer.Line(ArchetypeNames.Hidden);
        writer.Line($"internal static {qualified} Of(ref {component} component, in {ArchetypeNames.RawEntity} entity, {ArchetypeNames.EntityHandle} world)");
        writer.Line($"    => new({ChunkNames.ComponentChunk}.Of(ref component), in entity, world, 0);");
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
        SourceWriter writer,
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

        writer.Line();
        writer.Line("/// <exclude />");
        writer.Line(ArchetypeNames.Hidden);

        using (writer.Braces($"internal static class {ArchetypeNames.ViewOf(model.Symbol)}Of"))
        {
            writer.Line("/// <exclude />");
            writer.Line(ArchetypeNames.Hidden);
            writer.Line($"public static {qualified} {method}(this ref {component} component, in {ArchetypeNames.Entity} entity, {ArchetypeNames.EntityHandle} world)");
            writer.Line($"    => {qualified}.Of(ref component, in entity.RawEntity, world);");
        }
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

    private static void EmitAccessors(SourceWriter writer, DeclarationModel model, IReadOnlyList<Slot> slots, bool writes)
    {
        var own = slots.FirstOrDefault(slot => slot is { Include: null, IsMarker: false });

        if (own is not null)
            foreach (var accessor in model.Accessors)
                Property(writer, accessor, model.QualifiedAccessors, own.Field, model.IndexedBy is not null, writes,
                    inheritsFrom: ArchetypeNames.DocSource(model.Symbol, accessor.Name));

        foreach (var (include, accessor) in model.FlattenedAccessors())
        {
            var slot = slots.FirstOrDefault(candidate =>
                !candidate.IsMarker && candidate.Include?.TypeName == include.TypeName);

            if (slot is not null)
                Property(writer, accessor, include.Accessors, slot.Field,
                    DeclarationModel.For(include.Type).IndexedBy is not null, writes, include.Named(accessor.Name), include.IsHidden,
                    ArchetypeNames.DocSource(include.Type, accessor.Name));
        }

        if (own is not null)
            foreach (var forward in model.Forwards)
                AccessorEmitter.ForwardedFromChunk(writer, forward, model.QualifiedAccessors, own.Field);

        foreach (var computed in model.Computed)
            AccessorEmitter.ForwardedFromChunk(writer, computed, model.QualifiedAccessors, field: "",
                docSource: ArchetypeNames.DocSource(model.Symbol, computed.Name));

        foreach (var (include, forward) in model.FlattenedForwards())
        {
            var slot = slots.FirstOrDefault(candidate =>
                !candidate.IsMarker && candidate.Include?.TypeName == include.TypeName);

            if (slot is not null)
                AccessorEmitter.ForwardedFromChunk(
                    writer, forward, include.Accessors, slot.Field, include.Named(forward), include.IsHidden,
                    forward.IsComputed ? ArchetypeNames.DocSource(include.Type, forward.Name) : null);
        }
    }

    private static void Property(
        SourceWriter writer,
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

        writer.Line();

        if (inheritsFrom is not null)
            writer.Line($"/// <inheritdoc cref=\"{inheritsFrom}\"/>");

        if (hidden)
            writer.Line(ArchetypeNames.Hidden);

        if (!accessor.HasSetter || indexed || !writes)
        {
            writer.Line($"public {accessor.Type} {called} => {accessors}.Get{accessor.Name}({field}, _index);");
            return;
        }

        using (writer.Braces($"public {accessor.Type} {called}"))
        {
            writer.Line($"get => {accessors}.Get{accessor.Name}({field}, _index);");
            writer.Line($"set => {accessors}.Set{accessor.Name}({field}, _index, Handle, value);");
        }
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
