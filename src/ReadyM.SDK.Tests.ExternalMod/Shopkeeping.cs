using ReadyM.SDK.Services;

namespace ReadyM.SDK.Tests.ExternalMod;

/// <summary>
/// An updating service of another assembly, written by hand so nothing registers it: a test builds one where it
/// needs a second mod's service in a loop.
/// </summary>
public sealed class Shopkeeping(Action updated) : IUpdatingService
{
    public ServiceSwitch Switch { get; } = new();

    public void Switched(bool enabled)
    {
    }

    public void Update(in UpdateTime time) => updated();
}
