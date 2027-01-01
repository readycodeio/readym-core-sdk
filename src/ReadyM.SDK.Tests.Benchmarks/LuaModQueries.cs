using ReadyM.Api.DI;
using ReadyM.SDK.Lua;
using ReadyM.SDK.Server.Entities;
using ReadyM.SDK.TestHarness;

namespace ReadyM.SDK.Tests.Benchmarks;

/// <summary>Compare direct views and explicit entity walks through the same typed Lua service.</summary>
internal sealed class LuaModQueries : IDisposable
{
    private sealed class Services : DependencyContainerBase;
    private readonly Services _services = new();
    private readonly LuaMod _mod;

    public LuaModQueries(IEntities entities)
    {
        _services.Init();
        _services.RegisterSingleton(entities);
        _mod = new LuaMod("Benchmarks", Path.Combine(Path.GetTempPath(), Path.GetRandomFileName()),
            new LuaTypes([typeof(IEntities).Assembly, typeof(Hero).Assembly]), new FailOnErrorLogger());
        _mod.Start(_services, "server");
    }

    public T Compile<T>(string function) where T : Delegate
        => (T)_mod.RunForTests($"local entities = services[Entities] return {function}")[0];

    public void Dispose()
    {
        _mod.Dispose();
        _services.Dispose();
    }
}
