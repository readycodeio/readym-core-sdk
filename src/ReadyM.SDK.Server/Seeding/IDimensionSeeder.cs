using ReadyM.SDK.Archetypes.Core;

namespace ReadyM.SDK.Server.Seeding;

/// <summary>
/// Fills a new dimension that seeds (<c>DimensionOptions.Seed</c>), the main one included. Declare it on a
/// <c>[Service]</c>. The server calls it once, when the dimension is created.
/// </summary>
/// <remarks>
/// Game thread, inside the dimension's creation, after the World's. Seeders run in the order they are registered.
/// </remarks>
public interface IDimensionSeeder
{
    void Seed(Dimension dimension);
}
