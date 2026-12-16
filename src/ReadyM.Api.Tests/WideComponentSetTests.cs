using System.Reflection;
using Friflo.Engine.ECS;
using ReadyM.Api.ECS.Worlds;

namespace ReadyM.Api.Tests;

/// <summary>
/// A schema holds 511 component types. The probe components below put this assembly's schema past 255, where a set of
/// component types was once out of bits and an index stored in a byte wrapped around.
/// </summary>
public class WideComponentSetTests
{
    private static readonly EntitySchema Schema = EntityStore.GetEntitySchema();

    // Every probe past struct index 255, the highest first.
    private static readonly Type[] HighProbes = typeof(WideComponentSetTests).Assembly.GetTypes()
        .Where(t => t.IsValueType && typeof(IWideProbe).IsAssignableFrom(t) && IndexOf(t) > 255)
        .OrderByDescending(IndexOf).ToArray();

    private static int IndexOf(Type type) => Schema.ComponentTypeByType[type].StructIndex;

    [Fact]
    public void TheSchemaIsPastTheOldLimitAndWithinTheNewOne()
    {
        Assert.InRange(ArchetypeRegistry.ComponentTypeCount, 256, ArchetypeRegistry.MaxComponentTypes);
        Assert.Equal(511, ArchetypeRegistry.MaxComponentTypes);
        Assert.True(HighProbes.Length >= 2, "Two probes past index 255 are what the tests below work with");
    }

    [Fact]
    public void AComponentPastIndex255IsItsOwnType()
    {
        foreach (var probe in HighProbes) Run(nameof(IsItsOwnType), probe);
    }

    [Fact]
    public void AnEntityCarriesEveryHighComponentAtOnce()
    {
        var store = new EntityStore();
        var entity = store.CreateEntity();
        foreach (var probe in HighProbes) Run(nameof(Add), probe, entity, IndexOf(probe));

        Assert.Equal(HighProbes.Length, entity.Archetype.ComponentTypes.Count);
        foreach (var probe in HighProbes) Assert.Equal(IndexOf(probe), (int)Run(nameof(Read), probe, entity)!);
        Assert.Equal(HighProbes.Select(IndexOf).OrderBy(i => i), entity.Archetype.ComponentTypes.Select(t => t.StructIndex));

        // A second entity with one component fewer is another archetype.
        var other = store.CreateEntity();
        foreach (var probe in HighProbes.Skip(1)) Run(nameof(Add), probe, other, 0);
        Assert.NotSame(entity.Archetype, other.Archetype);
    }

    [Fact]
    public void ATwoComponentQueryFindsHighComponents()
    {
        Run(nameof(QueryFindsBoth), HighProbes[0], HighProbes[1]);
    }

    private static void IsItsOwnType<T>() where T : struct, IComponent, IWideProbe
    {
        var store = new EntityStore();
        var index = StructIndexOf<T>();
        var with = store.CreateEntity();
        var without = store.CreateEntity();
        with.AddComponent(Make<T>(index));

        // The type 256 below it is the one a 256-bit set, or a byte, would have taken it for.
        Assert.True(with.HasComponent<T>());
        Assert.False(without.HasComponent<T>());
        Assert.DoesNotContain(with.Archetype.ComponentTypes, type => type.StructIndex == index - 256);
        Assert.Equal(index, with.Archetype.ComponentTypes.Single().StructIndex);

        var found = store.Query<T>().Entities;
        Assert.Equal(1, found.Count);
        Assert.Equal(with.Id, found.First().Id);
        Assert.Equal(index, with.GetComponent<T>().Read());

        // Added and removed again through the archetype's cache of neighbours, which keys on the struct index.
        for (var round = 0; round < 6; round++)
        {
            with.RemoveComponent<T>();
            Assert.Equal(0, with.Archetype.ComponentTypes.Count);
            with.AddComponent(Make<T>(round));
            Assert.Equal(index, with.Archetype.ComponentTypes.Single().StructIndex);
        }

        var commands = store.GetCommandBuffer();
        commands.RemoveComponent<T>(with.Id);
        commands.AddComponent(without.Id, Make<T>(5));
        commands.Playback();
        Assert.False(with.HasComponent<T>());
        Assert.Equal(5, without.GetComponent<T>().Read());
    }

