using System.ComponentModel;

namespace ReadyM.SDK.Server.Entities;

/// <summary>
/// On a type generated from a shape some mod declared: the name the host knows the shape by, which is also its
/// component's. Written by the generator, never by hand.
/// </summary>
[AttributeUsage(AttributeTargets.Struct)]
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class DeclaredShapeAttribute(string name) : Attribute
{
    public string Name { get; } = name;
}
