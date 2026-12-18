using System.ComponentModel;

namespace ReadyM.SDK.Attributes;

/// <exclude />
/// <summary>
/// The projects that generate what the shapes of this assembly have on one side only: written into a shared assembly by
/// the generator, from <c>SdkClientCompanion</c> and <c>SdkServerCompanion</c> or the default for its name, and read
/// back by every project that references it. A side switched off with <c>None</c> is set to null; a side that is not
/// named is left unset.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
[AttributeUsage(AttributeTargets.Assembly)]
public sealed class SideCompanionsAttribute : Attribute
{
    /// <summary>The assembly name of the client companion.</summary>
    public string? Client { get; set; }

    /// <summary>The assembly name of the server companion.</summary>
    public string? Server { get; set; }
}
