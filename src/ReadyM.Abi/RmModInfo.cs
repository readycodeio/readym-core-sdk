using System.Runtime.InteropServices;

namespace ReadyM.Abi;

/// <summary>
/// What a runtime gets in create, as NUL-terminated UTF-8 borrowed for the call: the mod's id, its server folder, the
/// entry file (null for C#), and the schema chunk the Lua runtime builds its bindings from.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public unsafe struct RmModInfo
{
    public byte* Id;
    public byte* Root;
    public byte* Entry;
    public byte* Schema;
    public int SchemaLen;
}
