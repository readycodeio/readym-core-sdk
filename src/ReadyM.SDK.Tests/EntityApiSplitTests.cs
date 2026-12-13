using System.Reflection;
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

    /// <summary>
    /// A guess is the client's: generated for the client by its companion, and made through its own entry point. Nothing
    /// both sides share has one to call, and nothing on the server has one to throw from.
    /// </summary>
    [Fact]
    public void Nothing_shared_or_on_the_server_has_a_Predict()
    {
        Assert.Empty(typeof(EntityHandle).GetMethods().Where(method => method.Name == "Predict"));
        Assert.Empty(typeof(IEntityApi).GetMethods().Where(method => method.Name == "Predict"));
        Assert.Empty(typeof(ServerEntityApi).GetMethods(AllMembers).Where(method => method.Name == "Predict"));

        var serverTypes = typeof(ServerEntityApi).Assembly.GetTypes();

        Assert.Empty(serverTypes.SelectMany(type => type.GetMethods(AllMembers)).Where(method => method.Name == "Predict"));
        Assert.Empty(serverTypes.SelectMany(type => type.GetProperties(AllMembers)).Where(property => property.Name.StartsWith("Predict", StringComparison.Ordinal)));
    }

    private const BindingFlags AllMembers = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

    [Fact]
    public void The_client_has_the_one_Predict()
        => Assert.Single(typeof(IClientEntityApi).GetMethods().Where(method => method.Name == "Predict"));

    [Fact]
    public void The_server_api_is_the_servers_interface()
        => Assert.True(typeof(IServerEntityApi).IsAssignableFrom(typeof(ServerEntityApi)));

    [Fact]
    public void The_client_api_is_the_clients_interface()
        => Assert.True(typeof(IClientEntityApi).IsAssignableFrom(typeof(ClientEntityApi)));
}
