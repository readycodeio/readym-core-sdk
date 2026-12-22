using System.ComponentModel;
using System.Runtime.CompilerServices;
using Friflo.Engine.ECS;
using ReadyM.SDK.Entities;

namespace ReadyM.SDK.Server.Entities;

/// <summary>
/// What the code generated for a declared shape calls for the things only the host does: an indexed field's write and
/// lookup, and the handle of an entity a handler is told of. Through the mod's own entities, as <see cref="HostString"/>.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public static unsafe class DeclaredShapeAccess
{
    private static NotSupportedException ReadOnly() =>
        new("This field is held in a component of the SDK before and has no write recipe on this server: SDK 2.0 mods read it and cannot write it yet.");

    /// <summary>
    /// Writes a field in place, by the recipe the host gave for it when the mod loaded: the value, its bits and its
    /// time, with no call to the host. <paramref name="row"/> is the row of the field's component and
    /// <paramref name="times"/> the row of that component's times, both in the server's memory.
    /// </summary>
    public static void Write<T>(ref byte row, ref byte times, nint recipe, T value) where T : unmanaged
    {
        if (recipe == 0)
            throw ReadOnly();

        global::ReadyM.Abi.RmWriteRecipe.Apply((global::ReadyM.Abi.RmWriteRecipe*)recipe, (byte*)Unsafe.AsPointer(ref row), (byte*)Unsafe.AsPointer(ref times), (byte*)&value);
    }

    /// <summary>Writes a field of an entity held by its handle: one call to the host, which applies the same recipe.</summary>
    public static void Write<T>(in EntityHandle handle, Type component, nint recipe, T value) where T : unmanaged
    {
        if (recipe == 0)
            throw ReadOnly();

        Api.Write(handle.RawEntity, component, recipe, &value);
    }

    private static AbiEntityApi Api => AbiEntityApi.Current
        ?? throw new InvalidOperationException("A declared shape is reached through the mod's IEntities, which nothing in this mod has asked for yet.");

    /// <summary>Writes an indexed field: the host moves the entity in the field's index, and refuses a value another entity holds.</summary>
    public static void WriteIndexed(in EntityHandle handle, Type component, int offset, long key) => Api.WriteIndexed(handle.RawEntity, component, offset, key);

    /// <summary>The entity whose indexed field holds the value; false when none does.</summary>
    public static bool TryFind(Type component, int offset, long key, out EntityHandle found) => Api.TryFind(component, offset, key, out found);

    /// <summary>A string as an index's key: the identifier the server keeps for the text.</summary>
    public static long Key(string? text) => string.IsNullOrEmpty(text) ? 0 : Api.Intern(text);

    /// <summary>An entity as it crosses a call: its identity.</summary>
    public static long Identity(EntityHandle handle)
    {
        var raw = handle.RawEntity;
        return Unsafe.As<RawEntity, long>(ref raw);
    }

    /// <summary>The same for an entity held as a shape or a mixin.</summary>
    public static long Identity<T>(T shape) where T : struct, ReadyM.SDK.Archetypes.IArchetypeQueryable => Identity(shape.Handle);

    /// <summary>
    /// The entity of an identity that crossed a call. In a mod it reads and writes through the mod's entities; on the
    /// server, which implements the call, it only names the entity.
    /// </summary>
    public static EntityHandle EntityOf(long entity) => new(Unsafe.As<long, RawEntity>(ref entity), AbiEntityApi.Current);

    /// <summary>The same, as the shape or mixin the call says it is.</summary>
    public static T ShapeOf<T>(long entity) where T : struct, ReadyM.SDK.Archetypes.IArchetypeQueryable => new() { Handle = EntityOf(entity) };

    /// <summary>The handle of an entity the host named, for a handler.</summary>
    public static EntityHandle Handle(long entity) => new(Unsafe.As<long, RawEntity>(ref entity), Api);
}
