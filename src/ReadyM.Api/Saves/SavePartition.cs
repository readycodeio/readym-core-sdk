using ReadyM.Api.Idents;

namespace ReadyM.Api.Saves;

/// <summary>
/// Identifies one partition of the save, which is one file: Global, one dimension, one area, one cell, or one player. Which
/// partition an entity belongs to is decided by <see cref="ISavePartitionResolver"/> only.
/// </summary>
/// <param name="DimensionName">
/// The saved dimension's name, for a dimension, an area or a cell; null for the main dimension, Global and a player.
/// </param>
internal readonly record struct SavePartition(
    SaveLayer Layer, PlayerId Player, AreaId Area, CellId Cell, string? DimensionName = null)
{
    public static SavePartition Global => new(SaveLayer.Global, default, default, default);

    /// <summary>A dimension's own partition: its scope and the entities directly in it.</summary>
    public static SavePartition ForDimension(string? dimensionName = null)
        => new(SaveLayer.Dimension, default, default, default, dimensionName);

    public static SavePartition ForArea(AreaId area, string? dimensionName = null)
        => new(SaveLayer.Area, default, area, default, dimensionName);

    /// <summary>A cell's partition: its area and cell under the dimension's name; the id's dimension is not read.</summary>
    public static SavePartition ForCell(FullCellId cell, string? dimensionName = null)
        => ForCell(cell.AreaId, cell.CellId, dimensionName);

    public static SavePartition ForCell(AreaId area, CellId cell, string? dimensionName = null)
        => new(SaveLayer.Cell, default, area, cell, dimensionName);

    public static SavePartition ForPlayer(PlayerId player) => new(SaveLayer.Player, player, default, default);

    public bool IsPlayer => Layer == SaveLayer.Player;
}
