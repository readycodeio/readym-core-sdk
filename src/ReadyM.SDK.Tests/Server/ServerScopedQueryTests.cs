using ReadyM.SDK.Exceptions;
using ReadyM.Api.Idents;
using ReadyM.SDK.Archetypes;
using ReadyM.SDK.Entities;
using ReadyM.SDK.Tests.Server.Fixtures;

namespace ReadyM.SDK.Tests.Server;

/// <summary>
/// Queries narrowed to a scope, answered by the relay from the links pointing at it.
/// </summary>
/// <remarks>
/// The relay follows scope links. A bare loop binds a view to each matching entity,
/// while .Entities() returns wrappers that can outlive the loop.
/// </remarks>
public class ServerScopedQueryTests : ServerSdkTest
{
    private TestArea Area(int id)
    {
        var area = Spawn<TestArea>();

        area.AreaId = id;

        return area;
    }

    private T Spawn<T>(TestArea area) where T : struct, IArchetype => Entities.Create<T>(area);

    [Fact]
    public void Scope_views_keep_the_same_entities_in_the_same_order_as_the_entity_walk()
    {
        var north = Area(1);
        Spawn<Guard>(north).Route = 10;
        Spawn<Boulder>(north);
        Spawn<Guard>(Area(2)).Route = 99;
        Spawn<Guard>(north).Route = 20;
        var query = Entities.Query<Guard>().InScope(north);
        var expected = new List<EntityHandle>();
        foreach (var guard in query.Entities())
            expected.Add(EntityHandle.Of(guard));

        var kept = new List<Guard>();
        foreach (var view in query)
        {
            view.Route++;
            kept.Add(view.Keep());
        }

        Assert.Equal(expected, kept.Select(row => EntityHandle.Of(row)));
        Assert.Equal([11, 21], kept.Select(row => row.Route).Order());
    }

    [Fact]
    public void Dimension_views_write_to_live_components_and_exclude_other_dimensions()
    {
        var dimension = new DimensionId(1);
        var north = Area(1);
        var south = Area(2);
        var first = Spawn<Guard>(north);
        var other = Spawn<Guard>(south);
        Relay.SetDimension(IdentityOf(north), dimension);
        Relay.SetDimension(IdentityOf(first), dimension);
        Relay.SetDimension(IdentityOf(south), DimensionId.Main);
        Relay.SetDimension(IdentityOf(other), DimensionId.Main);

        foreach (var (position, patrol) in Entities.Query<Position, Patrol>().InDimension(dimension))
        {
            position.X = 5;
            patrol.Route = 3;
            Assert.Equal(EntityHandle.Of(first), EntityHandle.Of(position.Keep()));
            Assert.Equal(EntityHandle.Of(first), EntityHandle.Of(patrol.Keep()));
        }

        Assert.Equal(5, first.X);
        Assert.Equal(3, first.Route);
        Assert.Equal(0, other.X);
        Assert.Equal(0, other.Route);
    }

    [Fact]
    public void Scoped_views_guard_structural_changes_until_the_outermost_loop_exits()
    {
        var north = Area(1);
        var guard = Spawn<Guard>(north);
        Assert.Throws<StructuralChangeInQueryException>(() =>
        {
            var query = Entities.Query<Guard>().InScope(north);
            foreach (var outer in query)
            {
                foreach (var inner in query)
                {
                    Assert.Equal(outer.Handle, inner.Handle);
                    Assert.True(Entities.Delete(inner));
                }

                Assert.False(guard.IsValid);
                Assert.Equal(0, Relay.DeleteCalls);
                Spawn<Guard>(north);
            }
        });

        Assert.Equal(1, Relay.DeleteCalls);
        Assert.True(Spawn<Guard>(north).IsValid);
    }

