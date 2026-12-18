using System.Runtime.Loader;
using ReadyM.Abi.Server;

namespace ReadyM.Abi.Runtime.CoreClr;

/// <summary>One C# mod part: its load context and its entry object, kept alive by one GCHandle until Destroy.</summary>
internal sealed class CsModInstance(AssemblyLoadContext context, string id)
{
    public AssemblyLoadContext Context { get; } = context;
    public string Id { get; } = id;
    public IAbiMod? Mod { get; set; }
}
