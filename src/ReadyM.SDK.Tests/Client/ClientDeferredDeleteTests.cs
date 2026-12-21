using ReadyM.SDK.Entities;
using ReadyM.SDK.Exceptions;
using ReadyM.SDK.Tests.Client.Fixtures;

namespace ReadyM.SDK.Tests.Client;

/// <summary>
/// Deleting from inside a walk by view on the client, which has to behave as the server's does, and from inside a walk
/// by entity, which does not wait.
/// </summary>
/// <remarks>
/// The client holds entity ids for the length of a loop rather than chunk addresses, so a delete
/// mid-loop would leave the loop walking ids whose revision has moved on. Same rule, same shape: the
/// removal waits for the loop, the entity counts as gone straight away.
/// </remarks>
public class ClientDeferredDeleteTests : ClientSdkTest
{
    private void SpawnMonsters(int count)
    {
        for (var i = 0; i < count; i++)
            SpawnMonster(level: i);
    }

    [Fact]
    public void A_delete_outside_a_query_happens_at_once()
    {
        var monster = SpawnMonster();

        Assert.True(Entities.Delete(monster));
        Assert.False(monster.IsValid);
        Assert.Equal(0, Count(Entities.Query<Monster>()));
    }

    [Fact]
    public void A_delete_inside_a_query_lands_only_once_the_loop_ends()
    {
        SpawnMonsters(4);

        foreach (var monster in Entities.Query<Monster>())
        {
            Entities.Delete(monster);

            // Still here as far as the store is concerned: the loop is walking it.
            Assert.False(Store.GetEntityByRawEntity(monster.Handle.RawEntity).IsNull);
        }

        Assert.Equal(0, Count(Entities.Query<Monster>()));
    }

    [Fact]
    public void An_entity_deleted_earlier_in_the_body_throws_when_used_again()
    {
        SpawnMonsters(1);

        foreach (var monster in Entities.Query<Monster>())
        {
            var handle = monster.Handle;

            Entities.Delete(monster);

            Assert.False(handle.IsAlive());
            Assert.Throws<InvalidEntityException>(() => handle.GetComponent<HealthComponent>());
            Assert.Throws<InvalidEntityException>(() => handle.Is<Monster>());
        }
    }

    [Fact]
    public void An_archetype_of_a_deleted_entity_throws_when_read_again()
    {
        var spawned = SpawnMonster();

        foreach (var monster in Entities.Query<Monster>())
        {
            Entities.Delete(monster);

            Assert.False(spawned.IsValid);
            Assert.Throws<InvalidEntityException>(() => spawned.Hp);
        }
    }

    [Fact]
    public void Asking_twice_for_the_same_entity_deletes_it_once()
    {
        SpawnMonsters(1);

        foreach (var monster in Entities.Query<Monster>())
        {
            Assert.True(Entities.Delete(monster));
            Assert.False(Entities.Delete(monster));
        }

        Assert.Equal(0, Count(Entities.Query<Monster>()));
    }

    [Fact]
    public void A_nested_query_holds_the_delete_until_the_outer_one_ends()
    {
        SpawnMonsters(2);

        foreach (var monster in Entities.Query<Monster>())
        {
            foreach (var health in Entities.Query<Health>())
                Entities.Delete(health);

            Assert.False(Store.GetEntityByRawEntity(monster.Handle.RawEntity).IsNull);
        }

        Assert.Equal(0, Count(Entities.Query<Monster>()));
    }

    [Fact]
    public void What_a_query_deleted_is_gone_from_the_next_one()
    {
        SpawnMonsters(5);

        foreach (var monster in Entities.Query<Monster>())
            if (monster.Level % 2 == 0)
                Entities.Delete(monster);

        var levels = 0;

        foreach (var monster in Entities.Query<Monster>())
            levels += monster.Level;

        Assert.Equal(4, levels);
    }

    // -- the walk by entity: no query scope ---------------------------------------------------------

