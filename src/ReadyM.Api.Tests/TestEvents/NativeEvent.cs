using System.Runtime.InteropServices;
using ReadyM.Api.Attributes;
using ReadyM.Api.Mapping.Tags;

namespace ReadyM.Api.Tests.TestEvents;

[NativeEvent]
[StructLayout(LayoutKind.Sequential, Pack = 1)]
public struct NativeEvent : IAlwaysPropagates
{
    public IntPtr Actor;
    public int IntValue;
}