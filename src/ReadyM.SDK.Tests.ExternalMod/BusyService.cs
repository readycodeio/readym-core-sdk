using System.Diagnostics;
using ReadyM.SDK.Services;

namespace ReadyM.SDK.Tests.ExternalMod;

/// <summary>
/// A service whose update keeps the processor busy for as long as it is told, for tests of what a mod's services
/// cost. Here so that it belongs to another assembly than the tests', which is what makes it another mod.
/// </summary>
public sealed class BusyService(int milliseconds) : IUpdatingService
{
    public ServiceSwitch Switch { get; } = new();

    public int Updates { get; private set; }

    public void Switched(bool enabled)
    {
    }

    public void Update(in UpdateTime time)
    {
        Updates++;
        var until = Stopwatch.GetTimestamp() + milliseconds * (Stopwatch.Frequency / 1000);
        while (Stopwatch.GetTimestamp() < until)
        {
        }
    }
}
