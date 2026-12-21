using ReadyM.Api.Idents;
using ReadyM.SDK.Archetypes;
using ReadyM.SDK.Chunks;
using ReadyM.SDK.Entities;
using ReadyM.SDK.Tests.Server.Fixtures;

namespace ReadyM.SDK.Tests.Server;

/// <summary>
/// How the two walks leave things on the server when a loop ends early or fails, and what a walk by entity visits when
/// its body changes the world. The client's are in <c>ClientWalkTests</c>.
/// </summary>
public class ServerWalkTests : ServerSdkTest
{
    /// <summary>A chunk source whose collect fails, the way resolving an unknown component's id does, with the server's scope.</summary>
    private sealed class FailingSource(IEntityApi api) : IChunkSource
    {
        public ChunkBuffer Collect(ComponentSet components) => throw new InvalidOperationException("collect failed");

        public EntityHandle Prototype => default;

        public void EnterQuery() => api.EnterQuery();

        public void LeaveQuery() => api.LeaveQuery();
    }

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

    [Fact]
    public void A_collect_that_throws_leaves_no_scope_open()
    {
        Assert.Throws<InvalidOperationException>(() =>
        {
            foreach (var _ in new ChunkQuery<NpcView>(new FailingSource(Api)))
            {
            }
        });

        // Through the SDK, which refuses a create while a scope is open; Spawn goes to the relay directly.
        Entities.Create<Npc>();
        Assert.Equal(1, CountIdentities(Entities.Query<Npc>()));
    }

    [Fact]
    public void Breaking_out_of_a_view_loop_closes_its_scope_and_returns_its_buffer()
    {
        Spawn<Npc>();
        Spawn<Npc>();
        var head = HeadOfChunkPool();

        foreach (var npc in Entities.Query<Npc>())
        {
            Assert.True(npc.Handle.IsAlive());
            break;
        }

        AssertHeadOfChunkPool(head);
        Entities.Create<Npc>();
    }

    [Fact]
    public void An_exception_out_of_a_view_loop_closes_its_scope_and_returns_its_buffer()
    {
        Spawn<Npc>();
        var head = HeadOfChunkPool();

        Assert.Throws<InvalidOperationException>(() =>
        {
            foreach (var _ in Entities.Query<Npc>())
                throw new InvalidOperationException("body failed");
        });

        AssertHeadOfChunkPool(head);
        Entities.Create<Npc>();
    }

    [Fact]
    public void Breaking_out_of_an_entity_walk_returns_its_buffer()
    {
        Spawn<Npc>();
        Spawn<Npc>();
        var head = HeadOfEntityPool();

        foreach (var npc in Entities.Query<Npc>().Entities())
        {
            Assert.True(npc.IsValid);
            break;
        }

        AssertHeadOfEntityPool(head);
    }

    [Fact]
    public void An_exception_out_of_an_entity_walk_in_a_view_loop_returns_both_buffers_and_closes_the_scope()
    {
        Spawn<Npc>();
        var chunks = HeadOfChunkPool();
        var entities = HeadOfEntityPool();

        Assert.Throws<InvalidOperationException>(() =>
        {
            foreach (var position in Entities.Query<Position>())
            foreach (var npc in Entities.Query<Npc>().Entities())
                throw new InvalidOperationException("body failed");
        });

        AssertHeadOfChunkPool(chunks);
        AssertHeadOfEntityPool(entities);
        Entities.Create<Npc>();
    }

    // -- what a walk by entity visits -----------------------------------------------------------------------------

    [Fact]
    public void Nested_entity_walks_over_the_same_query_each_visit_every_entity()
    {
        Spawn<Npc>();
        Spawn<Npc>();
        Spawn<Npc>();

        var pairs = 0;

        foreach (var outer in Entities.Query<Npc>().Entities())
        foreach (var inner in Entities.Query<Npc>().Entities())
            pairs += outer.IsValid && inner.IsValid ? 1 : 0;

        Assert.Equal(9, pairs);
    }

    [Fact]
    public void What_a_nested_entity_walk_deletes_the_outer_one_skips()
    {
        Spawn<Npc>();
        Spawn<Npc>();
        Spawn<Npc>();

        var outer = 0;

        foreach (var kept in Entities.Query<Npc>().Entities())
        {
            outer++;

            foreach (var other in Entities.Query<Npc>().Entities())
                if (EntityHandle.Of(other) != EntityHandle.Of(kept))
                    Entities.Delete(other);
        }

        Assert.Equal(1, outer);
    }

    /// <summary>
    /// The relay hands a deleted entity's id out again under a new revision; the walk holds the old revision, so the
    /// entity now on that id is not visited as the old one.
    /// </summary>
    [Fact]
    public void An_id_reused_after_a_delete_ahead_of_the_walk_is_not_visited()
    {
        var first = Spawn<Npc>();
        var second = Spawn<Npc>();
        var visited = 0;
        Friflo.Engine.ECS.RawEntity reused = default;

        foreach (var npc in Entities.Query<Npc>().Entities())
        {
            visited++;

            if (visited > 1)
                continue;

            var other = IdentityOf(npc).Equals(IdentityOf(first)) ? IdentityOf(second) : IdentityOf(first);

            // Deleted under the walk by something other than the body, the relay, which then reuses the id.
            Relay.Kill(other);
            reused = Relay.Recycle(other);

            Assert.Equal(other.Id, reused.Id);
            Assert.NotEqual(other.Revision, reused.Revision);
        }

        Assert.Equal(1, visited);
        Assert.True(Wrap<Npc>(reused).IsValid);
    }

    /// <summary>A walk by entity over a dimension: a delete in it is immediate, and one ahead of the walk is skipped.</summary>
    [Fact]
    public void A_dimension_walk_deletes_at_once_and_skips_what_it_deleted_ahead()
    {
        var instance = new DimensionId(1);
        var north = Spawn<TestArea>();
        var guards = new[] { Entities.Create<Guard>(north), Entities.Create<Guard>(north), Entities.Create<Guard>(north) };

        Relay.SetDimension(IdentityOf(north), instance);

        foreach (var guard in guards)
            Relay.SetDimension(IdentityOf(guard), instance);

        Relay.ResetCounters();

        var visited = 0;

        foreach (var guard in Entities.Query<Guard>().InDimension(instance).Entities())
        {
            visited++;

            foreach (var other in guards)
                if (EntityHandle.Of(other) != EntityHandle.Of(guard))
                    Entities.Delete(other);

            Assert.Equal(2, Relay.DeleteCalls);
        }

        Assert.Equal(1, visited);
        Assert.Equal(1, CountIdentities(Entities.Query<Guard>()));
    }
}
