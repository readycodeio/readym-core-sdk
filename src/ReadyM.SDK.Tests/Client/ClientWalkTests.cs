using ReadyM.SDK.Archetypes;
using ReadyM.SDK.Chunks;
using ReadyM.SDK.Entities;
using ReadyM.SDK.Tests.Client.Fixtures;

namespace ReadyM.SDK.Tests.Client;

/// <summary>
/// How the two walks leave things when a loop ends early or fails: a walk by view closes the query scope it opened and
/// hands its buffer back, and a walk by entity, which opens none, hands its buffer back. Also what a walk by entity
/// visits when its body changes the world.
/// </summary>
public class ClientWalkTests : ClientSdkTest
{
    /// <summary>A chunk source whose collect fails, and whose scope is the client's own.</summary>
    private sealed class FailingSource(IEntityApi api) : IChunkSource
    {
        public ChunkBuffer Collect(ComponentSet components) => throw new InvalidOperationException("collect failed");

        public EntityHandle Prototype => default;

        public void EnterQuery() => api.EnterQuery();

        public void LeaveQuery() => api.LeaveQuery();
    }

    /// <summary>The buffer at the head of the pool, put straight back: a loop that returns its buffer leaves it there.</summary>
    private static ChunkBuffer HeadOfChunkPool()
    {
        var head = ChunkBuffer.Rent(1);
        head.Return();
        return head;
    }

    private static EntityBuffer HeadOfEntityPool()
    {
        var head = EntityBuffer.Rent();
        head.Return();
        return head;
    }

    private static void AssertHeadOfChunkPool(ChunkBuffer expected)
    {
        var head = ChunkBuffer.Rent(1);
        head.Return();
        Assert.Same(expected, head);
    }

    private static void AssertHeadOfEntityPool(EntityBuffer expected)
    {
        var head = EntityBuffer.Rent();
        head.Return();
        Assert.Same(expected, head);
    }

    /// <summary>
    /// The enumerator is made before the loop's try, so a collect that fails must not have opened the scope: if it had,
    /// nothing would close it, and every later create would be refused.
    /// </summary>
    [Fact]
    public void A_collect_that_throws_leaves_no_scope_open()
    {
        Assert.Throws<InvalidOperationException>(() =>
        {
            foreach (var _ in new ChunkQuery<MonsterView>(new FailingSource(Api)))
            {
            }
        });

        SpawnMonster();
        Assert.Equal(1, Count(Entities.Query<Monster>()));
    }

    [Fact]
    public void Breaking_out_of_a_view_loop_closes_its_scope_and_returns_its_buffer()
    {
        SpawnMonster();
        SpawnMonster();
        var head = HeadOfChunkPool();

        foreach (var monster in Entities.Query<Monster>())
        {
            Assert.True(monster.Handle.IsAlive());
            break;
        }

        AssertHeadOfChunkPool(head);
        SpawnMonster();
    }

    [Fact]
    public void An_exception_out_of_a_view_loop_closes_its_scope_and_returns_its_buffer()
    {
        SpawnMonster();
        var head = HeadOfChunkPool();

        Assert.Throws<InvalidOperationException>(() =>
        {
            foreach (var _ in Entities.Query<Monster>())
                throw new InvalidOperationException("body failed");
        });

        AssertHeadOfChunkPool(head);
        SpawnMonster();
    }

    [Fact]
    public void Breaking_out_of_an_entity_walk_returns_its_buffer()
    {
        SpawnMonster();
        SpawnMonster();
        var head = HeadOfEntityPool();

        foreach (var monster in Entities.Query<Monster>().Entities())
        {
            Assert.True(monster.IsValid);
            break;
        }

        AssertHeadOfEntityPool(head);
    }

    /// <summary>Inside a view loop, so the view's scope is the one to stay balanced when the exception passes through both.</summary>
    [Fact]
    public void An_exception_out_of_an_entity_walk_in_a_view_loop_returns_both_buffers_and_closes_the_scope()
    {
        SpawnMonster();
        var chunks = HeadOfChunkPool();
        var entities = HeadOfEntityPool();

        Assert.Throws<InvalidOperationException>(() =>
        {
            foreach (var health in Entities.Query<Health>())
            foreach (var monster in Entities.Query<Monster>().Entities())
                throw new InvalidOperationException("body failed");
        });

        AssertHeadOfChunkPool(chunks);
        AssertHeadOfEntityPool(entities);
        SpawnMonster();
    }

    // -- what a walk by entity visits -----------------------------------------------------------------------------

    /// <summary>Two walks by entity over the same query, one inside the other, each with a buffer of its own.</summary>
    [Fact]
    public void Nested_entity_walks_over_the_same_query_each_visit_every_entity()
    {
        SpawnMonster();
        SpawnMonster();
        SpawnMonster();

        var pairs = 0;

        foreach (var outer in Entities.Query<Monster>().Entities())
        foreach (var inner in Entities.Query<Monster>().Entities())
            pairs += outer.IsValid && inner.IsValid ? 1 : 0;

        Assert.Equal(9, pairs);
    }

    /// <summary>What the inner walk deletes, the outer one then skips.</summary>
    [Fact]
    public void What_a_nested_entity_walk_deletes_the_outer_one_skips()
    {
        SpawnMonster();
        SpawnMonster();
        SpawnMonster();

        var outer = 0;

        foreach (var kept in Entities.Query<Monster>().Entities())
        {
            outer++;

            foreach (var other in Entities.Query<Monster>().Entities())
                if (EntityHandle.Of(other) != EntityHandle.Of(kept))
                    Entities.Delete(other);
        }

        Assert.Equal(1, outer);
    }

    /// <summary>
    /// The walk holds ids with their revisions: an entity deleted ahead of it and one created on the same id are told
    /// apart, so the new one is not visited as the old.
    /// </summary>
    [Fact]
    public void An_id_reused_after_a_delete_ahead_of_the_walk_is_not_visited()
    {
        var first = SpawnMonster(level: 1);
        var second = SpawnMonster(level: 2);
        var visited = new List<int>();
        var reused = false;

        foreach (var monster in Entities.Query<Monster>().Entities())
        {
            visited.Add(monster.Level);

            if (visited.Count > 1)
                continue;

            var other = EntityHandle.Of(monster) == EntityHandle.Of(first) ? second : first;
            var id = EntityHandle.Of(other).RawEntity.Id;

            Entities.Delete(other);

            var replacement = SpawnMonster(level: 3);

            reused = EntityHandle.Of(replacement).RawEntity.Id == id;
        }

        Assert.True(reused, "the store did not hand the deleted id out again, so this checks nothing");
        Assert.Single(visited);
    }
}
