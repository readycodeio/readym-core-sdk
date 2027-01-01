using Microsoft.CodeAnalysis;

namespace ReadyM.Api.Generators.Archetypes;

/// <summary>
/// The chunk types the generated views are built from, written out.
/// </summary>
/// <remarks>
/// They used to be found by searching the referenced assemblies, and a missing one quietly turned the whole fast path
/// off for the project. Written out, a type that moves is a compile error in the generated code, where it is seen.
/// </remarks>
internal static class ChunkNames
{
    public const string ComponentChunk = "global::ReadyM.SDK.Chunks.ComponentChunk";

    public const string ChunkSlot = "global::ReadyM.SDK.Chunks.ChunkSlot";

    public const string ChunkView = "global::ReadyM.SDK.Chunks.IArchetypeChunkView";

    public const string ChunkQuery = "global::ReadyM.SDK.Chunks.ChunkQuery";

    public const string ScopedViewEnumerator = "global::ReadyM.SDK.Chunks.ScopedViewEnumerator";

    public const string ChunkViews = "global::ReadyM.SDK.Chunks.ChunkViews";

    /// <summary>
    /// Whether the target can carry a view at all: it holds the chunk by reference, in a field of a ref struct, and
    /// passes ref structs as type arguments. A netstandard2.0 build has neither, so it gets no view. This is the one
    /// case in which the generators leave out what a shape asks for.
    /// </summary>
    public static bool TargetCarriesViews(Compilation compilation)
        => compilation.SupportsRuntimeCapability(RuntimeCapability.ByRefFields)
           && compilation.SupportsRuntimeCapability(RuntimeCapability.ByRefLikeGenerics);
}
