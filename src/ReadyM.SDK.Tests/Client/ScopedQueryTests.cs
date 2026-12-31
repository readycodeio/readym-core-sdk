using ReadyM.Api.Multiplayer.ECS.Components;
using ReadyM.SDK.Archetypes;
using ReadyM.SDK.Entities;
using ReadyM.SDK.Tests.Client.Fixtures;
using FrifloEntity = Friflo.Engine.ECS.Entity;

namespace ReadyM.SDK.Tests.Client;

/// <summary>Queries narrowed to one scope, answered from the links pointing at it.</summary>
public class ScopedQueryTests : ClientSdkTest
{
    private FrifloEntity Raw<T>(T shape) where T : struct, IArchetypeQueryable
        => Store.GetEntityByRawEntity(EntityHandle.Of(shape).RawEntity);

    private T Spawn<T>(TestArea area) where T : struct, IArchetype => Entities.Create<T>(area);

    private TestArea Area(int id)
    {
        var area = Entities.Create<TestArea>();

        area.AreaId = id;

        return area;
    }

    [Fact]
    public void Scoped_views_write_to_live_components_and_keep_the_same_entity()
    {
        var north = Area(1);
        var guard = Spawn<Guard>(north);
        guard.Route = 7;

        var count = 0;
        foreach (var view in Entities.Query<Guard>().InScope(north))
        {
            view.Route += 5;
            Assert.Equal(12, guard.Route);
            Assert.Equal(EntityHandle.Of(guard), EntityHandle.Of(view.Keep()));
            count++;
        }

        Assert.Equal(1, count);
    }

    [Fact]
    public void Scoped_views_match_the_entity_walk_in_order_and_bind_both_shapes_to_one_row()
    {
        var north = Area(1);
        Spawn<Guard>(north).Route = 10;
        Spawn<Critter>(north);
        Spawn<Guard>(Area(2)).Route = 99;
        Spawn<Guard>(north).Route = 20;
        var query = Entities.Query<Health, Patrol>().InScope(north);
        var expected = new List<EntityHandle>();
        foreach (var (_, patrol) in query.Entities())
            expected.Add(EntityHandle.Of(patrol));

        var actual = new List<EntityHandle>();
        foreach (var (health, patrol) in query)
        {
            Assert.Equal(EntityHandle.Of(health.Keep()), EntityHandle.Of(patrol.Keep()));
            actual.Add(EntityHandle.Of(patrol.Keep()));
            health.Hp = patrol.Route;
            patrol.Route++;
        }

        Assert.Equal(2, expected.Count);
        Assert.Equal(expected, actual);
        foreach (var (health, patrol) in query.Entities())
            Assert.Equal(health.Hp + 1, patrol.Route);
    }

