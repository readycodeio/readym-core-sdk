namespace ReadyM.SDK.Attributes;

/// <summary>Declares a struct as an archetype mixin.</summary>
/// <param name="replication">
/// Whether its values are sent to the other players when it is on a networked archetype, and who may write them.
/// <see cref="Attributes.Replication.None"/> keeps them on the half that wrote them.
/// </param>
[AttributeUsage(AttributeTargets.Struct)]
public class ArchetypeMixinAttribute(Replication replication) : Attribute
{
    public Replication Replication { get; } = replication;

    /// <summary>
    /// Whether other mods can use it, in any language: an exported one is held by the server, described to every mod by
    /// name, and may hold only what every language can read: numbers, booleans, strings, enums, and structs of those.
    /// Only an SDK 2.0 mod exports. Not the same as <c>public</c>, which is about C# code alone.
    /// </summary>
    public bool Exported { get; set; }

    /// <summary>How its changes travel, when it replicates.</summary>
    public Delivery Delivery { get; set; } = Delivery.Reliable;
}
