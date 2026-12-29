namespace ReadyM.SDK.Chunks;

/// <summary>Opens a chunk walk for a view selected at script compilation time.</summary>
internal interface IChunkQueryProvider
{
    ChunkQuery<TView> QueryViews<TView>() where TView : IArchetypeChunkView<TView>, allows ref struct;
}
