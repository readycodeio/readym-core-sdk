using Friflo.Engine.ECS;
using Microsoft.Extensions.Logging.Abstractions;
using ReadyM.Api.Mapping;
using ReadyM.Api.Multiplayer.Protocol.Enums;
using ReadyM.SDK.Client;
using ReadyM.SDK.Client.Entities;
using ReadyM.SDK.Entities;
using ReadyM.SDK.Events;
using ReadyM.SDK.Tests.Client.Fixtures;
using ReadyM.SDK.Tests.Server;
using ServerNpc = ReadyM.SDK.Tests.Server.Fixtures.Npc;

namespace ReadyM.SDK.Tests.Client;

/// <summary>
/// What a client reaches through <see cref="ClientAccess"/> instead of through the entity handle: the questions
/// and the guess only the client can answer, asked of the client's own api.
/// </summary>
public class ClientAccessTests : ClientSdkTest, IDisposable
{
    private const RelayMessageCode Code = (RelayMessageCode)ushort.MaxValue;

    private readonly EntityStore _store = new();

    // The IArchetypeNames the entity api here asks, over the same entities
    private readonly ReadyM.Api.ECS.Worlds.ArchetypeRegistry _ownArchetypes;

    public ClientAccessTests() => _ownArchetypes = new ReadyM.Api.ECS.Worlds.ArchetypeRegistry(_store, NullLogger.Instance, [], []);

    public new void Dispose()
    {
        _ownArchetypes.Dispose();
        base.Dispose();
    }

    private EntityHandle HandleWith(Policy? policy)
    {
        var api = new ClientEntityApi(
            _store,
            NullLogger<ClientEntityApi>.Instance,
            _ownArchetypes,
            _ownArchetypes,
            policy is null ? null : new Lazy<IMappingPolicyDirectory>(() => new Directory(policy)));

        return new EntityHandle(_store.CreateEntity(new TelemetryComponent()).RawEntity, api);
    }

    [Fact]
    public void A_guess_made_through_the_client_reads_back_as_the_value()
    {
        var town = Entities.Create<Settlement>();
        var handle = EntityHandle.Of(town);

        handle.GetComponent<LockdownComponent>().ClearDirty();

        PredictedRaises.StartRaise(Code, 0).Predicting(() =>
            ClientAccess.Predict(handle, LockdownComponent.Fields.Hour, 6, "Curfew.Hour"));

        Assert.Equal(6, town.LockdownHour);
    }

    [Fact]
    public void Allows_gives_what_the_policy_gives()
    {
        var handle = HandleWith(new Policy { GameCopiesIn = true, SetsFromApi = false });

        Assert.True(ClientAccess.Allows(handle, typeof(TelemetryComponent), WriteKind.Mirror));
        Assert.False(ClientAccess.Allows(handle, typeof(TelemetryComponent), WriteKind.Override));
    }

    [Fact]
    public void ShouldApplyToGame_gives_what_the_policy_gives()
    {
        Assert.True(ClientAccess.ShouldApplyToGame(HandleWith(new Policy { GameCopiesIn = false }), typeof(TelemetryComponent)));
        Assert.False(ClientAccess.ShouldApplyToGame(HandleWith(new Policy { GameCopiesIn = true }), typeof(TelemetryComponent)));
    }

    [Fact]
    public void A_handle_from_a_server_world_is_refused()
    {
        var server = new ServerHarness();
        var handle = EntityHandle.Of(server.AnNpc());

        var thrown = Assert.Throws<InvalidOperationException>(() =>
            ClientAccess.Predict(handle, LockdownComponent.Fields.Hour, 6, "Curfew.Hour"));

        Assert.Contains(handle.ToString(), thrown.Message);
    }

    /// <summary>A server world, for the one handle the client must not be given.</summary>
    private sealed class ServerHarness : ServerSdkTest
    {
        public ServerNpc AnNpc() => Spawn<ServerNpc>();
    }
}
