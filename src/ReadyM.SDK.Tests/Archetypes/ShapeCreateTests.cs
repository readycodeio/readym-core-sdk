using ReadyM.SDK.Tests.Client;
using ReadyM.SDK.Tests.Server;
using ClientProp = ReadyM.SDK.Tests.Client.Fixtures.Prop;
using ServerGuard = ReadyM.SDK.Tests.Server.Fixtures.Guard;

namespace ReadyM.SDK.Tests.Archetypes;

/// <summary>A struct no [Archetype] declares, so no archetype is registered under its name.</summary>
internal readonly struct UndeclaredShape;

/// <summary>Creating a shape no archetype was declared for throws naming it, and makes nothing, on the server.</summary>
public class ServerShapeCreateTests : ServerSdkTest
{
    [Fact]
    public void An_undeclared_shape_throws_naming_it()
    {
        var refused = Assert.Throws<InvalidOperationException>(() => Api.Create(typeof(UndeclaredShape), ComponentsOf<ServerGuard>()));

        Assert.Contains($"'{typeof(UndeclaredShape).FullName}'", refused.Message);
        Assert.Equal(0, Relay.CreateCalls);
    }
}

/// <summary>Creating a shape no archetype was declared for throws naming it, and makes nothing, on a client.</summary>
public class ClientShapeCreateTests : ClientSdkTest
{
    [Fact]
    public void An_undeclared_shape_throws_naming_it()
    {
        var before = Store.Count;

        var refused = Assert.Throws<InvalidOperationException>(() => Api.Create(typeof(UndeclaredShape), ComponentsOf<ClientProp>()));

        Assert.Contains($"'{typeof(UndeclaredShape).FullName}'", refused.Message);
        Assert.Equal(before, Store.Count);
    }
}
