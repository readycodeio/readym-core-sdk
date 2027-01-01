namespace ReadyM.Api.Generators.Tests;

/// <summary>
/// A world of a few entities, as source that is compiled into a mod under test, under <see cref="GeneratedMod.SdkInternals"/>: it implements
/// what is internal to the SDK.
/// </summary>
internal static class FakeWorld
{
    public const string Source = """
        using System;
        using System.Collections.Generic;
        using System.Linq;
        using Friflo.Engine.ECS;
        using Microsoft.Extensions.Logging;
        using ReadyM.Api.Idents;
        using ReadyM.Api.Mapping.Data;
        using ReadyM.Api.Multiplayer.ECS.Components;
        using ReadyM.Api.Multiplayer.ECS.Values;
        using ReadyM.Api.Multiplayer.Interop;
        using ReadyM.SDK.Archetypes;
        using ReadyM.SDK.Entities;
        using IComponent = Friflo.Engine.ECS.IComponent;

        namespace Mod;

        internal sealed class World : IEntityApi
        {
            private readonly Dictionary<(RawEntity, Type), Array> _components = new();
            private readonly List<Type> _ids = new();

            /// <summary>A networked entity with these components, as the shape.</summary>
            public T Entity<T>(int id, params object[] components) where T : struct, IArchetypeQueryable
            {
                var entity = RawEntities.From(id, 1);

                foreach (var component in components.Append(new MetadataComponent(new NetworkId(PlayerId.Server, (uint)id), default, default)))
                {
                    var held = Array.CreateInstance(component.GetType(), 1);
                    held.SetValue(component, 0);
                    _components[(entity, component.GetType())] = held;
                }

                return new T { Handle = new EntityHandle(entity, this) };
            }

            public int ComponentIdOf(Type type)
            {
                if (!_ids.Contains(type))
                    _ids.Add(type);

                return _ids.IndexOf(type);
            }

            public ComponentRef Locate(RawEntity entity, int componentId)
                => _components.TryGetValue((entity, _ids[componentId]), out var held) ? new ComponentRef(held, 0) : default;

            public bool TryFindByIndex<TComponent, TKey>(TKey key, out RawEntity entity) where TComponent : struct, IIndexedComponent<TKey>
            {
                foreach (var ((candidate, type), held) in _components)
                {
                    if (type != typeof(TComponent) || !((TComponent)held.GetValue(0)!).GetIndexedValue()!.Equals(key))
                        continue;

                    entity = candidate;
                    return true;
                }

                entity = default;
                return false;
            }

            public bool IsAlive(RawEntity entity) => _components.ContainsKey((entity, typeof(MetadataComponent)));
            public bool HasComponents(RawEntity entity, ComponentSet components) => IsAlive(entity);

            public void ReplaceIndexed<TComponent, TKey>(RawEntity entity, TComponent component) where TComponent : struct, IIndexedComponent<TKey> => throw new NotSupportedException();
            public EntityBuffer CollectInScope(RawEntity scope, ComponentSet components) => throw new NotSupportedException();
            public bool TryGetScope(RawEntity entity, out RawEntity scope) => throw new NotSupportedException();
            public bool Mirrors<TComponent, TValue>(RawEntity entity, in TComponent component, Field<TComponent, TValue> field) where TComponent : struct, IComponent => throw new NotSupportedException();
            public bool Write<TComponent, TValue>(RawEntity entity, ref TComponent component, Field<TComponent, TValue> field, TValue value, WriteKind kind) where TComponent : struct, IComponent => throw new NotSupportedException();
            public RawEntity Create(Type shape, ComponentSet components, RawEntity? scope = null, PlayerId? owner = null) => throw new NotSupportedException();
            public bool Delete(RawEntity entity) => throw new NotSupportedException();
            public void EnterQuery() => throw new NotSupportedException();
            public void LeaveQuery() => throw new NotSupportedException();
        }

        /// <summary>Keeps what is logged.</summary>
        internal sealed class Said(List<string> said) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
            public bool IsEnabled(LogLevel level) => true;
            public void Log<TState>(LogLevel level, EventId id, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
                => said.Add($"{level}: {formatter(state, exception)}");
        }
        """;
}
