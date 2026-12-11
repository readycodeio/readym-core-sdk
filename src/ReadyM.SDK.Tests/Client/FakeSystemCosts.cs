using System.Diagnostics;
using ReadyM.Api.Multiplayer.Metrics;

namespace ReadyM.SDK.Tests.Client;

/// <summary>Systems that cost what a test says: every <see cref="Update"/> adds each one's cost to its total.</summary>
internal sealed class FakeSystemCosts : ISystemCostSource
{
    private readonly List<FakeSystem> _systems = [];

    /// <summary>Between a read and the stop after it.</summary>
    public bool Measuring { get; private set; }

    public void Add(string name, int costMs) => _systems.Add(new FakeSystem(name, costMs));

    public void Update()
    {
        foreach (var system in _systems)
            system.Ticks += system.CostMs * Stopwatch.Frequency / 1000;
    }

    public void Read(List<SystemTotal> into)
    {
        Measuring = true;
        foreach (var system in _systems)
            into.Add(new SystemTotal(system, system.Name, system.Ticks, 0));
    }

    public void Stop() => Measuring = false;

    private sealed class FakeSystem(string name, int costMs)
    {
        public string Name { get; } = name;
        public int CostMs { get; } = costMs;
        public long Ticks { get; set; }
    }
}