    [Fact]
    public void Scoped_view_iteration_does_not_allocate_per_row()
    {
        var north = Area(1);
        for (var i = 0; i < 32; i++)
            Spawn<Guard>(north).Route = 1;

        var query = Entities.Query<Position, Patrol>().InScope(north);
        var total = 0;
        foreach (var (_, patrol) in query)
            total += patrol.Route;

        // FakeRelay allocates the result list in GetEnumerator. Measure only the SDK walk.
        using var rows = query.GetEnumerator();
        var before = GC.GetAllocatedBytesForCurrentThread();
        while (rows.MoveNext())
        {
            var (_, patrol) = rows.Current;
            total += patrol.Route;
        }

        Assert.Equal(before, GC.GetAllocatedBytesForCurrentThread());
        Assert.Equal(64, total);
    }

    [Fact]
    public void A_scoped_query_visits_only_what_the_scope_holds()
    {
        var north = Area(1);
        var south = Area(2);

        Spawn<Guard>(north).Route = 10;
        Spawn<Guard>(north).Route = 20;
        Spawn<Guard>(south).Route = 30;

        var routes = 0;

        foreach (var guard in Entities.Query<Guard>().InScope(north).Entities())
            routes += guard.Route;

        Assert.Equal(30, routes);
    }

    [Fact]
    public void An_entity_in_no_scope_is_not_visited()
    {
        var north = Area(1);

        Spawn<Guard>(north).Route = 5;
        Spawn<Guard>().Route = 99;

        var routes = 0;

        foreach (var guard in Entities.Query<Guard>().InScope(north).Entities())
            routes += guard.Route;

        Assert.Equal(5, routes);
    }

    [Fact]
    public void A_shape_the_query_did_not_ask_for_is_not_visited()
    {
        var north = Area(1);

        Spawn<Guard>(north);
        Spawn<Npc>(north);

        var count = 0;

        foreach (var _ in Entities.Query<Guard>().InScope(north).Entities())
            count++;

        Assert.Equal(1, count);
    }

    /// <summary>One crossing for the whole loop, the same as an unscoped query.</summary>
    [Fact]
    public void A_scoped_query_crosses_the_boundary_once()
    {
        var north = Area(1);

        for (var i = 0; i < 4; i++)
            Spawn<Guard>(north);

        Relay.ResetCounters();

        var count = 0;

        foreach (var _ in Entities.Query<Guard>().InScope(north).Entities())
            count++;

        Assert.Equal(4, count);
        Assert.Equal(1, Relay.QueryInScopeCalls);
        Assert.Equal(0, Relay.QueryCalls);
    }

    [Fact]
    public void An_empty_scope_visits_nothing()
    {
        var north = Area(1);

        Spawn<Guard>(Area(2));

        var count = 0;

        var query = Entities.Query<Guard>().InScope(north);
        foreach (var _ in query)
            count++;
        foreach (var _ in query.Entities())
            count++;

        Assert.Equal(0, count);
        Assert.True(Spawn<Guard>(north).IsValid);
    }

    [Fact]
    public void A_write_through_a_scoped_query_reaches_the_relay()
    {
        var north = Area(1);
        var guard = Spawn<Guard>(north);

        foreach (var found in Entities.Query<Guard>().InScope(north).Entities())
            found.Route = 7;

        Assert.Equal(7, Relay.Get<PatrolComponent>(IdentityOf(guard)).route);
    }

    /// <summary>The flow a mod writes: find the scope by its index, then narrow to it.</summary>
    [Fact]
    public void A_scope_found_by_its_index_can_be_queried()
    {
        var north = Area(42);

        Spawn<Guard>(north).Route = 8;
        Spawn<Guard>(Area(43)).Route = 9;

        Assert.True(Entities.TryLookup<TestArea, int>(42, out var found));

        var routes = 0;

        foreach (var guard in Entities.Query<Guard>().InScope(found).Entities())
            routes += guard.Route;

        Assert.Equal(8, routes);
    }

    /// <summary>
    /// An explicit .Entities() walk opens no query scope: a delete in the body happens at once.
    /// </summary>
    [Fact]
    public void A_delete_inside_a_scoped_query_happens_at_once()
    {
        var north = Area(1);

        Spawn<Guard>(north);
        Spawn<Guard>(north);
        Relay.ResetCounters();

        var deleted = 0;

        foreach (var guard in Entities.Query<Guard>().InScope(north).Entities())
        {
            Entities.Delete(guard);
            deleted++;

            Assert.Equal(deleted, Relay.DeleteCalls);
            Assert.False(guard.IsValid);
        }

        Assert.Equal(2, deleted);
    }

