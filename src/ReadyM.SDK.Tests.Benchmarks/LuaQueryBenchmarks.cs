using BenchmarkDotNet.Attributes;
using Neo.IronLua;
using ReadyM.SDK.Server.Entities;
using ReadyM.SDK.TestHarness;

namespace ReadyM.SDK.Tests.Benchmarks;

/// <summary>
/// One field summed over every entity of a query: in C#, and in Lua from what a script writes today down to a loop the
/// compiler knows every type of. Each step takes away one cost, so the difference between two arms is what it was.
/// </summary>
[MemoryDiagnoser]
[InProcess]
public class LuaQueryBenchmarks
{
    [Params(20_000)]
    public int Entities { get; set; }

    private const string Row = "ReadyM.SDK.Tests.Benchmarks.HeroRow";

    private FakeRelay _relay = null!;
    private IEntities _sdk = null!;
    private HeroRow _rows = null!;
    private Func<object, double> _boxed = null!, _boxedTypedSum = null!, _cursorFor = null!, _cursorForeach = null!, _cursorForeachTypedSum = null!;
    private Func<HeroRow, double> _typedForeach = null!, _typedWhile = null!, _untypedSum = null!;
    private Func<HeroQueries, double> _view = null!, _viewUntypedSum = null!;
    private HeroQueries _queries = null!;

    [GlobalSetup]
    public void Setup()
    {
        _relay = ServerWorld.CreateRelay();
        var api = _relay.CreateEntityApi();
        _sdk = new ServerEntities(api);
        _rows = new HeroRow(api, ((ReadyM.SDK.Archetypes.IArchetypeQueryable)default(Hero)).Components);
        for (var i = 0; i < Entities; i++)
        {
            var hero = _sdk.Create<Hero>();
            hero.Endurance = i % 7;
        }

        _boxed = Untyped("local n = 0.0; for hero in next do n = n + hero.Endurance end return n");
        _boxedTypedSum = Untyped("local n : double = 0.0; for hero in next do n = n + hero.Endurance end return n");
        _cursorFor = _boxed;
        _cursorForeach = Untyped("local n = 0.0; foreach hero in next do n = n + hero.Endurance end return n");
        _cursorForeachTypedSum = Untyped("local n : double = 0.0; foreach hero in next do n = n + hero.Endurance end return n");
        _typedForeach = Compile<Func<HeroRow, double>>($"function(rows : {Row}) : double local n : double = 0.0; foreach hero : {Row} in rows do n = n + hero.Endurance end return n end");
        _typedWhile = Compile<Func<HeroRow, double>>($"function(rows : {Row}) : double local n : double = 0.0; rows:GetEnumerator(); while rows:MoveNext() do n = n + rows.Endurance end rows:Dispose(); return n end");

        _untypedSum = Compile<Func<HeroRow, double>>($"function(rows : {Row}) : double local n = 0.0; foreach hero in rows do n = n + hero.Endurance end return n end");
        const string heroes = "ReadyM.SDK.Tests.Benchmarks.HeroQueries";
        _queries = new HeroQueries(_sdk);
        _view = Compile<Func<HeroQueries, double>>($"function(entities : {heroes}) : double local n : double = 0.0; foreach hero in entities:Query() do n = n + hero.Endurance end return n end");
        _viewUntypedSum = Compile<Func<HeroQueries, double>>($"function(entities : {heroes}) : double local n = 0.0; foreach hero in entities:Query() do n = n + hero.Endurance end return n end");

        // Every arm sums the same entities, or the numbers compare nothing
        var expected = CSharp();
        foreach (var (name, arm) in new (string, Func<double>)[]
                 {
                     (nameof(CSharpIdentities), CSharpIdentities), (nameof(CSharpRow), CSharpRow), (nameof(LuaToday), LuaToday),
                     (nameof(LuaTodayTypedSum), LuaTodayTypedSum), (nameof(LuaCursorFor), LuaCursorFor), (nameof(LuaCursorForeach), LuaCursorForeach),
                     (nameof(LuaCursorForeachTypedSum), LuaCursorForeachTypedSum), (nameof(LuaTypedForeach), LuaTypedForeach), (nameof(LuaTypedWhile), LuaTypedWhile),
                     (nameof(LuaUntypedSum), LuaUntypedSum), (nameof(LuaView), LuaView), (nameof(LuaViewUntypedSum), LuaViewUntypedSum),
                 })
            if (arm() is var sum && sum != expected)
                throw new InvalidOperationException($"{name} summed {sum}, C# {expected}");
    }

    private static T Compile<T>(string function) where T : Delegate 
    {
        var lua = new Neo.IronLua.Lua();
        return (T)lua.CompileChunk("return " + function, "benchmark", null).Run(lua.CreateEnvironment())[0];
    }

    private static Func<object, double> Untyped(string body) => Compile<Func<object, double>>($"function(next) : double {body} end");

    [GlobalCleanup]
    public void Cleanup() => _relay.Dispose();

    [Benchmark(Baseline = true, Description = "C# foreach, chunk view")]
    public double CSharp()
    {
        var sum = 0.0;
        foreach (var hero in _sdk.Query<Hero>())
            sum += hero.Endurance;
        return sum;
    }

