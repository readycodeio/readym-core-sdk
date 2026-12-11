using ReadyM.SDK.Services;

namespace ReadyM.SDK.Tests.ExternalMod;

/// <summary>
/// A service whose update takes as long as it is told, spent on a test's clock, for tests of what a mod's services
/// cost. Here so that it belongs to another assembly than the tests', which is what makes it another mod.
/// </summary>
/// <param name="spend">Spends milliseconds on the test's clock.</param>
/// <param name="milliseconds">What each update takes.</param>
public sealed class BusyService(Action<int> spend, int milliseconds) : IUpdatingService
{
    public ServiceSwitch Switch { get; } = new();

    public int Updates { get; private set; }

    public void Switched(bool enabled)
    {
    }

    public void Update(in UpdateTime time)
    {
        Updates++;
        spend(milliseconds);
    }
}
