using Friflo.Engine.ECS;
using ReadyM.Api.Idents;
using ReadyM.Api.Multiplayer.ECS.Components;
using ReadyM.Api.Multiplayer.ECS.Values;
using ReadyM.SDK.Archetypes;
using ReadyM.SDK.Archetypes.Core;
using ReadyM.SDK.Attributes;
using ReadyM.SDK.Entities;
using ReadyM.SDK.Server.Events;
using ReadyM.SDK.TestHarness;

namespace ReadyM.SDK.Tests.Events;

/// <summary>Which players each Replication lets raise an event.</summary>
public sealed class ServerNetworkedEventPolicyTests : IDisposable
{
    private static readonly PlayerId Owner = new(1);

    private static readonly PlayerId AreaMaster = new(2);

    private static readonly PlayerId CellMaster = new(3);

    private static readonly PlayerId Bystander = new(4);

    private static readonly FullAreaId Town = FullAreaId.InMain(new AreaId("town"));

    private static readonly FullCellId Belfry = new(Town, new CellId("belfry"));

    private readonly FakeRelay _world = new();

    private readonly EntityHandle _subject;

    private readonly ServerNetworkedEventPolicy _policy;

    public ServerNetworkedEventPolicyTests()
    {
        _world.RegisterIndexed<MetadataComponent, NetworkId>();
        _world.RegisterIndexed<AreaScopeComponent, FullAreaId>();
        _world.RegisterIndexed<CellScopeComponent, FullCellId>();

        // No shape is created here, so the harness's own assembly, which declares none, is enough
        _world.RegisterShapes(typeof(FakeRelay).Assembly);

        var api = _world.CreateEntityApi();

        var subject = _world.Create(typeof(MetadataComponent));
        _world.Set(subject, new MetadataComponent { Owner = Owner });
        _subject = new EntityHandle(subject, api);

        // Through the shapes, as the world keeps its index only for what is set across the boundary
        var town = Shape<Area>(_world.Create(typeof(AreaScopeComponent)), api);
        town.FullAreaId = Town;
        town.MasterClient = AreaMaster;

        var belfry = Shape<Cell>(_world.Create(typeof(CellScopeComponent)), api);
        belfry.FullCellId = Belfry;
        belfry.MasterClient = CellMaster;

        _policy = new ServerNetworkedEventPolicy(new ServerEventScopes(api));
    }

    public void Dispose() => _world.Dispose();

    private static T Shape<T>(RawEntity entity, IEntityApi api) where T : struct, IArchetypeQueryable
        => new() { Handle = new EntityHandle(entity, api) };

    /// <summary>Which of the players, and of the server, may raise an event with this subject and place.</summary>
    private PlayerId[] Allowed(Replication replication, FullAreaId? area = null, FullCellId? cell = null)
        => [.. new[] { Owner, AreaMaster, CellMaster, Bystander, PlayerId.Server }
            .Where(origin => _policy.Allows(replication, _subject, area, cell, origin, DimensionId.Main))];

    [Fact]
    public void Anyone_lets_every_player_raise_it()
        => Assert.Equal([Owner, AreaMaster, CellMaster, Bystander, PlayerId.Server], Allowed(Replication.Anyone, Town));

    [Fact]
    public void ServerAuthoritative_lets_only_the_server_raise_it()
        => Assert.Equal([PlayerId.Server], Allowed(Replication.ServerAuthoritative, Town));

    [Fact]
    public void OwnershipBased_lets_the_subjects_owner_raise_it()
        => Assert.Equal([Owner, PlayerId.Server], Allowed(Replication.OwnershipBased, Town));

    [Fact]
    public void MasterClientBased_lets_the_named_areas_master_raise_it()
        => Assert.Equal([AreaMaster, PlayerId.Server], Allowed(Replication.MasterClientBased, area: Town));

    [Fact]
    public void MasterClientBased_lets_the_named_cells_master_raise_it()
        => Assert.Equal([CellMaster, PlayerId.Server], Allowed(Replication.MasterClientBased, cell: Belfry));

    [Fact]
    public void A_place_the_server_does_not_have_has_no_master_to_raise_it()
    {
        Assert.Equal([PlayerId.Server], Allowed(Replication.MasterClientBased, area: FullAreaId.InMain(new AreaId("nowhere"))));
        Assert.Equal([PlayerId.Server], Allowed(Replication.MasterClientBased, cell: new FullCellId(Town, new CellId("nowhere"))));
    }

    /// <summary>An optional place that is absent. The subject's own area does not stand in for it.</summary>
    [Fact]
    public void MasterClientBased_without_a_place_says_so_loudly()
        => Assert.Throws<ArgumentOutOfRangeException>(
            () => _policy.Allows(Replication.MasterClientBased, _subject, null, null, AreaMaster, DimensionId.Main));

    [Fact]
    public void A_value_that_names_nobody_says_so_loudly()
        => Assert.Throws<ArgumentOutOfRangeException>(
            () => _policy.Allows(default, _subject, null, null, Owner, DimensionId.Main));
}
