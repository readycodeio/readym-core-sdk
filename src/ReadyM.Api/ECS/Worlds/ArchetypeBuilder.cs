using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Reflection;
using Friflo.Engine.ECS;
using IComponent = Friflo.Engine.ECS.IComponent;

namespace ReadyM.Api.ECS.Worlds;

/// <summary>
/// Builder class for creating archetypes in the ECS (Entity Component System) framework.
/// It allows adding components, tags, and custom filters to define the structure of an archetype.
/// </summary>
/// <exclude />
[EditorBrowsable(EditorBrowsableState.Never)]
public class ArchetypeBuilder
{
    /// <summary>False for an archetype whose entities never leave the server.</summary>
    public bool IsReplicated { get; private set; } = true;

    private readonly List<Action<IArchetypeBuilderCallback>> _acceptCallbacks = [];
    private readonly List<IArchetypeBuilderCallback> _filters = [];

    /// <summary>
    /// Adds a component type to the archetype builder. The component type must be a value type and implement the <see cref="Friflo.Engine.ECS.IComponent"/> interface.
    /// </summary>
    internal ArchetypeBuilder Add(Type componentType)
    {
        if (!componentType.IsValueType)
            throw new ArgumentException($"Type {componentType} is not a value type.", nameof(componentType));
        if (!typeof(IComponent).IsAssignableFrom(componentType))
            throw new ArgumentException($"Type {componentType} does not implement IComponent.", nameof(componentType));

        var method = typeof(ArchetypeBuilder).GetMethods(BindingFlags.Public | BindingFlags.Instance)
            .Single(m => m is { Name: nameof(Add), IsGenericMethodDefinition: true } && m.GetParameters().Length == 0);
        method = method.MakeGenericMethod(componentType);

        method.Invoke(this, null);
        return this;
    }

    /// <summary>
    /// Adds a component of type T to the archetype builder. The component type must be a value type and implement the <see cref="IComponent"/> interface.
    /// </summary>
    public ArchetypeBuilder Add<T>() where T : struct, IComponent
    {
        var accept = new Action<IArchetypeBuilderCallback>(callback =>
        {
            callback.AcceptComponentType<T>(this);
        });
        _acceptCallbacks.Add(accept);

        foreach (var filter in _filters)
        {
            accept(filter);
        }

        return this;
    }

    /// <summary>
    /// Adds a component of type T with a specific instance to the archetype builder. The component type must be a value type and implement the <see cref="IComponent"/> interface.
    /// </summary>
    public ArchetypeBuilder Add<T>(T component)
        where T : struct, IComponent
    {
        var accept = new Action<IArchetypeBuilderCallback>(callback =>
        {
            callback.AcceptComponentType(this, component);
        });
        _acceptCallbacks.Add(accept);

        foreach (var filter in _filters)
        {
            accept(filter);
        }

        return this;
    }

    public ArchetypeBuilder Unreplicated()
    {
        IsReplicated = false;
        return this;
    }

    /// <summary>
    /// Adds a component to the archetype builder using a struct index and stride.
    /// This is useful for components that are not known at compile time and are defined by their memory layout.
    /// </summary>
    internal ArchetypeBuilder Add(int structIndex, int stride)
    {
        var accept = new Action<IArchetypeBuilderCallback>(callback =>
        {
            callback.AcceptStrideComponent(this, structIndex, stride);
        });
        _acceptCallbacks.Add(accept);

        foreach (var filter in _filters)
        {
            accept(filter);
        }

        return this;
    }

    /// <summary>Adds tags the caller resolved itself, for a tag known only by name.</summary>
    internal ArchetypeBuilder AddTags(Tags tags)
    {
        _acceptCallbacks.Add(callback =>
        {
            callback.AcceptTags(this, tags);
        });

        foreach (var filter in _filters)
        {
            filter.AcceptTags(this, tags);
        }

        return this;
    }

    internal ArchetypeBuilder AddTag<T>() where T : struct, ITag
    {
        _acceptCallbacks.Add(callback =>
        {
            callback.AcceptTag<T>(this);
        });
        return this;
    }

