using System;
using System.Collections.Generic;
using Friflo.Engine.ECS;

namespace ReadyM.Api.ECS.Registry;

/// <summary>
/// A registry that hands out ids. Every component arrives before it seals, so the ids are handed out then, sorted by
/// the comparison it is given: never the order Register ran in. A typed component and a mod component under one full
/// name are two components with two ids, kept apart as the base keeps their registrations apart.
/// </summary>
internal abstract class IdComponentRegistryBase<TRegistry, TComponent, TContext>
    : ComponentRegistryBase<TRegistry, TComponent, TContext>
    where TRegistry : IComponentRegistryBase<TRegistry, TComponent>
{
    /// <summary>
    /// What one registration passed to the innermost RegisterImpl, which is what the id order compares. A typed
    /// component's default value is left out: no order has a reason to read it.
    /// </summary>
    public readonly record struct RegisteredComponent(
        Type? Type, TContext Context, ModComponentInfo ModComponentInfo, string TypeFullName);

    private readonly List<RegisteredComponent> _registered = [];

    // Typed and mod components apart, by full name
    private readonly Dictionary<string, byte> _ids = new();
    private readonly Dictionary<string, byte> _modIds = new();

    protected IdComponentRegistryBase(
        IEnumerable<IComponentRegistrationBase<TRegistry, TComponent>> registrations,
        Comparison<RegisteredComponent> idOrder)
        : base(registrations)
    {
        // The base constructor ran every registration and sealed
        _registered.Sort(idOrder);

        for (var id = 0; id < _registered.Count; id++)
        {
            (_registered[id].Type is null ? _modIds : _ids).Add(_registered[id].TypeFullName, (byte)id);
            OnIdAssigned((byte)id, _registered[id]);
        }
    }

    /// <summary>
    /// Full name order, ordinal, a typed component before a mod component of the same name: the default, so the ids do
    /// not depend on one machine's registration order.
    /// </summary>
    protected IdComponentRegistryBase(IEnumerable<IComponentRegistrationBase<TRegistry, TComponent>> registrations)
        : this(registrations, (left, right) => string.CompareOrdinal(left.TypeFullName, right.TypeFullName) is var byName and not 0
            ? byName
            : (left.Type is null).CompareTo(right.Type is null))
    {
    }

    /// <summary>Every registered component, in id order: a component's id is its index.</summary>
    protected IReadOnlyList<RegisteredComponent> RegisteredComponents
    {
        get
        {
            ThrowIfNotSealed("its ids");
            return _registered;
        }
    }

    /// <summary>
    /// Runs for every component once ids are handed out, in id order. Called from this constructor, so an override
    /// reads only fields set by initializers.
    /// </summary>
    protected virtual void OnIdAssigned(byte id, RegisteredComponent component)
    {
    }

    /// <summary>The typed component's id.</summary>
    protected byte GetId(Type type)
        => TryGetId(type, out var id) ? id : throw NotRegistered(type.FullName!);

    /// <summary>By full name: the mod component's id, else the typed component's.</summary>
    protected byte GetId(string typeFullName)
        => TryGetId(typeFullName, out var id) ? id : throw NotRegistered(typeFullName);

    /// <summary>The typed component's id; false only when no typed component has that type.</summary>
    protected bool TryGetId(Type type, out byte id)
    {
        ThrowIfNotSealed(type.FullName!);
        return _ids.TryGetValue(type.FullName!, out id);
    }

    /// <summary>By full name, the mod component first; false only when no component has that name.</summary>
    protected bool TryGetId(string typeFullName, out byte id)
    {
        ThrowIfNotSealed(typeFullName);
        return _modIds.TryGetValue(typeFullName, out id) || _ids.TryGetValue(typeFullName, out id);
    }

    private KeyNotFoundException NotRegistered(string typeFullName)
        => new($"No component named '{typeFullName}' is registered on {GetType().Name}.");

    protected override TRegistry RegisterComponentImpl<T>(TContext context, T defaultValue = default)
    {
        ThrowIfFull(typeof(T).FullName!);
        var registry = base.RegisterComponentImpl(context, defaultValue);
        _registered.Add(new RegisteredComponent(typeof(T), context, default, typeof(T).FullName!));
        return registry;
    }

    protected override TRegistry RegisterModComponentImpl(TContext context, ModComponentInfo info, string typeFullName)
    {
        ThrowIfFull(typeFullName);
        var registry = base.RegisterModComponentImpl(context, info, typeFullName);
        _registered.Add(new RegisteredComponent(null, context, info, typeFullName));
        return registry;
    }

    /// <summary>Refuses a component past the most this registry holds, naming the registry and its count.</summary>
    private void ThrowIfFull(string typeFullName)
    {
        if (_registered.Count == byte.MaxValue)
        {
            throw new InvalidOperationException(
                $"{GetType().Name} cannot register {typeFullName}: it already holds {_registered.Count} components, "
                + $"the most it can hold is {byte.MaxValue}.");
        }
    }
}

/// <summary>An id registry whose components are registered with no context; ValueTuple stands for none.</summary>
internal abstract class IdComponentRegistryBase<TRegistry, TComponent> : IdComponentRegistryBase<TRegistry, TComponent, ValueTuple>
    where TRegistry : IComponentRegistryBase<TRegistry, TComponent>
{
    protected IdComponentRegistryBase(
        IEnumerable<IComponentRegistrationBase<TRegistry, TComponent>> registrations,
        Comparison<RegisteredComponent> idOrder)
        : base(registrations, idOrder)
    {
    }

    protected IdComponentRegistryBase(IEnumerable<IComponentRegistrationBase<TRegistry, TComponent>> registrations)
        : base(registrations)
    {
    }

    protected TRegistry RegisterComponentImpl<T>(T defaultValue = default)
        where T : struct, TComponent
        => RegisterComponentImpl(default(ValueTuple), defaultValue);

    protected TRegistry RegisterComponentImpl(Type componentType, TComponent? defaultValue = default)
        => RegisterComponentImpl(componentType, default(ValueTuple), defaultValue);

    protected TRegistry RegisterModComponentImpl(ModComponentInfo info, string typeFullName)
        => RegisterModComponentImpl(default(ValueTuple), info, typeFullName);
}
