using ReadyM.Api.DI;
using ReadyM.Api.Idents;
using ReadyM.SDK.Archetypes;
using ReadyM.SDK.Entities;
using ReadyM.SDK.Lua;
using ReadyM.SDK.Server.Entities;
using ReadyM.SDK.TestHarness;

namespace ReadyM.SDK.Tests.Benchmarks;

/// <summary>Compile through the mod loader. A benchmark claiming a direct walk must never request a snapshot.</summary>
internal sealed class LuaModQueries : ILuaEntities, IDisposable
{
    private sealed class Services : DependencyContainerBase;
    private readonly Services _services = new();
    private readonly LuaMod _mod;
    private readonly IEntities _entities;
    private int _snapshots;

    public LuaModQueries(IEntities entities)
    {
        _entities = entities;
        _mod = new LuaMod("Benchmarks", Path.Combine(Path.GetTempPath(), Path.GetRandomFileName()),
            new LuaTypes([typeof(IEntities).Assembly, typeof(Hero).Assembly]), new FailOnErrorLogger());
        _mod.Start(_services, this, "server");
    }

    public IEntitiesBase Base => _entities;

    public List<object> Query<T>(Scope? scope, DimensionId? dimension) where T : struct, IArchetypeQueryable
    {
        _snapshots++;
        var found = new List<object>();
        foreach (var row in _entities.Query<T>().Entities())
            found.Add(row);
        return found;
    }

    public T Compile<T>(string function, bool snapshot = false) where T : Delegate
    {
        // A saved typed query still uses the chunk cursor. Select the snapshot adapter explicitly.
        var source = snapshot ? "inject(Entities)" : "services[Entities]";
        var body = snapshot ? function : function.Replace("entities.Query[", "entities:Query[");
        var run = (T)_mod.RunForTests($"local entities = {source} return {body}")[0];
        var before = _snapshots;
        run.DynamicInvoke();
        if (_snapshots - before != (snapshot ? 1 : 0))
            throw new InvalidOperationException($"Unexpected query path for {body}");
        return run;
    }

    public void Dispose()
    {
        _mod.Dispose();
        _services.Dispose();
    }
}
