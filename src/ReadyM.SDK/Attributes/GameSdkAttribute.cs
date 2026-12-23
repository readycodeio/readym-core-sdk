using System.ComponentModel;

namespace ReadyM.SDK.Attributes;

/// <summary>
/// On an assembly of the mod that is a game's SDK. Its public types are named without an import in a mod written in Lua,
/// as ReadyM's own are.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
[AttributeUsage(AttributeTargets.Assembly)]
public sealed class GameSdkAttribute : Attribute;
