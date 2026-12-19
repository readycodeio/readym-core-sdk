using System.Diagnostics;
using Microsoft.Extensions.Logging;
using ReadyM.Api.DI;
using ReadyM.Relay.Server.Sdk.Interop;
using ReadyM.SDK.Server;
using ReadyM.SDK.TestHarness;

namespace ReadyM.SDK.Tests.Server;

/// <summary>Each managed mod side has one timings board, in its own container, which the server reads.</summary>
public class ModTimingsBoardTests
{
    private sealed class Container : DependencyContainerBase;

    private static Container ManagedModSide()
    {
        var container = new Container();
        container.Init();
        container.RegisterSingleton<ILoggerFactory>(new LoggerFactory([new FailOnErrorLoggerProvider()]));
        ServerSdk.Register(container);
        return container;
    }

    [Fact]
    public void Two_managed_mod_sides_read_their_own_timings()
    {
        using var one = ManagedModSide();
        using var two = ManagedModSide();
        var buffer = new byte[256];

        Assert.Same(one.Resolve<ModTimingsBoard>(), one.Resolve<ModTimingsBoard>());
        Assert.NotSame(one.Resolve<ModTimingsBoard>(), two.Resolve<ModTimingsBoard>());

        // Reading one board asks only that side to time its services
        one.Resolve<ModTimingsBoard>().Read(buffer, Stopwatch.GetTimestamp());

        Assert.True(one.Resolve<ModTimingsBoard>().IsWatched(Stopwatch.GetTimestamp()));
        Assert.False(two.Resolve<ModTimingsBoard>().IsWatched(Stopwatch.GetTimestamp()));
    }
}
