using System.Text;

namespace ReadyM.Abi.LuaContracts;

/// <summary>
/// FNV-1a 64 of "Namespace.IInterface.Method(System.Type,...)": stable across builds, and a different id for any change to
/// the signature, so a mod built against an old signature is refused rather than misread.
/// </summary>
internal static class FnId
{
    public static ulong Of(string signature)
    {
        var hash = 0xcbf29ce484222325UL;
        foreach (var b in Encoding.UTF8.GetBytes(signature))
        {
            hash ^= b;
            hash *= 0x100000001b3UL;
        }

        return hash;
    }
}
