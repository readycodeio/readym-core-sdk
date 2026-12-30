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
        // Keeping a query in a local selects the ordinary iterator on the same adapter.
        var body = snapshot ? function.Replace("for hero in entities.Query[Hero]() do",
            "local query = entities.Query[Hero]() for hero in query do")
            .Replace("for hero, stamina in entities.Query[Hero, Stamina]() do",
                "local query = entities.Query[Hero, Stamina]() for hero, stamina in query do") : function;
        var run = (T)_mod.RunForTests("local entities = inject(Entities) return " + body)[0];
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
