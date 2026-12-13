using ReadyM.SDK.Client.Entities;
using ReadyM.SDK.Entities;
using ReadyM.SDK.Server.Entities;

namespace ReadyM.SDK.Tests;

/// <summary>
/// The entity api is split per side: what only the client asks is not on the interface both sides share, and
/// each side's api is the one its own interface names.
/// </summary>
public class EntityApiSplitTests
{
    [Theory]
    [InlineData("Allows")]
    [InlineData("ShouldApplyToGame")]
    public void The_shared_api_has_no_client_only_question(string name)
        => Assert.Empty(typeof(IEntityApi).GetMethods().Where(method => method.Name == name));

    [Fact]
    public void The_server_api_is_the_servers_interface()
        => Assert.True(typeof(IServerEntityApi).IsAssignableFrom(typeof(ServerEntityApi)));

    [Fact]
    public void The_client_api_is_the_clients_interface()
        => Assert.True(typeof(IClientEntityApi).IsAssignableFrom(typeof(ClientEntityApi)));
}
