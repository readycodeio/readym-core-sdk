using System.Runtime.InteropServices;
using ReadyM.Api.Attributes;

namespace ReadyM.Api.Tests.TestEvents;

[NativeEvent]
[StructLayout(LayoutKind.Sequential, Pack = 1)]
public struct OtherNativeEvent
{
    public int IntValue;
}
