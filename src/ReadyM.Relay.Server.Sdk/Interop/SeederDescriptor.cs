using System.Runtime.InteropServices;
using ReadyM.Native.Container;

namespace ReadyM.Relay.Server.Sdk.Interop;

/// <exclude />
/// <remarks>One mod seeder, as the managed mod side hands it to the server, which uses the name for logging only.</remarks>
// FixMe(2026-10-20-twins-bindings-callbacks): SeederDescriptor crosses in ModPointersFixMe. It goes, and the AOT side
// names each seeder from its own seeder registration.
[StructLayout(LayoutKind.Sequential)]
public struct SeederDescriptor
{
    public SeederKind Kind;

    /// <summary>The seeder's type full name, for the server's logs.</summary>
    public NativeString256 Seeder;
}
