using Friflo.Engine.ECS;
using ReadyM.Api.Idents;
using ReadyM.Api.Mapping;
using ReadyM.Api.Mapping.CreateDestroy;
using ReadyM.Api.Mapping.Policies.Data;
using ReadyM.Api.Mapping.Policies.Event;
using ReadyM.Api.Mapping.Tags;
using ReadyM.SDK.Client.Entities;
using ReadyM.SDK.Entities;
using ReadyM.SDK.TestHarness;
using ReadyM.SDK.Tests.Client.Fixtures;
using ReadyM.SDK.Client.Mapping;

namespace ReadyM.SDK.Tests.Client;

/// <summary>
/// Which of a component's policy questions the client asks for each kind of write. Getting these
/// two the wrong way round is invisible everywhere else: the write still lands, just under the
/// wrong authority.
/// </summary>
public class ClientWritePolicyTests : IDisposable
{
    private readonly EntityStore _store = new();

    // The IArchetypeNames every entity api here asks, over the same entities
    private readonly ReadyM.Api.ECS.Worlds.ArchetypeRegistry _archetypes;

    public ClientWritePolicyTests() => _archetypes = new ReadyM.Api.ECS.Worlds.ArchetypeRegistry(_store, new FailOnErrorLogger(), [], []);

    public void Dispose() => _archetypes.Dispose();

    private RawEntity AnEntity() => _store.CreateEntity(new TelemetryComponent()).RawEntity;

    private ClientEntityApi ApiWith(IMappingDataPolicy<Entity>? policy)
        => new(_store, new FailOnErrorLogger<ClientEntityApi>(), _archetypes, _archetypes, new ShapeMappingRegistry([], new FailOnErrorLogger()), policy is null ? null : new Directory(policy));

    /// <summary>The question a mirror asks is whether the game may copy into the ECS.</summary>
    [Fact]
    public void A_mirror_asks_whether_the_game_may_copy_in()
    {
        var api = ApiWith(new Policy { GameCopiesIn = true, SetsFromApi = false });

        Assert.True(api.Allows(AnEntity(), typeof(TelemetryComponent), WriteKind.Mirror));
        Assert.False(api.Allows(AnEntity(), typeof(TelemetryComponent), WriteKind.Override));
    }

    /// <summary>What decides whether the ECS is shown to the game: the opposite of the game copying in.</summary>
    [Fact]
    public void Applying_to_the_game_is_what_the_policy_gives()
    {
        Assert.True(ApiWith(new Policy { GameCopiesIn = false }).ShouldApplyToGame(AnEntity(), typeof(TelemetryComponent)));
        Assert.False(ApiWith(new Policy { GameCopiesIn = true }).ShouldApplyToGame(AnEntity(), typeof(TelemetryComponent)));
    }

    /// <summary>
    /// And an override asks whether the API may set it, which a server-authoritative component
    /// allows on an entity you own while refusing the mirror.
    /// </summary>
    [Fact]
    public void An_override_asks_whether_the_api_may_set_it()
    {
        var api = ApiWith(new Policy { GameCopiesIn = false, SetsFromApi = true });

        Assert.False(api.Allows(AnEntity(), typeof(TelemetryComponent), WriteKind.Mirror));
        Assert.True(api.Allows(AnEntity(), typeof(TelemetryComponent), WriteKind.Override));
    }

    /// <summary>Nothing maps it to the game, so nothing can refuse a write or overwrite it afterwards.</summary>
    [Fact]
    public void A_component_no_policy_covers_takes_both()
    {
        var api = ApiWith(new Policy());
        var uncovered = typeof(MotionComponent);

        Assert.True(api.Allows(AnEntity(), uncovered, WriteKind.Mirror));
        Assert.True(api.Allows(AnEntity(), uncovered, WriteKind.Override));
    }

    /// <summary>What a test or a benchmark builds, where no directory exists at all.</summary>
    [Fact]
    public void A_client_with_no_policies_takes_both()
    {
        var api = ApiWith(null);

        Assert.True(api.Allows(AnEntity(), typeof(TelemetryComponent), WriteKind.Mirror));
        Assert.True(api.Allows(AnEntity(), typeof(TelemetryComponent), WriteKind.Override));
    }
}