    [Fact]
    public void Deletion_waits_for_the_outer_view_and_a_throw_releases_the_guard()
    {
        var north = Area(1);
        var guard = Spawn<Guard>(north);
        Assert.Throws<InvalidOperationException>(() =>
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
                Assert.False(Raw(guard).IsNull);
                throw new InvalidOperationException();
            }
        });

        Assert.True(Raw(guard).IsNull);
        Assert.True(Spawn<Guard>(north).IsValid);
    }

    [Fact]
    public void Disposing_a_scoped_cursor_releases_its_buffer_only_once()
    {
        var north = Area(1);
        Spawn<Guard>(north);
        var query = Entities.Query<Guard>().InScope(north);
        var previous = query.GetEnumerator();
        previous.Dispose();

        // The next walk can rent the same buffer. Its rows belong only to that walk.
        using var current = query.GetEnumerator();
        Assert.False(previous.MoveNext());
        previous.Dispose();
        Assert.True(current.MoveNext());
    }

    [Fact]
    public void Scoped_view_iteration_does_not_allocate_per_row()
    {
        var north = Area(1);
        for (var i = 0; i < 32; i++)
            Spawn<Guard>(north).Route = 1;

        var query = Entities.Query<Guard>().InScope(north);
        var total = 0;
        foreach (var view in query)
            total += view.Route;

        var before = GC.GetAllocatedBytesForCurrentThread();
        foreach (var view in query)
            total += view.Route;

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
        Spawn<Guard>(south).Route = 40;

        var routes = 0;

        foreach (var guard in Entities.Query<Guard>().InScope(north).Entities())
            routes += guard.Route;

        Assert.Equal(30, routes);
        Assert.Equal(routes, ((IEntityWalkProvider)Entities.Query<Guard>().InScope(north)).Walk().Cast<Guard>().Sum(guard => guard.Route));
    }

    [Fact]
    public void An_entity_in_no_scope_is_not_visited()
    {
        var north = Area(1);

        Spawn<Guard>(north).Route = 5;
        Entities.Create<Guard>().Route = 99;

        var routes = 0;

        foreach (var guard in Entities.Query<Guard>().InScope(north).Entities())
            routes += guard.Route;

        Assert.Equal(5, routes);
    }

    /// <summary>The scope holds it, but it is not the shape that was asked for.</summary>
    [Fact]
    public void A_shape_the_query_did_not_ask_for_is_not_visited()
    {
        var north = Area(1);

        Spawn<Guard>(north);
        Spawn<Critter>(north);

        var count = 0;

        foreach (var _ in Entities.Query<Guard>().InScope(north).Entities())
            count++;

        Assert.Equal(1, count);
    }

    /// <summary>A mixin narrows the same way, across every archetype carrying it.</summary>
    [Fact]
    public void A_mixin_query_can_be_scoped_too()
    {
        var north = Area(1);

        Spawn<Guard>(north).Hp = 3f;
        Spawn<Critter>(north).Hp = 4f;
        Spawn<Critter>(Area(2)).Hp = 5f;

        var total = 0f;

        foreach (var health in Entities.Query<Health>().InScope(north).Entities())
            total += health.Hp;

        Assert.Equal(7f, total);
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
    public void A_write_through_a_scoped_query_lands_on_the_entity()
    {
        var north = Area(1);
        var guard = Spawn<Guard>(north);

        foreach (var found in Entities.Query<Guard>().InScope(north).Entities())
            found.Route = 7;

        Assert.Equal(7, guard.Route);
    }

    /// <summary>
    /// The flow a mod writes: find the scope by the value it is indexed on, then narrow to it.
    /// </summary>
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

    [Fact]
    public void A_scoped_query_runs_a_body_over_what_it_matched()
    {
        var north = Area(1);

        Spawn<Guard>(north);
        Spawn<Guard>(north);

        var visited = 0;

        foreach (var _ in Entities.Query<Guard>().InScope(north).Entities())
        {
            visited++;
        }

        Assert.Equal(2, visited);
    }

    /// <summary>A scope is still a shape, so it answers to everything else a shape does.</summary>
    [Fact]
    public void A_scope_is_an_ordinary_archetype_as_well()
    {
        var north = Area(3);

        Assert.True(north.IsValid);
        Assert.Equal(3, north.AreaId);
        Assert.Equal(1, CountAreas());
    }

    private int CountAreas()
    {
        var count = 0;

        foreach (var _ in Entities.Query<TestArea>())
            count++;

        return count;
    }

    // -- creating inside a scope -------------------------------------------------------------------

    [Fact]
    public void An_entity_created_in_a_scope_is_held_by_it()
    {
        var north = Area(1);

        Entities.Create<Guard>(north);

        Assert.Equal(1, CountIn(north));
    }

    /// <summary>Creating without a scope leaves the entity global, so no scope holds it.</summary>
    [Fact]
    public void An_entity_created_without_a_scope_is_held_by_none()
    {
        var north = Area(1);

        Entities.Create<Guard>();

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

    /// <summary>The shape arrives whole, the same as an unscoped create.</summary>
    [Fact]
    public void An_entity_created_in_a_scope_still_carries_its_whole_shape()
    {
        var guard = Entities.Create<Guard>(Area(1));

        guard.Route = 4;
        guard.Hp = 9f;

        Assert.Equal(4, guard.Route);
        Assert.Equal(9f, guard.Hp);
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

        foreach (var (health, patrol) in Entities.Query<Health, Patrol>().InScope(north).Entities())
        {
            routes += patrol.Route;
            _ = health.Hp;
        }

        Assert.Equal(3, routes);
    }

    [Fact]
    public void A_scoped_multi_shape_query_still_needs_every_shape()
    {
        var north = Area(1);

        Spawn<Guard>(north);
        Spawn<Critter>(north);

        var count = 0;

        foreach (var (_, _) in Entities.Query<Health, Patrol>().InScope(north).Entities())
            count++;

        Assert.Equal(1, count);
    }

    [Fact]
    public void A_default_multi_shape_scoped_query_visits_nothing()
    {
        var count = 0;

        var query = Entities.Query<Health, Patrol>().InScope(default);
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
        var first = Spawn<Guard>(north);
        var second = Spawn<Guard>(north);
        var visited = 0;

        foreach (var (health, _) in Entities.Query<Health, Patrol>().InScope(north).Entities())
        {
            Assert.True(Entities.Delete(health));
            Assert.True(Store.GetEntityByRawEntity(EntityHandle.Of(health).RawEntity).IsNull);

            visited++;
        }

        Assert.Equal(2, visited);
        Assert.True(Store.GetEntityByRawEntity(EntityHandle.Of(first).RawEntity).IsNull);
        Assert.True(Store.GetEntityByRawEntity(EntityHandle.Of(second).RawEntity).IsNull);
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

        var total = 0;

        foreach (var _ in Entities.Query<Guard>().InScope(north).Entities())
            total++;

        Assert.Equal(4, total);
    }
}
