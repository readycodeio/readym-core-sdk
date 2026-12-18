using System.Runtime.InteropServices;
using ReadyM.Api.Interop.Registry;

namespace ReadyM.Api.Tests.TestEvents;

[InteropType]
[StructLayout(LayoutKind.Sequential, Pack = 1)]
public partial struct OtherNativeEvent
{
    public int IntValue { get; init; }
}
