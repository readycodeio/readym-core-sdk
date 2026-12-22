using System.Reflection;
using Friflo.Engine.ECS;
using Microsoft.Extensions.Logging;
using ReadyM.Api.DI;
using ReadyM.Api.ECS.Registry;
using ReadyM.Api.ECS.Worlds;
using ReadyM.Api.Multiplayer.Client;
using ReadyM.SDK.Client;
using ReadyM.SDK.Client.Events;
using ReadyM.SDK.Entities;
using ReadyM.SDK.Events;
using ReadyM.Relay.Server.Sdk.Players;
using ReadyM.SDK.Server;
using ReadyM.SDK.Server.Entities;
using ReadyM.SDK.Server.Events;
using ReadyM.SDK.TestHarness;

namespace ReadyM.SDK.Tests;

/// <summary>
/// The networked events are split per side: what only the server does is not on the interface both sides share, and
/// nothing on the server hands out a raise to predict.
/// </summary>
public class NetworkedEventsSplitTests
{
    private const BindingFlags AllMembers = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

    private const BindingFlags PublicMembers = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

    private static readonly Type[] ServerTypes = typeof(ServerNetworkedEvents).Assembly.GetTypes();

    [Theory]
    [InlineData("RaiseAs")]
    [InlineData("RaiseIn")]
    public void The_shared_interface_has_no_server_only_raise(string name)
        => Assert.DoesNotContain(typeof(INetworkedEvents).GetMethods(), method => method.Name == name);

    [Theory]
    [InlineData("RaiseAs")]
    [InlineData("RaiseIn")]
    public void Nothing_on_the_client_has_a_server_only_raise(string name)
        => Assert.DoesNotContain(
            typeof(ClientNetworkedEvents).Assembly.GetTypes().SelectMany(type => type.GetMethods(AllMembers)),
            method => method.Name == name);

    /// <summary>A prediction is the client's: the server runs the stages itself, so it has no raise to predict with.</summary>
    [Fact]
    public void Nothing_on_the_server_is_a_raise_to_predict()
        => Assert.DoesNotContain(ServerTypes, typeof(INetworkedEventRaise).IsAssignableFrom);

    [Fact]
    public void Nothing_on_the_server_hands_out_a_raise_to_predict()
    {
        Assert.DoesNotContain(ServerTypes.SelectMany(type => type.GetMethods(PublicMembers)), ReturnsARaise);
        Assert.DoesNotContain(ServerTypes.SelectMany(type => type.GetProperties(PublicMembers)), property => property.PropertyType == typeof(INetworkedEventRaise));
    }

    [Fact]
    public void The_shared_interface_hands_out_no_raise_to_predict()
        => Assert.DoesNotContain(typeof(INetworkedEvents).GetMethods(), ReturnsARaise);

    [Fact]
    public void The_clients_raise_is_the_one_to_predict()
        => Assert.True(ReturnsARaise(typeof(IClientNetworkedEvents).GetMethod(nameof(IClientNetworkedEvents.Raise))!));

    [Theory]
    [InlineData("RaiseAs")]
    [InlineData("RaiseIn")]
    public void The_server_has_the_one_server_only_raise(string name)
        => Assert.Single(typeof(IServerNetworkedEvents).GetMethods(), method => method.Name == name);

    [Fact]
    public void The_client_events_are_the_clients_interface()
        => Assert.True(typeof(IClientNetworkedEvents).IsAssignableFrom(typeof(ClientNetworkedEvents)));

    [Fact]
    public void The_server_events_are_the_servers_interface()
        => Assert.True(typeof(IServerNetworkedEvents).IsAssignableFrom(typeof(ServerNetworkedEvents)));

    /// <summary>A mod that only raises asks for the shared interface, one that predicts for the client's: both get one events.</summary>
    [Fact]
    public void The_client_registers_one_events_under_both_interfaces()
    {
        using var archetypes = new ArchetypeRegistry(new EntityStore(), new FailOnErrorLogger(), Array.Empty<IArchetypeRegistration>(), []);
        using var container = new TestContainer();
        container.Init();
        container.RegisterSingleton<ILoggerFactory>(new LoggerFactory([new FailOnErrorLoggerProvider()]));
        container.RegisterSingleton<ILogger>(new FailOnErrorLogger());
        container.RegisterSingleton<IRpcClient>(new FakeRpcClient());
        container.RegisterSingleton(archetypes);

        container.RegisterSdk();

        Assert.Same(container.Resolve<IClientNetworkedEvents>(), container.Resolve<INetworkedEvents>());
    }

    /// <summary>A mod that only raises asks for the shared interface, one that raises as a player for the server's: both get one events.</summary>
    [Fact]
    public void The_server_registers_one_events_under_both_interfaces()
    {
        using var host = new FakeRelay();
        host.RegisterShapes(typeof(FakeRelay).Assembly);
        using var container = new TestContainer();
        container.Init();
        container.RegisterSingleton<ILoggerFactory>(new LoggerFactory([new FailOnErrorLoggerProvider()]));
        container.RegisterSingleton<ILogger>(new FailOnErrorLogger());
        var api = host.CreateEntityApi();
        container.RegisterSingleton<IEntityApi>(api);
        // What the table hands its coordinators: the container owns the RPC api, so disposing it disposes that
        container.RegisterSingleton(new FakeRpcRelay().CreateRpcApi());
        container.RegisterSingleton<ReadyM.SDK.Server.Entities.IEntities>(new ServerEntities(api));
        container.RegisterSingleton<IPlayers>(new FakePlayers());

        ServerSdk.Register(container);

        Assert.Same(container.Resolve<IServerNetworkedEvents>(), container.Resolve<INetworkedEvents>());
    }

    private static bool ReturnsARaise(MethodInfo method) => method.ReturnType == typeof(INetworkedEventRaise);

    private sealed class TestContainer : DependencyContainerBase;
}