    /// <summary>One deleted before the walk reaches it is skipped, not handed over dead.</summary>
    [Fact]
    public void A_scoped_walk_skips_an_entity_deleted_ahead_of_it()
    {
        var north = Area(1);
        var guards = new[] { Spawn<Guard>(north), Spawn<Guard>(north), Spawn<Guard>(north) };
        var visited = 0;

        foreach (var guard in Entities.Query<Guard>().InScope(north).Entities())
        {
            visited++;

            foreach (var other in guards)
                if (EntityHandle.Of(other) != EntityHandle.Of(guard))
                    Entities.Delete(other);
        }

        Assert.Equal(1, visited);
    }

    /// <summary>Creating in a scope inside an explicit .Entities() walk is allowed, and the new entity is not visited.</summary>
    [Fact]
    public void Creating_inside_a_scoped_walk_is_allowed_and_not_visited()
    {
        var north = Area(1);

        Spawn<Guard>(north);
        Spawn<Guard>(north);

        var visited = 0;

        foreach (var _ in Entities.Query<Guard>().InScope(north).Entities())
        {
            visited++;
            Entities.Create<Guard>(north);
        }

        Assert.Equal(2, visited);
        Assert.Equal(4, CountIn(north));
    }

    // -- creating inside a scope -------------------------------------------------------------------

    [Fact]
    public void An_entity_created_in_a_scope_is_held_by_it()
    {
        var north = Area(1);
        Relay.ResetCounters();

        Entities.Create<Guard>(north);

        Assert.Equal(1, Relay.CreateInScopeCalls);
        Assert.Equal(1, CountIn(north));
    }

    [Fact]
    public void An_entity_created_without_a_scope_is_held_by_none()
    {
        var north = Area(1);

        Spawn<Guard>();

        Assert.Equal(0, CountIn(north));
    }

    [Fact]
    public void Two_scopes_hold_their_own_entities()
    {
        var north = Area(1);
        var south = Area(2);

        Entities.Create<Guard>(north);
        Entities.Create<Guard>(south);
        Entities.Create<Guard>(south);

        Assert.Equal(1, CountIn(north));
        Assert.Equal(2, CountIn(south));
    }

    /// <summary>A scope that is gone cannot hold anything.</summary>
    [Fact]
    public void Creating_in_a_scope_that_is_gone_is_refused()
    {
        var north = Area(1);

        Entities.Delete(north);

        Assert.Throws<InvalidEntityException>(() => Entities.Create<Guard>(north));
    }

    /// <summary>Creating is refused inside a query, scope or no scope.</summary>
    [Fact]
    public void Creating_in_a_scope_inside_a_query_is_refused()
    {
        var north = Area(1);

        Spawn<Guard>(north);

        // Written the way READYM002 forbids, deliberately: the run time has to refuse it too.
#pragma warning disable READYM002
        Assert.Throws<StructuralChangeInQueryException>(() =>
        {
            foreach (var _ in Entities.Query<Guard>())
                Entities.Create<Guard>(north);
        });
#pragma warning restore READYM002
    }

    private int CountIn(TestArea area)
    {
        var count = 0;

        foreach (var _ in Entities.Query<Guard>().InScope(area).Entities())
            count++;

        return count;
    }

    // -- every width a query goes to ---------------------------------------------------------------

    [Fact]
    public void Two_shapes_can_be_scoped()
    {
        var north = Area(1);

        Spawn<Guard>(north).Route = 3;
        Spawn<Guard>(Area(2)).Route = 9;

        var routes = 0;
        var visited = 0;

        foreach (var (position, patrol) in Entities.Query<Position, Patrol>().InScope(north).Entities())
        {
            routes += patrol.Route;
            _ = position.X;
            visited++;
        }

        Assert.Equal(1, visited);
        Assert.Equal(3, routes);
    }