    /// <summary>Adds a tag by its type, found by reflection as <see cref="Add(Type)"/> finds a component's.</summary>
    internal ArchetypeBuilder AddTag(Type tagType)
    {
        if (!tagType.IsValueType)
            throw new ArgumentException($"Type {tagType} is not a value type.", nameof(tagType));
        if (!typeof(ITag).IsAssignableFrom(tagType))
            throw new ArgumentException($"Type {tagType} does not implement ITag.", nameof(tagType));

        var method = typeof(ArchetypeBuilder).GetMethods(BindingFlags.NonPublic | BindingFlags.Instance)
            .Single(m => m is { Name: nameof(AddTag), IsGenericMethodDefinition: true } && m.GetParameters().Length == 0);

        method.MakeGenericMethod(tagType).Invoke(this, null);
        return this;
    }

    /// <summary>Adds to the target the components it lacks and every tag of this builder.</summary>
    internal void MergeInto(ArchetypeBuilder target) => Accept(new MergeCallback(target));

    internal ArchetypeBuilder With(Action<ArchetypeBuilder> callback)
    {
        callback(this);
        return this;
    }

    internal ArchetypeBuilder RegisterFilter(IArchetypeBuilderCallback filter)
    {
        // NOTE: Order matters
        _filters.Add(filter);
        foreach (var accept in _acceptCallbacks.ToList())
        {
            accept(filter);
        }

        return this;
    }

    internal void Accept(IArchetypeBuilderCallback callback)
    {
        foreach (var accept in _acceptCallbacks)
        {
            accept(callback);
        }
    }

    /// <summary>True when the archetype already declares a component of type <typeparamref name="T"/>.</summary>
    internal bool Contains<T>() where T : struct, IComponent
    {
        var probe = new ContainsProbe<T>();
        Accept(probe);
        return probe.Found;
    }

    private sealed class ContainsProbe<TProbe> : IArchetypeBuilderCallback where TProbe : struct, IComponent
    {
        public bool Found { get; private set; }

        public void AcceptComponentType<T>(ArchetypeBuilder builder) where T : struct, IComponent
            => Found |= typeof(T) == typeof(TProbe);

        public void AcceptComponentType<T>(ArchetypeBuilder builder, T defaultValue) where T : struct, IComponent
            => Found |= typeof(T) == typeof(TProbe);

        public void AcceptStrideComponent(ArchetypeBuilder builder, int structIndex, int stride)
        {
        }

        public void AcceptTag<T>(ArchetypeBuilder builder) where T : struct, ITag
        {
        }

        public void AcceptTags(ArchetypeBuilder builder, in Tags tags)
        {
        }
    }

    // Reads what the target holds first, then adds each component it lacks and each tag.
    private sealed class MergeCallback : IArchetypeBuilderCallback
    {
        private readonly ArchetypeBuilder _target;
        private readonly HashSet<Type> _types = [];
        private readonly HashSet<int> _structIndexes = [];
        private bool _reading = true;

        public MergeCallback(ArchetypeBuilder target)
        {
            _target = target;
            target.Accept(this);
            _reading = false;
        }

        public void AcceptComponentType<T>(ArchetypeBuilder builder) where T : struct, IComponent
        {
            if (_types.Add(typeof(T)) && !_reading)
                _target.Add<T>();
        }

        public void AcceptComponentType<T>(ArchetypeBuilder builder, T defaultValue) where T : struct, IComponent
        {
            if (_types.Add(typeof(T)) && !_reading)
                _target.Add(defaultValue);
        }

        public void AcceptStrideComponent(ArchetypeBuilder builder, int structIndex, int stride)
        {
            if (_structIndexes.Add(structIndex) && !_reading)
                _target.Add(structIndex, stride);
        }

        public void AcceptTag<T>(ArchetypeBuilder builder) where T : struct, ITag
        {
            if (!_reading)
                _target.AddTag<T>();
        }

        public void AcceptTags(ArchetypeBuilder builder, in Tags tags)
        {
            if (!_reading)
                _target.AddTags(tags);
        }
    }

    internal void ForceComponentAOT<T>()
        where T : struct, IComponent
    {
        Add<T>();
        Add<T>(default);
    }

    internal void ForceTagAOT<T>()
        where T : struct, ITag
    {
        AddTag<T>();
    }
}