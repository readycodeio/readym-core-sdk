using ReadyM.Native.Container;

namespace ReadyM.Relay.Server.Sdk.Interop;

/// <exclude/>
/// <remarks>What the managed mod side needs to load the mods.</remarks>
public struct ModLoadSettings
{
    public required NativeString256 ModDirectory;

    // The relay's mod folders and its stated order, as data; the AOT side owns both lists
    public required NativeList<NativeString256> ModFolders;

    public required NativeList<NativeString256> LoadOrder;
}
