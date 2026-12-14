using Friflo.Engine.ECS;
using Microsoft.Extensions.Logging.Abstractions;
using ReadyM.Api.ECS.Registry;
using ReadyM.Api.ECS.Worlds;
using ReadyM.Api.Idents;
using Xunit;

namespace ReadyM.Api.Tests;

/// <summary>
/// Store hands out archetype ids once, as its constructor ends: replicated archetypes first, then local ones, each by
/// ordinal name. Before that an archetype has only its name.
/// </summary>
public sealed class ArchetypeIdTests
{
    private struct PlainComponent : IComponent
    {
        public int Value;
    }

    private struct OtherComponent : IComponent
    {
        public int Value;
    }

    private sealed class Registration(Action<IArchetypeRegistry> configure) : IArchetypeRegistration
    {
        public void Register(IArchetypeRegistry registry) => configure(registry);
    }

    private sealed class CountingFilter : IArchetypeBuilderCallback
    {
        public void AcceptComponentType<T>(ArchetypeBuilder builder) where T : struct, IComponent { }

        public void AcceptComponentType<T>(ArchetypeBuilder builder, T defaultValue) where T : struct, IComponent { }

        public void AcceptStrideComponent(ArchetypeBuilder builder, int structIndex, int stride) { }

        public void AcceptTag<T>(ArchetypeBuilder builder) where T : struct, ITag { }

        public void AcceptTags(ArchetypeBuilder builder, in Tags tags) { }
    }

    private static readonly ArchetypeName A = new("A");
    private static readonly ArchetypeName B = new("B");
    private static readonly ArchetypeName C = new("C");
    private static readonly ArchetypeName Z = new("Z");

    private static Store Build(params Action<IArchetypeRegistry>[] registrations)
    {
        var store = new Store(new EntityStore(), NullLogger.Instance,
            registrations.Select(configure => new Registration(configure)).ToArray());
        store.SetThread(Thread.CurrentThread);
        return store;
    }

    private static ArchetypeBuilder Plain() => new ArchetypeBuilder().Add<PlainComponent>();

    [Fact]
    public void The_same_archetypes_registered_in_another_order_get_the_same_ids()
    {
        var forward = Build(r => r.RegisterArchetype(A, Plain()), r => r.RegisterArchetype(B, Plain()),
            r => r.RegisterArchetype(C, Plain()));
        var backward = Build(r => r.RegisterArchetype(C, Plain()), r => r.RegisterArchetype(B, Plain()),
            r => r.RegisterArchetype(A, Plain()));

        foreach (var name in new[] { A, B, C })
            Assert.Equal(forward.GetArchetypeId(name), backward.GetArchetypeId(name));
    }

    [Fact]
    public void Replicated_archetypes_take_the_lower_ids()
    {
        var store = Build(
            r => r.RegisterArchetype(A, Plain().Unreplicated()),
            r => r.RegisterArchetype(Z, Plain()));

        Assert.Equal(new ArchetypeId(0), store.GetArchetypeId(Z));
        Assert.Equal(new ArchetypeId(1), store.GetArchetypeId(A));
    }

    [Fact]
    public void Adding_an_archetype_renames_none()
    {
        var before = Build(r => r.RegisterArchetype(A, Plain()), r => r.RegisterArchetype(C, Plain()));
        var after = Build(r => r.RegisterArchetype(A, Plain()), r => r.RegisterArchetype(C, Plain()),
            r => r.RegisterArchetype(B, Plain()));

        foreach (var name in new[] { A, C })
        {
            Assert.True(after.TryGetArchetypeId(name, out var id));
            Assert.True(after.TryGetName(id, out var named));
            Assert.Equal(name, named);
            Assert.True(before.TryGetArchetypeId(name, out _));
        }
    }

    [Fact]
    public void Registering_a_name_twice_throws_naming_it()
    {
        var refused = Assert.Throws<InvalidOperationException>(() =>
            Build(r => r.RegisterArchetype(A, Plain()), r => r.RegisterArchetype(A, Plain())));

        Assert.Contains("'A'", refused.Message);
    }

    [Fact]
    public void A_modification_registered_before_its_archetype_lands_on_it()
    {
        var store = Build(
            r => r.ModifyArchetype(A, builder => builder.Add<OtherComponent>()),
            r => r.RegisterArchetype(A, Plain()));

        var entity = store.CreateEntity(store.GetArchetypeId(A));

        Assert.True(entity.HasComponent<OtherComponent>());
    }

    [Fact]
    public void Modifying_an_unknown_name_throws_naming_it()
    {
        var refused = Assert.Throws<InvalidOperationException>(() =>
            Build(r => r.ModifyArchetype(new ArchetypeName("Ghost"), builder => builder.Add<OtherComponent>())));

        Assert.Contains("'Ghost'", refused.Message);
    }

    [Fact]
    public void An_unknown_name_throws_naming_it()
    {
        var store = Build(r => r.RegisterArchetype(A, Plain()));

        var refused = Assert.Throws<InvalidOperationException>(() => store.GetArchetypeId(new ArchetypeName("Ghost")));

        Assert.Contains("'Ghost'", refused.Message);
    }

    [Fact]
    public void A_lookup_before_the_seal_throws()
    {
        var refused = Assert.Throws<InvalidOperationException>(() => Build(r =>
        {
            r.RegisterArchetype(A, Plain());
            ((IArchetypeNames)r).GetArchetypeId(A);
        }));

        Assert.Contains("'A'", refused.Message);
    }

    [Fact]
    public void Registering_or_adding_a_filter_after_the_seal_throws()
    {
        IArchetypeRegistry store = Build(r => r.RegisterArchetype(A, Plain()));

        Assert.Throws<InvalidOperationException>(() => store.RegisterArchetype(B, Plain()));
        Assert.Throws<InvalidOperationException>(() => store.ModifyArchetype(A, builder => builder.Add<OtherComponent>()));
        Assert.Throws<InvalidOperationException>(() => store.RegisterFilter(new CountingFilter()));
    }

    // FixMe(2026-10-18-twins-archetypes): the late path registers after the seal. It goes with the late path.
    [Fact]
    public void The_late_path_takes_the_ids_after_the_sealed_ones()
    {
        var store = Build(r => r.RegisterArchetype(A, Plain()), r => r.RegisterArchetype(B, Plain()));

        var late = store.RegisterArchetypeLateFixMe(C, Plain());
        var unnamed = store.RegisterArchetypeLateFixMe(null, Plain());

        Assert.Equal(new ArchetypeId(2), late);
        Assert.Equal(new ArchetypeId(3), unnamed);
        Assert.Equal(late, store.GetArchetypeId(C));
        Assert.False(store.TryGetName(unnamed, out _));
    }
}
