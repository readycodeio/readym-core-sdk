using Friflo.Engine.ECS;
using ReadyM.SDK.Archetypes;

namespace ReadyM.SDK.Entities;

/// <summary>Collects every entity holding a key through the entity api, for the component an indexed shape names.</summary>
internal struct EntityApiAllIndexFinder<TKey>(IEntityApi api) : IIndexFinder<TKey>
{
    /// <summary>What the shape's index holds for the key, to be returned by the caller.</summary>
    public EntityBuffer? Found;

    public bool TryFind<TComponent>(TKey key, out RawEntity entity)
        where TComponent : struct, IIndexedComponent<TKey>
    {
        Found = api.CollectByIndex<TComponent, TKey>(key);
        entity = Found.Count > 0 ? Found[0] : default;
        return Found.Count > 0;
    }
}