    /// <summary>A walk by entity opens no query scope, so a delete in its body leaves the store at once.</summary>
    [Fact]
    public void A_delete_inside_an_entity_walk_happens_at_once()
    {
        SpawnMonsters(3);

        var deleted = 0;

        foreach (var monster in Entities.Query<Monster>().Entities())
        {
            Assert.True(Entities.Delete(monster));
            deleted++;

            Assert.True(Store.GetEntityByRawEntity(EntityHandle.Of(monster).RawEntity).IsNull);
            Assert.False(monster.IsValid);
        }

        Assert.Equal(3, deleted);
        Assert.Equal(0, Count(Entities.Query<Monster>()));
    }

    /// <summary>
    /// The ids are collected when the loop starts, so one deleted before the walk reaches it is skipped rather than
    /// handed over dead.
    /// </summary>
    [Fact]
    public void An_entity_walk_skips_an_entity_deleted_ahead_of_it()
    {
        var monsters = new[] { SpawnMonster(), SpawnMonster(), SpawnMonster() };
        var visited = 0;

        foreach (var monster in Entities.Query<Monster>().Entities())
        {
            visited++;

            foreach (var other in monsters)
                if (EntityHandle.Of(other) != EntityHandle.Of(monster))
                    Entities.Delete(other);
        }

        Assert.Equal(1, visited);
    }

    /// <summary>Every shape of a tuple is the one entity, so a tuple is skipped whole.</summary>
    [Fact]
    public void A_multi_shape_entity_walk_skips_an_entity_deleted_ahead_of_it()
    {
        var monsters = new[] { SpawnMonster(), SpawnMonster(), SpawnMonster() };
        var visited = 0;

        foreach (var (monster, health) in Entities.Query<Monster, Health>().Entities())
        {
            visited++;

            Assert.True(monster.IsValid);
            Assert.True(EntityHandle.Of(health).IsAlive());

            foreach (var other in monsters)
                if (EntityHandle.Of(other) != EntityHandle.Of(monster))
                    Entities.Delete(other);
        }

        Assert.Equal(1, visited);
    }

    /// <summary>Creating inside a walk by entity is allowed, and the new entity is not visited.</summary>
    [Fact]
    public void Creating_inside_an_entity_walk_is_allowed_and_not_visited()
    {
        SpawnMonsters(2);

        var visited = 0;

        foreach (var _ in Entities.Query<Monster>().Entities())
        {
            visited++;
            SpawnMonster();
        }

        Assert.Equal(2, visited);
        Assert.Equal(4, Count(Entities.Query<Monster>()));
    }

    /// <summary>
    /// A walk by entity inside a walk by view is still inside the view's scope: creating is refused there, and a delete
    /// is held until the view loop ends.
    /// </summary>
    [Fact]
    public void An_entity_walk_inside_a_view_loop_keeps_the_view_loops_rules()
    {
        SpawnMonsters(2);

        foreach (var health in Entities.Query<Health>())
        {
            foreach (var monster in Entities.Query<Monster>().Entities())
            {
                Assert.Throws<StructuralChangeInQueryException>(() => SpawnMonster());
                Entities.Delete(monster);
            }

            Assert.False(Store.GetEntityByRawEntity(health.Handle.RawEntity).IsNull);
        }

        Assert.Equal(0, Count(Entities.Query<Monster>()));
    }

    /// <summary>A walk by view inside a walk by entity opens its scope as usual, and closes it again.</summary>
    [Fact]
    public void A_view_loop_inside_an_entity_walk_opens_its_scope()
    {
        SpawnMonsters(1);

        foreach (var outer in Entities.Query<Monster>().Entities())
        {
            Assert.True(outer.IsValid);

            foreach (var health in Entities.Query<Health>())
            {
                Assert.True(health.Handle.IsAlive());
                Assert.Throws<StructuralChangeInQueryException>(() => SpawnMonster());
            }

            SpawnMonster();
        }

        Assert.Equal(2, Count(Entities.Query<Monster>()));
    }
}