    [Benchmark(Description = "C# by identity")]
    public double CSharpIdentities()
    {
        var sum = 0.0;
        using var walk = _sdk.Query<Hero>().Entities().GetEnumerator();
        while (walk.MoveNext())
            sum += walk.Current.Endurance;
        return sum;
    }

    [Benchmark(Description = "C# over the row object")]
    public double CSharpRow()
    {
        var sum = 0.0;
        foreach (var hero in _rows)
            sum += hero.Endurance;
        return sum;
    }

    /// <summary>What readym.entities.query does now: every entity boxed into a list, given by a function.</summary>
    [Benchmark(Description = "Lua today")]
    public double LuaToday() => _boxed(HeroQueries.Boxed(_sdk));

    [Benchmark(Description = "Lua today, typed sum")]
    public double LuaTodayTypedSum() => _boxedTypedSum(HeroQueries.Boxed(_sdk));

    [Benchmark(Description = "Lua, row object, for")]
    public double LuaCursorFor()
    {
        using var rows = _rows.GetEnumerator();
        return _cursorFor(new Func<object?, object?, object?>((_, _) => rows.MoveNext() ? rows : null));
    }

    [Benchmark(Description = "Lua, row object, foreach")]
    public double LuaCursorForeach() => _cursorForeach(_rows);

    [Benchmark(Description = "Lua, row object, foreach, typed sum")]
    public double LuaCursorForeachTypedSum() => _cursorForeachTypedSum(_rows);

    [Benchmark(Description = "Lua, row and sum typed, foreach")]
    public double LuaTypedForeach() => _typedForeach(_rows);

    [Benchmark(Description = "Lua, all typed, calls direct")]
    public double LuaTypedWhile() => _typedWhile(_rows);

    [Benchmark(Description = "Lua, row typed, sum not")]
    public double LuaUntypedSum() => _untypedSum(_rows);

    /// <summary>No row object: the loop C# compiles to, over the SDK's own query and its ref struct view.</summary>
    [Benchmark(Description = "Lua, the SDK's own query")]
    public double LuaView() => _view(_queries);

    [Benchmark(Description = "Lua, the SDK's own query, sum not typed")]
    public double LuaViewUntypedSum() => _viewUntypedSum(_queries);
}

/// <summary>One field set from another on every entity of a query, as a mod that restores health each frame does.</summary>
[MemoryDiagnoser]
[InProcess]
public class LuaWriteBenchmarks
{
    [Params(20_000)]
    public int Entities { get; set; }

    private FakeRelay _relay = null!;
    private IEntities _sdk = null!;
    private Action<object> _today = null!;
    private Action<HeroQueries> _view = null!;
    private HeroQueries _queries = null!;

    [GlobalSetup]
    public void Setup()
    {
        _relay = ServerWorld.CreateRelay();
        _sdk = new ServerEntities(_relay.CreateEntityApi());
        _queries = new HeroQueries(_sdk);
        for (var i = 0; i < Entities; i++)
            _sdk.Create<Hero>().Pace = i % 7 + 1;

        _today = Compile<Action<object>>("function(next) : void for hero in next do hero.Endurance = hero.Pace end end");
        _view = Compile<Action<HeroQueries>>("function(entities : ReadyM.SDK.Tests.Benchmarks.HeroQueries) : void foreach hero in entities:Query() do hero.Endurance = hero.Pace end end");

        foreach (var (name, arm) in new (string, Action)[] { (nameof(CSharp), CSharp), (nameof(LuaToday), LuaToday), (nameof(LuaView), LuaView) })
        {
            foreach (var hero in _sdk.Query<Hero>())
                hero.Endurance = 0;
            arm();
            foreach (var hero in _sdk.Query<Hero>())
                if (hero.Endurance != hero.Pace)
                    throw new InvalidOperationException($"{name} left {hero.Endurance} where {hero.Pace} belongs");
        }
    }

    private static T Compile<T>(string function) where T : Delegate
    {
        var lua = new Neo.IronLua.Lua();
        return (T)lua.CompileChunk("return " + function, "benchmark", null).Run(lua.CreateEnvironment())[0];
    }

    [GlobalCleanup]
    public void Cleanup() => _relay.Dispose();

    [Benchmark(Baseline = true, Description = "C# foreach, chunk view")]
    public void CSharp()
    {
        foreach (var hero in _sdk.Query<Hero>())
            hero.Endurance = hero.Pace;
    }

    [Benchmark(Description = "Lua today")]
    public void LuaToday() => _today(HeroQueries.Boxed(_sdk));

    [Benchmark(Description = "Lua, the SDK's own query")]
    public void LuaView() => _view(_queries);
}

/// <summary>Stands in for entities:Query[Hero](), which ReadyLua cannot call yet.</summary>
public sealed class HeroQueries(IEntities entities)
{
    public EntityQuery<Hero> Query() => entities.Query<Hero>();

    /// <summary>What readym.entities.query gives a script now: every entity boxed into a list, handed out by a function.</summary>
    internal static Func<object?, object?, object?> Boxed(IEntities entities)
    {
        var found = new List<object>();
        using (var walk = entities.Query<Hero>().Entities().GetEnumerator())
            while (walk.MoveNext())
                found.Add(walk.Current);
        var next = 0;
        return (_, _) => next < found.Count ? found[next++] : null;
    }
}