    /// <summary>The widest a query goes, narrowed to one scope.</summary>
    [Fact]
    public void Six_shapes_can_be_scoped()
    {
        var north = Area(1);
        var adventurer = Spawn<Adventurer>(north);

        adventurer.X = 1f;
        adventurer.Hp = 2;
        adventurer.Label = "three";
        adventurer.Pace = 4f;
        adventurer.Gold = 5;
        adventurer.Spirit = 6f;

        Spawn<Adventurer>(Area(2));

        var visited = 0;

        var query = Entities.Query<Position, Vitals, Named, Speed, Wealth, Mood>().InScope(north);
        foreach (var (position, vitals, named, speed, wealth, mood) in query)
        {
            Assert.Equal(1f, position.X);
            Assert.Equal(2, vitals.Hp);
            Assert.Equal("three", named.Label);
            Assert.Equal(4f, speed.Pace);
            Assert.Equal(5, wealth.Gold);
            Assert.Equal(6f, mood.Spirit);
            visited++;
        }

        Assert.Equal(1, visited);
        visited = 0;
        foreach (var (position, vitals, named, speed, wealth, mood) in query.Entities())
        {
            Assert.Equal(1f, position.X);
            Assert.Equal(2, vitals.Hp);
            Assert.Equal("three", named.Label);
            Assert.Equal(4f, speed.Pace);
            Assert.Equal(5, wealth.Gold);
            Assert.Equal(6f, mood.Spirit);
            visited++;
        }

        Assert.Equal(1, visited);
    }

    /// <summary>An entity in the scope missing one of the shapes is not visited.</summary>
    [Fact]
    public void A_scoped_multi_shape_query_still_needs_every_shape()
    {
        var north = Area(1);

        Spawn<Guard>(north);
        Spawn<Npc>(north);

        var count = 0;

        foreach (var (_, _) in Entities.Query<Position, Patrol>().InScope(north).Entities())
            count++;

        Assert.Equal(1, count);
    }

    [Fact]
    public void A_default_multi_shape_scoped_query_visits_nothing()
    {
        var count = 0;

        var query = Entities.Query<Position, Patrol>().InScope(default);
        foreach (var (_, _) in query)
            count++;
        foreach (var (_, _) in query.Entities())
            count++;

        Assert.Equal(0, count);
    }

    /// <summary>
    /// An explicit .Entities() walk opens no query scope, so a delete happens at once.
    /// </summary>
    [Fact]
    public void A_delete_inside_a_scoped_multi_shape_query_happens_at_once()
    {
        var north = Area(1);

        Spawn<Guard>(north);
        Spawn<Guard>(north);
        Relay.ResetCounters();

        var visited = 0;

        foreach (var (position, _) in Entities.Query<Position, Patrol>().InScope(north).Entities())
        {
            Assert.True(Entities.Delete(position));

            visited++;

            Assert.Equal(visited, Relay.DeleteCalls);
        }

        Assert.Equal(2, visited);
    }

    /// <summary>
    /// A dimension holds its scopes and what they hold (the relay walks its scope tree); a shared entity is in none.
    /// </summary>
    [Fact]
    public void A_dimension_query_visits_only_what_the_dimension_holds()
    {
        var instance = new DimensionId(1);
        var north = Area(1);
        var south = Area(2);

        var instanced = Spawn<Guard>(north);
        instanced.Route = 10;
        var inMain = Spawn<Guard>(south);
        inMain.Route = 20;
        Spawn<Guard>().Route = 30;

        Relay.SetDimension(IdentityOf(north), instance);
        Relay.SetDimension(IdentityOf(instanced), instance);
        Relay.SetDimension(IdentityOf(south), DimensionId.Main);
        Relay.SetDimension(IdentityOf(inMain), DimensionId.Main);

        var routes = new List<int>();
        foreach (var guard in Entities.Query<Guard>().InDimension(instance).Entities())
            routes.Add(guard.Route);

        Assert.Equal([10], routes);

        routes.Clear();
        foreach (var guard in Entities.Query<Guard>().InDimension(DimensionId.Main).Entities())
            routes.Add(guard.Route);

        Assert.Equal([20], routes);

        var areas = new List<int>();
        foreach (var area in Entities.Query<TestArea>().InDimension(instance).Entities())
            areas.Add(area.AreaId);

        Assert.Equal([1], areas);
    }
}
