using System.Collections.Generic;

namespace ReadyM.Api.Generators.Archetypes;

/// <summary>
/// Emits the accessor class that stands between a declaration and anyone who includes it.
/// </summary>
/// <remarks>
/// The component behind a mixin is private to the assembly that declared it, so an archetype in
/// another assembly cannot name it. It calls these methods instead, which is also what lets the
/// declaring assembly move a value to a different component without breaking a compiled consumer:
/// only these signatures are promised, not the storage behind them.
/// </remarks>
internal static class AccessorEmitter
{
    public static string ClassNameOf(string declaration) => declaration + "Accessors";

    /// <summary>The class inside the accessor class that reaches the shape's computed properties.</summary>
    public const string ComputedClassName = "Computed";

    public static void Emit(
        SourceWriter writer,
        DeclarationModel model,
        string componentSet,
        bool views,
        bool chunkWrites = true)
    {
        writer.Line("/// <exclude />");
        writer.Line("[global::System.ComponentModel.EditorBrowsable(global::System.ComponentModel.EditorBrowsableState.Never)]");

        using (writer.Braces($"{model.Access} static class {ClassNameOf(model.Name)}"))
        {
            writer.Line($"public static {ArchetypeNames.ComponentSet} Components {{ get; }} = {componentSet};");

            EmitComputed(writer, model);

            if (!model.HasOwnComponent)
                return;

            var component = model.QualifiedComponent;

            writer.Line();
            writer.Line($"public static bool Has(in {ArchetypeNames.EntityHandle} handle) => handle.HasComponent<{component}>();");

            foreach (var accessor in model.Accessors)
                Members(writer, accessor, component, model.IndexedBy, model.IsReplicated, model.Name);

            foreach (var forward in model.Forwards)
                Forward(writer, forward, component);

            if (!views)
                return;

            foreach (var accessor in model.Accessors)
                ChunkMembers(writer, accessor, component, model.IndexedBy is not null, model.IsReplicated, chunkWrites);

            foreach (var forward in model.Forwards)
                if (chunkWrites || forward.Changes is null)
                    ChunkForward(writer, forward, component);
        }
    }

    /// <summary>
    /// The shape's computed properties, called on an instance of it, for whatever includes or extends the shape. A
    /// shape compiled into another assembly is read back from here, so its computed properties keep reaching the
    /// shapes that include it.
    /// </summary>
    private static void EmitComputed(SourceWriter writer, DeclarationModel model)
    {
        if (model.Computed.Count == 0)
            return;

        writer.Line();

        using (writer.Braces($"public static class {ComputedClassName}"))
        {
            foreach (var computed in model.Computed)
            {
                writer.Line($"public static {computed.ReturnType} {computed.Name}({ArchetypeNames.EntityHandle} handle)");
                writer.Line($"    => new {model.QualifiedName}(handle).{computed.Name};");

                if (!computed.HasSetter)
                    continue;

                writer.Line();

                using (writer.Braces($"public static void Set{computed.Name}({ArchetypeNames.EntityHandle} handle, {computed.ReturnType} value)"))
                {
                    writer.Line($"var shape = new {model.QualifiedName}(handle);");
                    writer.Line($"shape.{computed.Name} = value;");
                }
            }
        }
    }

    /// <summary>
    /// The same values reached off a chunk instead of an entity. Only the declaring assembly can
    /// name the component, which is why the reinterpret happens here rather than in the view.
    /// </summary>
    private static void ChunkMembers(
        SourceWriter writer,
        AccessorModel accessor,
        string component,
        bool indexed,
        bool replicated,
        bool chunkWrites)
    {
        var access = $"chunk.As<{component}>(index).{accessor.Field}";
        var read = accessor.Read(access);
        var write = replicated
            ? Write($"chunk.As<{component}>(index)", accessor)
            : $"{access} = value";

        writer.Line();

        writer.Line($"public static {accessor.Type} Get{accessor.Name}(in {ChunkNames.ComponentChunk} chunk, int index)");
        writer.Line($"    => {read};");

        // A chunk write moves no index, so an indexed value is read-only here and written by handle.
        if (!accessor.HasSetter || indexed || !chunkWrites)
            return;

        // A replicated value is written through the row's handle into the chunk, the same write a handle's setter
        // makes: on the server that stamps the field with the server's time, which only a write knowing the entity can
        writer.Line();
        writer.Line($"public static void Set{accessor.Name}(in {ChunkNames.ComponentChunk} chunk, int index, in {ArchetypeNames.EntityHandle} handle, {accessor.Type} value)");
        writer.Line(Marked(accessor, replicated)
            ? $"    => handle.Write(ref chunk.As<{component}>(index), {Entry(accessor, component)}, value, {ArchetypeNames.WriteKind}.Mirror);"
            : $"    => {write};");
    }

