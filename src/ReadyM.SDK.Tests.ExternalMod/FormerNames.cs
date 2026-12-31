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

/// <summary>The members of <see cref="HandoverEvent"/>, as plain properties under the former attribute.</summary>
#pragma warning disable CS0618 // The former names are what is tested
[NetworkedEvent(EventScope.Server, Policy.SubjectOwner)]
#pragma warning restore CS0618
public partial struct FormerHandoverEvent
{
    [Subject] public Courier From { get; set; }

    public Courier? To { get; set; }

    public bool Signed { get; set; }

    public int Count { get; set; }
}
