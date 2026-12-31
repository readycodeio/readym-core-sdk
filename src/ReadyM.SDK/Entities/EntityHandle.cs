using System.ComponentModel;
using System.Runtime.CompilerServices;
using Friflo.Engine.ECS;
using ReadyM.Api.Mapping.Data;
using ReadyM.Api.Multiplayer.ECS.Components;
using ReadyM.SDK.Archetypes;
using ReadyM.SDK.Exceptions;
using IComponent = Friflo.Engine.ECS.IComponent;

namespace ReadyM.SDK.Entities;

/// <summary>
/// What an archetype or mixin struct holds: which entity it is, and how to reach its components.
/// Operations are delegated to <see cref="IEntityApi"/> so that the server and the client can implement them differently.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public readonly struct EntityHandle : IEquatable<EntityHandle>
{
    private readonly RawEntity _rawEntity;
    private readonly IEntityApi? _api;

    internal EntityHandle(RawEntity rawEntity, IEntityApi? api)
    {
        _rawEntity = rawEntity;
        _api = api;
    }

    internal int Id => _rawEntity.Id;

    internal RawEntity RawEntity => _rawEntity;

    internal IEntityApi? Api => _api;

    private IEntityApi Held => _api ?? throw NoEntity();

    internal static InvalidEntityException NoEntity()
        => new("There is no entity here: this is the default value of an archetype or a mixin. Check IsValid before using one that may be unset.");

    /// <summary>Names the entity in a message without putting its raw id on the public surface.</summary>
    public override string ToString()
        => $"entity {_rawEntity.Id}";

    public bool IsAlive()
        => _api is not null && _api.IsAlive(_rawEntity);

    public bool Is<T>() where T : struct, IArchetypeQueryable
        => _api is not null && _api.HasComponents(_rawEntity, default(T).Components);

    /// <summary>The same question asked with a set rather than a type, for the SDK's own bookkeeping.</summary>
    internal bool Has(ComponentSet components) => _api is not null && _api.HasComponents(_rawEntity, components);

    public T As<T>() where T : struct, IArchetypeQueryable
    {
        return Is<T>() ? new T { Handle = this } : throw new InvalidEntityException($"Cannot cast entity to type {typeof(T).Name}");
    }

    public bool TryAs<T>(out T archetype) where T : struct, IArchetypeQueryable
    {
        if (Is<T>())
        {
            archetype = new T { Handle = this };
            return true;
        }

        archetype = default;
        return false;
    }

    public bool HasComponent<T>() where T : struct, IComponent
        => Locate<T>().Found;

    public ref T GetComponent<T>() where T : struct, IComponent
    {
        var located = Locate<T>();

        if (!located.Found)
            throw Missing<T>();

        return ref located.As<T>();
    }

    public bool TryGetComponent<T>(out T component) where T : struct, IComponent
    {
        var located = Locate<T>();

        if (!located.Found)
        {
            component = default;
            return false;
        }

        component = located.As<T>();
        return true;
    }

    /// <summary>Writes a guess at a predictable value, inside a <c>.Predicting()</c> callback.</summary>
    /// <param name="field">The field the member is stored in.</param>
    /// <param name="value">The guess.</param>
    /// <param name="member">The predictable member, as an exception names it.</param>
    /// <exception cref="InvalidOperationException">The entity is not the client's: only a client predicts.</exception>
    public void Predict<TComponent, TValue>(Field<TComponent, TValue> field, TValue value, string member)
        where TComponent : struct, INetworkedComponent
    {
        if (_api is IClientEntityApi client)
            client.Predict(_rawEntity, field, value, member);
        else if (_api is null)
            throw NoEntity();
        else
            throw new InvalidOperationException($"Only a client predicts. '{member}' was predicted on the server.");
    }

    /// <summary>Writes a value of a field, as the game reporting it or as an override of it.</summary>
    /// <returns><c>false</c> when the write does not belong on this side.</returns>
    public bool Write<TComponent, TValue>(Field<TComponent, TValue> field, TValue value, WriteKind kind)
        where TComponent : struct, IComponent
        => Held.Write(_rawEntity, ref GetComponent<TComponent>(), field, value, kind);

    /// <inheritdoc cref="Write{TComponent, TValue}(Field{TComponent, TValue}, TValue, WriteKind)"/>
    /// <remarks>Into a component the caller holds, for a value written back whole to move its index.</remarks>
    public bool Write<TComponent, TValue>(
        ref TComponent component,
        Field<TComponent, TValue> field,
        TValue value,
        WriteKind kind)
        where TComponent : struct, IComponent
        => Held.Write(_rawEntity, ref component, field, value, kind);

    /// <summary>Whether the game may report this value, which is what a collection asks before changing.</summary>
    /// <returns><c>false</c> when the write does not belong on this side.</returns>
    public bool Mirrors<TComponent, TValue>(Field<TComponent, TValue> field)
        where TComponent : struct, IComponent
        => Held.Mirrors(_rawEntity, in GetComponent<TComponent>(), field);

    /// <summary>Writes the whole component, which is what moves it in the index kept on it.</summary>
    public void ReplaceIndexed<TComponent, TKey>(in TComponent component)
        where TComponent : struct, IIndexedComponent<TKey>
        => Held.ReplaceIndexed<TComponent, TKey>(_rawEntity, component);

    /// <summary>The handle behind an archetype or mixin struct.</summary>
    public static EntityHandle Of<T>(in T archetype)
        where T : struct, IArchetypeQueryable
        => archetype.Handle;

    /// <summary>The same reach into the world, pointed at another entity.</summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public EntityHandle For(RawEntity entity)
        => new(entity, _api);

    /// <summary>
    /// The raw entity behind a shape, for generated code that keeps one handle, the world, beside the raw entities it reads in it.
    /// A shape without an entity leaves the world as it is.
    /// </summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static RawEntity Store<T>(ref EntityHandle world, in T shape) where T : struct, IArchetypeQueryable
    {
        var handle = Of(shape);

        if (handle._rawEntity != default)
            world = handle;

        return handle._rawEntity;
    }

    /// <summary>The same for a shape that may be null, which is the default raw entity.</summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static RawEntity StoreOptional<T>(ref EntityHandle world, in T? shape) where T : struct, IArchetypeQueryable
        => shape is { } present ? Store(ref world, present) : default;

    /// <summary>
    /// The shape stored as this raw entity, the default one for the default raw entity. Nothing is looked up, so a shape whose
    /// entity is gone says so when it is used, as any other.
    /// </summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public T Read<T>(RawEntity entity) where T : struct, IArchetypeQueryable
        => entity == default ? default : new T { Handle = For(entity) };

    /// <summary>The same for a shape that may be null.</summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public T? ReadOptional<T>(RawEntity entity) where T : struct, IArchetypeQueryable
        => entity == default ? null : Read<T>(entity);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private ComponentRef Locate<T>() where T : struct, IComponent
    {
        var api = Held;
        return api.Locate(_rawEntity, ComponentIds<T>.For(api));
    }

    private ComponentNotFoundException Missing<T>()
        => new($"Entity {_rawEntity.Id} is gone or does not carry {typeof(T).Name}.");


    public bool Equals(EntityHandle other)
    {
        return _rawEntity.Equals(other._rawEntity) && Equals(_api, other._api);
    }

    public override bool Equals(object? obj)
    {
        return obj is EntityHandle other && Equals(other);
    }

    public override int GetHashCode()
    {
        unchecked
        {
            return (_rawEntity.GetHashCode() * 397) ^ (_api != null ? _api.GetHashCode() : 0);
        }
    }

    public static bool operator ==(EntityHandle left, EntityHandle right)
    {
        return left.Equals(right);
    }

    public static bool operator !=(EntityHandle left, EntityHandle right)
    {
        return !left.Equals(right);
    }
}