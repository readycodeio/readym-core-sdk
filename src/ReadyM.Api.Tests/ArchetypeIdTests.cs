using System.Runtime.InteropServices;
using Friflo.Engine.ECS;
using Microsoft.Extensions.Logging.Abstractions;
using ReadyM.Api.ECS.Registry;
using ReadyM.Api.ECS.Worlds;
using ReadyM.Api.Idents;
using ReadyM.Native.Container;
using Xunit;

namespace ReadyM.Api.Tests;

/// <summary>
/// ArchetypeRegistry hands out archetype ids once, as its constructor ends: replicated archetypes first, then local ones, each by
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

    private struct MarkerComponent : IComponent;

    private struct GameTag : ITag;

    private struct ShapeTag : ITag;

    private sealed class Registration(Action<IArchetypeRegistry> configure) : IArchetypeRegistration
    {
        public void Register(IArchetypeRegistry registry) => configure(registry);
    }

    private sealed class ShapeBindings(params (string Shape, ArchetypeName Archetype)[] bindings) : IArchetypeShapeBindings
    {
        public IEnumerable<(string Shape, ArchetypeName Archetype)> Bindings => bindings;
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

    private static ArchetypeRegistry Build(params Action<IArchetypeRegistry>[] registrations) => Build([], registrations);

    private static ArchetypeRegistry Build(IArchetypeShapeBindings[] bindings, params Action<IArchetypeRegistry>[] registrations)
    {
        var archetypes = new ArchetypeRegistry(new EntityStore(), NullLogger.Instance,
            registrations.Select(configure => new Registration(configure)).ToArray(), bindings);
        archetypes.SetThread(Thread.CurrentThread);
        return archetypes;
    }

    private static ArchetypeBuilder Plain() => new ArchetypeBuilder().Add<PlainComponent>();

    [Fact]
    public void The_same_archetypes_registered_in_another_order_get_the_same_ids()
    {
        using var forward = Build(r => r.RegisterArchetype(A, Plain()), r => r.RegisterArchetype(B, Plain()),
            r => r.RegisterArchetype(C, Plain()));
        using var backward = Build(r => r.RegisterArchetype(C, Plain()), r => r.RegisterArchetype(B, Plain()),
            r => r.RegisterArchetype(A, Plain()));

        foreach (var name in new[] { A, B, C })
            Assert.Equal(forward.GetArchetypeId(name), backward.GetArchetypeId(name));
    }

    [Fact]
    public void Replicated_archetypes_take_the_lower_ids()
    {
        using var archetypes = Build(
            r => r.RegisterArchetype(A, Plain().Unreplicated()),
            r => r.RegisterArchetype(Z, Plain()));

        Assert.Equal(new ArchetypeId(0), archetypes.GetArchetypeId(Z));
        Assert.Equal(new ArchetypeId(1), archetypes.GetArchetypeId(A));
    }

    [Fact]
    public void Adding_an_archetype_renames_none()
    {
        using var before = Build(r => r.RegisterArchetype(A, Plain()), r => r.RegisterArchetype(C, Plain()));
        using var after = Build(r => r.RegisterArchetype(A, Plain()), r => r.RegisterArchetype(C, Plain()),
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
        using var archetypes = Build(
            r => r.ModifyArchetype(A, builder => builder.Add<OtherComponent>()),
            r => r.RegisterArchetype(A, Plain()));

        var entity = archetypes.CreateEntity(archetypes.GetArchetypeId(A));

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
        using var archetypes = Build(r => r.RegisterArchetype(A, Plain()));

        var refused = Assert.Throws<InvalidOperationException>(() => archetypes.GetArchetypeId(new ArchetypeName("Ghost")));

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
        using var built = Build(r => r.RegisterArchetype(A, Plain()));
        IArchetypeRegistry registry = built;

        Assert.Throws<InvalidOperationException>(() => registry.RegisterArchetype(B, Plain()));
        Assert.Throws<InvalidOperationException>(() => registry.ModifyArchetype(A, builder => builder.Add<OtherComponent>()));
        Assert.Throws<InvalidOperationException>(() => registry.RegisterFilter(new CountingFilter()));
    }

    [Fact]
    public void A_bound_shape_and_an_extension_of_it_land_on_the_game_archetype_whose_id_its_name_resolves_to()
    {
        var shape = new ArchetypeName("My.Shape");

        using var archetypes = Build([new ShapeBindings(("My.Shape", A))],
            r => r.RegisterArchetype(A, Plain().AddTag<GameTag>()),
            r => r.RegisterArchetype(shape, new ArchetypeBuilder().Add<PlainComponent>().Add<MarkerComponent>().AddTag<ShapeTag>()),
            r => r.ModifyArchetype(shape, builder => builder.Add<OtherComponent>()));

        Assert.Equal(archetypes.GetArchetypeId(A), archetypes.GetArchetypeId(shape));
        var entity = archetypes.CreateEntity(archetypes.GetArchetypeId(shape));

        Assert.True(entity.HasComponent<PlainComponent>());
        Assert.True(entity.HasComponent<MarkerComponent>());
        Assert.True(entity.HasComponent<OtherComponent>());
        Assert.True(entity.Tags.Has<GameTag>());
        Assert.True(entity.Tags.Has<ShapeTag>());
        Assert.True(archetypes.TryGetName(archetypes.GetArchetypeId(shape), out var named));
        Assert.Equal(A, named);
    }

    [Fact]
    public void A_bound_shape_keeps_the_game_archetype_replicated_flag()
    {
        var shape = new ArchetypeName("My.Shape");

        using var archetypes = Build([new ShapeBindings(("My.Shape", A))],
            r => r.RegisterArchetype(A, Plain().Unreplicated()),
            r => r.RegisterArchetype(shape, Plain()));

        Assert.False(archetypes.IsReplicated(archetypes.GetArchetypeId(shape)));
    }

    [Fact]
    public void A_shape_bound_to_an_unknown_archetype_throws_naming_both()
    {
        var refused = Assert.Throws<InvalidOperationException>(() =>
            Build([new ShapeBindings(("My.Shape", new ArchetypeName("Ghost")))], r => r.RegisterArchetype(A, Plain())));

        Assert.Contains("'My.Shape'", refused.Message);
        Assert.Contains("'Ghost'", refused.Message);
    }

    [Fact]
    public unsafe void Each_pinned_lookup_answers_as_its_Try_lookup_and_a_miss_as_0()
    {
        using var archetypes = Build(r => r.RegisterArchetype(A, Plain()), r => r.RegisterArchetype(B, Plain().Unreplicated()));

        var (tryGetArchetypeIdPointer, tryGetNamePointer) = archetypes.CreateNativeBinding();
        var tryGetArchetypeId = Marshal.GetDelegateForFunctionPointer<TryGetArchetypeIdDelegate>(tryGetArchetypeIdPointer);
        var tryGetName = Marshal.GetDelegateForFunctionPointer<TryGetNameDelegate>(tryGetNamePointer);

        ArchetypeId id;
        Assert.Equal(1, tryGetArchetypeId(new NativeString256("B", false), &id));
        Assert.Equal(archetypes.GetArchetypeId(B), id);
        Assert.Equal(0, tryGetArchetypeId(new NativeString256("Ghost", false), &id));

        NativeString256 name;
        Assert.Equal(1, tryGetName(archetypes.GetArchetypeId(A), &name));
        Assert.Equal("A", name.ToString());
        Assert.Equal(0, tryGetName(new ArchetypeId(7), &name));
    }

    [Fact]
    public void Pinning_the_lookups_after_Dispose_throws()
    {
        var archetypes = Build(r => r.RegisterArchetype(A, Plain()));
        archetypes.Dispose();
        archetypes.Dispose();

        Assert.Throws<ObjectDisposedException>(() => archetypes.CreateNativeBinding());
    }

    [Fact]
    public void MergeInto_adds_only_what_the_target_lacks_and_every_tag()
    {
        var target = new ArchetypeBuilder().Add(new PlainComponent { Value = 5 }).AddTag<GameTag>();

        new ArchetypeBuilder().Add<PlainComponent>().Add<MarkerComponent>().AddTag<ShapeTag>().MergeInto(target);

        using var archetypes = Build(r => r.RegisterArchetype(A, target));
        var entity = archetypes.CreateEntity(archetypes.GetArchetypeId(A));

        Assert.Equal(5, entity.GetComponent<PlainComponent>().Value);
        Assert.True(entity.HasComponent<MarkerComponent>());
        Assert.True(entity.Tags.Has<GameTag>());
        Assert.True(entity.Tags.Has<ShapeTag>());
    }

    [Fact]
    public void AddTag_by_type_puts_the_tag_on_the_archetype()
    {
        using var archetypes = Build(r => r.RegisterArchetype(A, Plain().AddTag(typeof(ShapeTag))));

        Assert.True(archetypes.CreateEntity(archetypes.GetArchetypeId(A)).Tags.Has<ShapeTag>());
    }
}
