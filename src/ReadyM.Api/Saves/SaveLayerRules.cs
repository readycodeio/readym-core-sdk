namespace ReadyM.Api.Saves;

/// <summary>
/// Which partitions a saved entity reference may point into: only a layer that lives at least as long as the source.
/// </summary>
internal static class SaveLayerRules
{
    public static bool MayReference(SavePartition from, SavePartition to)
        => from == to
           || to.Layer == SaveLayer.Global
           || (from.Layer == SaveLayer.Cell && to == SavePartition.ForArea(from.Area, from.DimensionName))
           || (from.Layer is SaveLayer.Area or SaveLayer.Cell && to == SavePartition.ForDimension(from.DimensionName));
}
