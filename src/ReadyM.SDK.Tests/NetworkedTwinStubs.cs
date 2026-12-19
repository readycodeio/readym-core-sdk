using Friflo.Engine.ECS;
using ReadyM.Api.Multiplayer.ConflictResolution;
using ReadyM.Api.Multiplayer.Interning;
using ReadyM.Native.Container;

namespace ReadyM.SDK.Tests;

internal sealed class StubChangeTracking : IChangeTrackingStore
{
    public ref T GetChangeComponent<T>(int id) where T : struct, IComponent
        => throw new NotSupportedException("This test reads no delta.");
}

internal sealed class StubInternedStrings : IInternedStringIndex
{
    public bool TryGetIdForWrite(in NativeString256 value, out uint id)
        => throw new NotSupportedException("This test serializes no interned field.");

    public bool TryResolve(uint id, out NativeString256 value)
        => throw new NotSupportedException("This test serializes no interned field.");

    public void ReportUnresolved(uint id)
        => throw new NotSupportedException("This test serializes no interned field.");
}
