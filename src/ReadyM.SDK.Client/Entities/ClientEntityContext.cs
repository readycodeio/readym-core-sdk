using Friflo.Engine.ECS;
using ReadyM.SDK.Entities;
#if NET
using ReadyM.SDK.Archetypes;
using ReadyM.SDK.Chunks;
using ReadyM.SDK.Client.Chunks;
#endif

namespace ReadyM.SDK.Client.Entities;

/// <summary>
/// What a query needs from the client half: the store, the api handles resolve through, and, where
/// the runtime allows one, the source that finds chunks.
/// </summary>
/// <remarks>
/// One object rather than three fields on every query, because a query is a struct handed around by
/// value and the chunk source only exists on some targets.
/// </remarks>
internal sealed class ClientEntityContext(EntityStore store, IEntityApi api)
{
    internal EntityStore Store { get; } = store;

    internal IEntityApi Api { get; } = api;

#if NET
    internal IChunkSource ChunkSource { get; } = new ClientChunkSource(store, api);

    internal static ScopedViewEnumerator<TView> ScopedViews<TView>(ClientEntityContext? context, Scope scope)
        where TView : IArchetypeChunkView<TView>, allows ref struct
        => context is null || scope.Handle.RawEntity.Id == 0
            ? default
            : new(context.Api, context.Api.CollectInScope(scope.Handle.RawEntity, TView.Components));
#endif
}