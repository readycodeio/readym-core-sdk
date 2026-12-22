using ReadyM.Api.Idents;
using ReadyM.SDK.Entities;
using ReadyM.SDK.Tests.Server.Fixtures;

namespace ReadyM.SDK.Tests.Server;

/// <summary>
/// Making an entity a resident, asking whether it is one, and ending it. The server refuses an entity that is in no
/// scope, and the SDK turns that refusal into an exception.
/// </summary>
public class ServerResidentTests : ServerSdkTest
{
    private static readonly FullCellId Market = new(FullAreaId.InMain(new AreaId("market")), new CellId("interior"));

    private static int IdOf(Guard guard) => EntityHandle.Of(guard).RawEntity.Id;

    private TestArea Area()
    {
        var area = Entities.Create<TestArea>();
        area.AreaId = 1;
        return area;
    }

    [Fact]
    public void An_entity_in_a_scope_becomes_a_resident_and_stops_being_one()
    {
        var guard = Entities.Create<Guard>(Area());
        Assert.False(Entities.IsResident(guard));

        Entities.MakeResident(guard);
        Assert.True(Entities.IsResident(guard));

        Entities.EndResidency(guard);
        Assert.False(Entities.IsResident(guard));
    }

    [Fact]
    public void Only_that_entity_becomes_a_resident()
    {
        var area = Area();
        var guard = Entities.Create<Guard>(area);
        var other = Entities.Create<Guard>(area);

        Entities.MakeResident(guard);

        Assert.True(Entities.IsResident(guard));
        Assert.False(Entities.IsResident(other));
    }

    [Fact]
    public void An_entity_in_no_scope_cannot_become_a_resident()
    {
        var guard = Entities.Create<Guard>();

        Assert.Throws<InvalidOperationException>(() => Entities.MakeResident(guard));
        Assert.False(Entities.IsResident(guard));
    }

    [Fact]
    public void An_entity_placed_in_a_cell_is_a_resident_of_that_cell()
    {
        var guard = Entities.Create<Guard>();
        var other = Entities.Create<Guard>();

        Entities.PlaceInCell(guard, Market);

        Assert.True(Entities.IsResident(guard));
        Assert.False(Entities.IsResident(other));
        Assert.Equal(Market, Relay.PlacedIn[IdOf(guard)]);
        Assert.False(Relay.PlacedIn.ContainsKey(IdOf(other)));
        Assert.True(Entities.TryGetResidentCell(guard, out var standsIn));
        Assert.Equal(Market, standsIn);
        Assert.False(Entities.TryGetResidentCell(other, out _));
    }

    [Fact]
    public void A_resident_can_be_placed_in_another_cell()
    {
        var elsewhere = new FullCellId(FullAreaId.InMain(new AreaId("arena")), new CellId("interior"));
        var guard = Entities.Create<Guard>();
        Entities.PlaceInCell(guard, Market);

        Entities.PlaceInCell(guard, elsewhere);

        Assert.True(Entities.IsResident(guard));
        Assert.Equal(elsewhere, Relay.PlacedIn[IdOf(guard)]);
    }

    [Fact]
    public void A_hidden_entity_is_a_resident_until_it_is_placed()
    {
        var guard = Entities.Create<Guard>(Area());
        var other = Entities.Create<Guard>(Area());

        Entities.Hide(guard);

        Assert.True(Entities.IsResident(guard));
        Assert.Equal([IdOf(guard)], Relay.Hidden);
        Assert.False(Entities.IsResident(other));

        Entities.PlaceInCell(guard, Market);

        Assert.Empty(Relay.Hidden);
    }

    [Fact]
    public void An_entity_in_no_scope_cannot_be_hidden()
    {
        var guard = Entities.Create<Guard>();

        Assert.Throws<InvalidOperationException>(() => Entities.Hide(guard));
        Assert.Empty(Relay.Hidden);
        Assert.False(Entities.IsResident(guard));
    }

    [Fact]
    public void Only_that_entity_gets_the_owner()
    {
        var guard = Entities.Create<Guard>(Area());
        var other = Entities.Create<Guard>(Area());

        Entities.SetOwner(guard, new PlayerId(7));

        Assert.Equal(new PlayerId(7), Relay.GivenOwners[IdOf(guard)]);
        Assert.False(Relay.GivenOwners.ContainsKey(IdOf(other)));
    }

    [Fact]
    public void An_entity_keeps_its_owner_until_told_otherwise()
    {
        var guard = Entities.Create<Guard>(Area());
        var other = Entities.Create<Guard>(Area());

        Entities.SetKeepsOwner(guard, true);
        Assert.Equal([IdOf(guard)], Relay.KeepingOwner);
        Assert.DoesNotContain(IdOf(other), Relay.KeepingOwner);

        Entities.SetKeepsOwner(guard, false);
        Assert.Empty(Relay.KeepingOwner);
    }

    [Fact]
    public void Ending_a_residency_that_never_began_throws()
    {
        var guard = Entities.Create<Guard>(Area());

        Assert.Throws<InvalidOperationException>(() => Entities.EndResidency(guard));
    }
}
