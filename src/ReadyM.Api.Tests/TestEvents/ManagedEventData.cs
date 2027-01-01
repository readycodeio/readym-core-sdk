using ReadyM.Api.Mapping.Tags;

namespace ReadyM.Api.Tests.TestEvents;

public struct ManagedEventData : IAlwaysPropagates
{
    public int IntValue { get; init; }
    public float FloatValue { get; init; }
}