    /// <summary>A member of the component itself, reached through a handle.</summary>
    private static void Forward(SourceWriter writer, ForwardModel forward, string component)
    {
        var target = "handle.GetComponent<" + component + ">()." + forward.Name;

        writer.Line();

        if (forward.IsProperty)
        {
            writer.Line($"public static {forward.ReturnType} {forward.Name}(scoped in {ArchetypeNames.EntityHandle} handle) => {target};");
            return;
        }

        var signature = $"public static {forward.ReturnType} {forward.Name}("
                        + $"{forward.ParametersAfter($"scoped in {ArchetypeNames.EntityHandle} handle")})";

        // Changing a collection is the game reporting it, the same as assigning a value is, so it
        // asks the same question first and does nothing when the answer is no.
        if (forward.Changes is null)
        {
            writer.Line(signature);
            writer.Line($"    => {target}({forward.Arguments});");
            return;
        }

        using (writer.Braces(signature))
        {
            writer.Line($"if (!handle.Mirrors({component}.Fields.{forward.Changes}))");
            writer.Line($"    return{(forward.Returns ? " default" : string.Empty)};");
            writer.Line();
            writer.Line($"{(forward.Returns ? "return " : string.Empty)}{target}({forward.Arguments});");
        }
    }

    /// <summary>The same member, reached off a chunk.</summary>
    private static void ChunkForward(SourceWriter writer, ForwardModel forward, string component)
    {
        var target = "chunk.As<" + component + ">(row)." + forward.Name;

        writer.Line();

        if (forward.IsProperty)
        {
            writer.Line($"public static {forward.ReturnType} {forward.Name}({ChunkNames.ComponentChunk} chunk, int row) => {target};");
            return;
        }

        writer.Line($"public static {forward.ReturnType} {forward.Name}({forward.ParametersAfter($"{ChunkNames.ComponentChunk} chunk, int row")})");
        writer.Line($"    => {target}({forward.Arguments});");
    }

    private static void Members(
        SourceWriter writer,
        AccessorModel accessor,
        string component,
        string? indexedBy,
        bool replicated,
        string declaring)
    {
        var access = $"handle.GetComponent<{component}>().{accessor.Field}";
        var read = accessor.Read(access);

        // A replicated component writes through what the replicated emitter put over the field,
        // which is what sets the dirty bit. Writing the field would change the value and tell
        // nobody. Reads stay on the field: there is nothing to mark.
        var target = $"handle.GetComponent<{component}>()";
        var write = replicated ? Write(target, accessor) : $"{access} = value";

        writer.Line();
        writer.Line($"public static {accessor.Type} Get{accessor.Name}(in {ArchetypeNames.EntityHandle} handle) => {read};");

        if (accessor.HasSetter)
        {
            // A write through a shape reports what the game did, so the game keeps authority over
            // the value. Saying it should take a value instead goes through its token, which only
            // a client can reach. Anything unreplicated has neither a mask nor a policy.
            var marked = Marked(accessor, replicated);

            writer.Line();
            writer.Line($"public static void Set{accessor.Name}(in {ArchetypeNames.EntityHandle} handle, {accessor.Type} value)");

            if (indexedBy is null)
            {
                writer.Line(marked
                    ? $"    => handle.Write({Entry(accessor, component)}, value, {ArchetypeNames.WriteKind}.Mirror);"
                    : $"    => {write};");
            }
            else
            {
                using (writer.Braces(string.Empty))
                {
                    writer.Line($"var updated = handle.GetComponent<{component}>();");
                    writer.Line();

                    if (marked)
                    {
                        writer.Line($"if (!handle.Write(ref updated, {Entry(accessor, component)}, value, "
                                    + $"{ArchetypeNames.WriteKind}.Mirror))");
                        writer.Line("    return;");
                    }
                    else
                    {
                        writer.Line($"{(replicated ? Write("updated", accessor) : $"updated.{accessor.Field} = value")};");
                    }

                    writer.Line();
                    writer.Line($"handle.ReplaceIndexed<{component}, {indexedBy}>(updated);");
                }
            }
        }

        if (accessor.IsPredictable)
        {
            // Its own call rather than a second meaning for the setter. Whether a write is a guess is a
            // question about where control came from, which neither the compiler nor an analyzer can answer:
            // a helper called from inside the callback looks the same as one called from anywhere else.
            // Hidden like the rest of the class, so it is no part of what an author sees: the shape's client
            // members call it, from whatever assembly the shape was compiled into.
            writer.Line();
            writer.Line($"public static void Predict{accessor.Name}("
                        + $"in {ArchetypeNames.EntityHandle} handle, {accessor.Type} value)");
            writer.Line($"    => handle.Predict({Entry(accessor, component)}, value, \"{declaring}.{accessor.Name}\");");
        }

        writer.Line();

        var signature = $"public static bool TryGet{accessor.Name}(in {ArchetypeNames.EntityHandle} handle, out {accessor.Type} value)";

        using (writer.Braces(signature))
        {
            using (writer.Braces($"if (handle.TryGetComponent<{component}>(out var component))"))
            {
                writer.Line($"value = {accessor.Read($"component.{accessor.Field}")};");
                writer.Line("return true;");
            }

            writer.Line();
            writer.Line("value = default!;");
            writer.Line("return false;");
        }
    }

