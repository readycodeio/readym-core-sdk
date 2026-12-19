using System.Runtime.InteropServices;
using ReadyM.Api.Multiplayer.Interning;
using ReadyM.Api.Multiplayer.Interop;
using ReadyM.Native.Container;

namespace ReadyM.Relay.Server.Sdk.Interop;

/// <summary>The relay's index, used by the mod-generated code.</summary>
internal sealed unsafe class RelayInternedStringIndex : IInternedStringIndex
{
    private TryGetInternedIdDelegate? _tryGetId;
    private TryResolveInternedIdDelegate? _tryResolve;
    private ReportUnresolvedInternedIdDelegate? _reportUnresolved;

    public void Bind(ServerInternedStringIndex.NativeBinding binding)
    {
        _tryGetId = Marshal.GetDelegateForFunctionPointer<TryGetInternedIdDelegate>(binding.TryGetIdForWrite);
        _tryResolve = Marshal.GetDelegateForFunctionPointer<TryResolveInternedIdDelegate>(binding.TryResolve);
        _reportUnresolved = Marshal.GetDelegateForFunctionPointer<ReportUnresolvedInternedIdDelegate>(binding.ReportUnresolved);
    }

    public bool TryGetIdForWrite(in NativeString256 value, out uint id)
    {
        var tryGetId = Bound(_tryGetId);

        fixed (NativeString256* pointer = &value)
        {
            uint found;
            var known = tryGetId(pointer, &found) != 0;
            id = found;
            return known;
        }
    }

    public bool TryResolve(uint id, out NativeString256 value)
    {
        NativeString256 found;
        var known = Bound(_tryResolve)(id, &found) != 0;
        value = found;
        return known;
    }

    public void ReportUnresolved(uint id)
        => Bound(_reportUnresolved)(id);

    private static T Bound<T>(T? member) where T : Delegate
        => member ?? throw new InvalidOperationException(
            "RelayInternedStringIndex is bound in BindRelayInternedStringIndex, and was called before it.");
}
