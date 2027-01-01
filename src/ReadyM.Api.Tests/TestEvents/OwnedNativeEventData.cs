using System.Runtime.InteropServices;
using Friflo.Engine.ECS;
using ReadyM.Api.Attributes;
using ReadyM.Api.Mapping.Tags;

namespace ReadyM.Api.Tests.TestEvents;

[NativeEvent]
[StructLayout(LayoutKind.Sequential)]
public record struct OwnedNativeEventData : IOwnershipBased
{
    public RawEntity Subject;
    public int IntValue;
}
