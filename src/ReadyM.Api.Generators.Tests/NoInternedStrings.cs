using ReadyM.Api.Multiplayer.Interning;
using ReadyM.Api.Multiplayer.Serialization;
using ReadyM.Native.Container;
using ReadyM.SDK.TestHarness;

namespace ReadyM.Api.Generators.Tests;

/// <summary>An index that knows no string, so each is written in full and an id reads as empty.</summary>
internal sealed class NoInternedStrings : IInternedStringIndex
{
    public static readonly NetworkSerializationContext Context = new(
        new NoInternedStrings(), new FakeNetworkedEntities(), new FailOnErrorLogger(), nameof(NoInternedStrings));

    public bool TryGetIdForWrite(in NativeString256 value, out uint id)
    {
        id = default;
        return false;
    }

    public bool TryResolve(uint id, out NativeString256 value)
    {
        value = default;
        return false;
    }

    public void ReportUnresolved(uint id)
    {
    }
}