    private static void QueryFindsBoth<T1, T2>()
        where T1 : struct, IComponent, IWideProbe
        where T2 : struct, IComponent, IWideProbe
    {
        var store = new EntityStore();
        var both = store.CreateEntity(Make<T1>(1), Make<T2>(2));
        store.CreateEntity(Make<T1>(3));

        var seen = new List<(int Id, int First, int Second)>();
        store.Query<T1, T2>().ForEachEntity((ref T1 first, ref T2 second, Entity entity) => seen.Add((entity.Id, first.Read(), second.Read())));

        Assert.Equal([(both.Id, 1, 2)], seen);
    }

    private static void Add<T>(Entity entity, int value) where T : struct, IComponent, IWideProbe
        => entity.AddComponent(Make<T>(value));

    private static int Read<T>(Entity entity) where T : struct, IComponent, IWideProbe
        => entity.GetComponent<T>().Read();

    private static int StructIndexOf<T>() where T : struct, IComponent => IndexOf(typeof(T));

    private static T Make<T>(int value) where T : struct, IWideProbe
    {
        var component = new T();
        component.Set(value);
        return component;
    }

    private static object? Run(string method, params object[] arguments)
    {
        var types = arguments.TakeWhile(a => a is Type).Cast<Type>().ToArray();
        try
        {
            return typeof(WideComponentSetTests).GetMethod(method, BindingFlags.Static | BindingFlags.NonPublic)!
                .MakeGenericMethod(types).Invoke(null, arguments.Skip(types.Length).ToArray());
        }
        catch (TargetInvocationException e) when (e.InnerException is not null)
        {
            throw new InvalidOperationException(
                $"{method}<{string.Join(", ", types.Select(t => t.Name))}> failed: {e.InnerException.Message}", e.InnerException);
        }
    }
}

internal interface IWideProbe { void Set(int value); int Read(); }

internal struct WideProbe000 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe001 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe002 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe003 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe004 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe005 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe006 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe007 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe008 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe009 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe010 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe011 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe012 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe013 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe014 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe015 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe016 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe017 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe018 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe019 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe020 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe021 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe022 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe023 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe024 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe025 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe026 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe027 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe028 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe029 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe030 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe031 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe032 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe033 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe034 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe035 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe036 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe037 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe038 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe039 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe040 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe041 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe042 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe043 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe044 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe045 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe046 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe047 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe048 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe049 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe050 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe051 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe052 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe053 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe054 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe055 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe056 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe057 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe058 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe059 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe060 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe061 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe062 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe063 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe064 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe065 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe066 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe067 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe068 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe069 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe070 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe071 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe072 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe073 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe074 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe075 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe076 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe077 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe078 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe079 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe080 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe081 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe082 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe083 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe084 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe085 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe086 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe087 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe088 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe089 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe090 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe091 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe092 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe093 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe094 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe095 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe096 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe097 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe098 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe099 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe100 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe101 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe102 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe103 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe104 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe105 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe106 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe107 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe108 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe109 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe110 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe111 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe112 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe113 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe114 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe115 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe116 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe117 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe118 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe119 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe120 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe121 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe122 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe123 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe124 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe125 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe126 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe127 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe128 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe129 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe130 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe131 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe132 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe133 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe134 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe135 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe136 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe137 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe138 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe139 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe140 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe141 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe142 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe143 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe144 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe145 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe146 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe147 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe148 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe149 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe150 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe151 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe152 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe153 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe154 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe155 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe156 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe157 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe158 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe159 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe160 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe161 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe162 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe163 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe164 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe165 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe166 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe167 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe168 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe169 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe170 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe171 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe172 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe173 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe174 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe175 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe176 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe177 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe178 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe179 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe180 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe181 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe182 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe183 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe184 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe185 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe186 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe187 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe188 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe189 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe190 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe191 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe192 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe193 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe194 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe195 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe196 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe197 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe198 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe199 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe200 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe201 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe202 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe203 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe204 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe205 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe206 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe207 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe208 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe209 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe210 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe211 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe212 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe213 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe214 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe215 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe216 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe217 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe218 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
internal struct WideProbe219 : IComponent, IWideProbe { public int Value; public void Set(int value) => Value = value; public int Read() => Value; }