    /// <summary>Calls that a consumer in any assembly can make.</summary>
    public static string Get(IncludeModel include, AccessorModel accessor)
        => $"{include.Accessors}.Get{accessor.Name}(_handle)";

    public static string Set(IncludeModel include, AccessorModel accessor, string value)
        => $"{include.Accessors}.Set{accessor.Name}(_handle, {value})";

    /// <summary>A forwarded member on the shape, passing the handle it holds.</summary>
    /// <param name="name">
    /// What the member is called here, which an include puts its prefix in front of. The accessor
    /// class it is reached through keeps the name the declaring shape gave it.
    /// </param>
    public static void Forwarded(
        SourceWriter writer,
        ForwardModel forward,
        string accessors,
        string? name = null,
        bool hidden = false,
        string? docSource = null)
    {
        var called = name ?? forward.Name;

        writer.Line();

        if (hidden)
            writer.Line(ArchetypeNames.Hidden);

        if (forward.IsComputed)
        {
            ComputedProperty(writer, forward, accessors, called, "_handle", docSource);
            return;
        }

        if (forward.IsProperty)
        {
            writer.Line($"public {forward.ReturnType} {called} => {accessors}.{forward.Name}(_handle);");
            return;
        }

        Marker(writer, forward);
        writer.Line($"public {forward.Declaration(called)}");
        writer.Line($"    => {accessors}.{forward.Name}(_handle{Separator(forward)}{forward.Arguments});");
    }

    /// <summary>A computed property of an included shape, reached through that shape's accessor class.</summary>
    internal static void ComputedProperty(
        SourceWriter writer,
        ForwardModel forward,
        string accessors,
        string called,
        string handle,
        string? docSource)
    {
        if (docSource is not null)
            writer.Line($"/// <inheritdoc cref=\"{docSource}\"/>");

        var get = $"{accessors}.{ComputedClassName}.{forward.Name}({handle})";

        if (!forward.HasSetter)
        {
            writer.Line($"public {forward.ReturnType} {called} => {get};");
            return;
        }

        using (writer.Braces($"public {forward.ReturnType} {called}"))
        {
            writer.Line($"get => {get};");
            writer.Line($"set => {accessors}.{ComputedClassName}.Set{forward.Name}({handle}, value);");
        }
    }

    /// <summary>
    /// What tells a call that changes a collection from one that reads it, which is what the
    /// analyzer reads and what nothing else can tell from a method name.
    /// </summary>
    internal static void Marker(SourceWriter writer, ForwardModel forward)
    {
        if (forward.Collection is { } collection)
            writer.Line($"[{ArchetypeNames.Changes}(\"{collection}\")]");
    }

    /// <summary>The same, on a chunk view, which passes the chunk and the row it sits on.</summary>
    public static void ForwardedFromChunk(
        SourceWriter writer,
        ForwardModel forward,
        string accessors,
        string field,
        string? name = null,
        bool hidden = false,
        string? docSource = null)
    {
        var called = name ?? forward.Name;

        writer.Line();

        if (hidden)
            writer.Line(ArchetypeNames.Hidden);

        // Not in the chunk: computed on the shape, through the entity this row is
        if (forward.IsComputed)
        {
            ComputedProperty(writer, forward, accessors, called, "Handle", docSource);
            return;
        }

        if (forward.IsProperty)
        {
            writer.Line($"public {forward.ReturnType} {called} => {accessors}.{forward.Name}({field}, _index);");
            return;
        }

        writer.Line($"public {forward.Declaration(called)}");
        writer.Line($"    => {accessors}.{forward.Name}({field}, _index{Separator(forward)}{forward.Arguments});");
    }

    /// <summary>
    /// Writing one value of a replicated component. A native collection has no property to assign:
    /// the replicated emitter gives it a setter method, which copies the contents rather than taking
    /// the collection itself.
    /// Whether the write goes through the component's masks. A native collection has its own
    /// mutators rather than one setter, so it keeps the direct path until they get the same
    /// treatment.
    /// </summary>
    internal static bool Marked(AccessorModel accessor, bool replicated)
        => replicated && !accessor.IsNativeContainer;

    private static string Entry(AccessorModel accessor, string component)
        => $"{component}.Fields.{accessor.FieldEntry}";

    private static string Write(string target, AccessorModel accessor)
        => accessor.IsNativeContainer
            ? $"{target}.Set{accessor.Name}(value)"
            : $"{target}.{accessor.Name} = value";

    private static string Separator(ForwardModel forward) => forward.Separator;

    public static IReadOnlyList<string> Sets(DeclarationModel model)
    {
        var sets = new List<string>();

        if (model.HasOwnComponent)
            sets.Add($"{ArchetypeNames.ComponentSet}.Of<{model.QualifiedComponent}>()");

        // Right after the own component, matching the order ComponentOwners walks.
        if (model.NeedsMarker)
            sets.Add($"{ArchetypeNames.ComponentSet}.Of<{model.QualifiedMarker}>()");

        foreach (var include in model.Includes)
            sets.Add($"{include.Accessors}.Components");

        return sets;
    }
}
