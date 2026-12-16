using ReadyM.Api.Idents;
using ReadyM.SDK.Archetypes;
using ReadyM.SDK.Tests.Server.Fixtures;

namespace ReadyM.SDK.Tests.Server;

/// <summary>
/// The tags a shape declares, put on its archetype so every entity of it carries them.
/// </summary>
/// <remarks>
/// A tag is how the relay's own systems ask a yes or no question of an entity: whether its owner may
/// change on entering a scope, whether its scope stays alive while empty. The game used to answer for
/// a mod by hardcoding the tags per archetype, which left a mod unable to say anything about its own.
/// <para>
/// Named across the boundary rather than numbered, because a tag has no id space of its own and the
/// names are all a mod can offer while the schema is still being built.
/// </para>
/// </remarks>
public class ServerArchetypeTagTests : ServerSdkTest
{
    private const string Watched = "ReadyM.SDK.Tests.Server.Fixtures.TestWatchedTag";
    private const string Second = "ReadyM.SDK.Tests.Server.Fixtures.TestSecondTag";

    [Fact]
    public void A_shape_puts_its_tags_on_its_archetype()
    {
        Entities.Create<Watched>();

        Assert.Equal([Watched, Second], Relay.TagsOn(ArchetypeOf<Watched>()));
    }

    /// <summary>Once, however many entities of the shape are created.</summary>
    /// <remarks>
    /// The archetype carries a tag in Friflo, so this belongs to resolving the archetype rather than
    /// to creating an entity. Saying it again per entity would be work on the hottest path there is.
    /// </remarks>
    [Fact]
    public void The_tags_are_put_on_once_however_many_entities_follow()
    {
        Entities.Create<Watched>();
        Entities.Create<Watched>();
        Entities.Create<Watched>();

        Assert.Equal([Watched, Second], Relay.TagsOn(ArchetypeOf<Watched>()));
    }

    [Fact]
    public void A_shape_with_no_tags_puts_none_on()
    {
        Entities.Create<Guard>();

        Assert.Empty(Relay.TagsOn(ArchetypeOf<Guard>()));
    }

    /// <summary>
    /// The tags land with the archetype's registration, before anything is created.
    /// </summary>
    /// <remarks>
    /// The game makes plenty of entities from a raw archetype id rather than through a shape, and each of those carries
    /// the tags too.
    /// </remarks>
    [Fact]
    public void The_tags_land_before_anything_is_created()
        => Assert.Equal([Watched, Second], Relay.TagsOn(ArchetypeOf<Fixtures.Watched>()));

    /// <summary>The archetype the sealed ArchetypeRegistry has under the shape's name.</summary>
    private ArchetypeId ArchetypeOf<T>() where T : struct, IArchetypeQueryable
        => Relay.ArchetypeNamed(ArchetypeName.Of<T>());
}
