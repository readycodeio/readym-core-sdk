using ReadyM.SDK.Attributes;

namespace ReadyM.SDK.Tests.ExternalMod;

/// <summary>An event of a mod that knows only the former names of what declares and raises events.</summary>
#pragma warning disable CS0618 // The former names are what is tested
[NetworkedEvent(EventScope.Server, Policy.Anyone)]
#pragma warning restore CS0618
public partial struct ChimeEvent
{
    public int Hour { get; set; }
}
