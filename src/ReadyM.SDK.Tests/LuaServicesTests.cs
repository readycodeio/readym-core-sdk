using ReadyM.Api.DI;
using ReadyM.Api.Idents;
using ReadyM.SDK.Archetypes;
using ReadyM.SDK.Entities;
using ReadyM.SDK.Lua;
using ReadyM.SDK.Services;
using ReadyM.SDK.TestHarness;
using ReadyM.SDK.Tests.Client;
using ReadyM.SDK.Tests.Server;

namespace ReadyM.SDK.Tests;

public sealed class ServerLuaServicesTests : ServerSdkTest
{
    [Fact]
    public void Server_resolves_the_server_contract() => ServiceLookup.Verify(Container, Entities, "server");
}

public sealed class ClientLuaServicesTests : ClientSdkTest
{
    [Fact]
    public void Client_resolves_the_client_contract() => ServiceLookup.Verify(Container, Entities, "client");
}

internal static class ServiceLookup
{
    private sealed class Adapter(IEntitiesBase entities) : ILuaEntities
    {
        public IEntitiesBase Base => entities;
        public List<object> Query<T>(Scope? scope, DimensionId? dimension) where T : struct, IArchetypeQueryable
            => throw new InvalidOperationException("Resolving a service must not run a query.");
    }

    public static void Verify<T>(IDependencyResolver services, T entities, string side) where T : class, IEntitiesBase
    {
        using var mod = new LuaMod("Services", Path.Combine(Path.GetTempPath(), Path.GetRandomFileName()),
            new LuaTypes([typeof(T).Assembly, typeof(IServices).Assembly]), new FailOnErrorLogger(), client: side == "client");
        mod.Start(services, new Adapter(entities), side);
        var result = mod.RunForTests("""
            local entities = services[Entities]
            return entities, services[Entities](), services[Services]
            """);
        Assert.Equal(3, result.Count);
        Assert.Same(entities, result[0]);
        Assert.Same(entities, result[1]);
        Assert.Same(services.Resolve<IServices>(), result[2]);

        // A Lua variable holding a type token is still an ordinary table key.
        mod.RunForTests("Alias = Entities");
        Assert.Equal("ordinary", mod.RunForTests("""
            services = { [Alias] = "ordinary" }
            return services[Alias]
            """)[0]);
    }
}
