using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace ReadyM.Api.Generators.Archetypes;

/// <summary>
/// The contract a component carries so the runtime's policy directory can find its policy. The
/// declaration lives on the shape; this is how it reaches the component the shape generates.
/// </summary>
internal static class PropagationContracts
{
    private const string Tags = "global::ReadyM.Api.Mapping.Tags.";

    public static string? Of(Replication? replication) => replication switch
    {
        Replication.Anyone => Tags + "IAlwaysPropagates",
        Replication.ServerAuthoritative => Tags + "IServerAuthoritative",
        Replication.OwnershipBased => Tags + "IOwnershipBased",
        _ => null
    };

    /// <summary>The tag of an event's native data, which decides whether the game reports the event and whether it does it.</summary>
    public static string Of(Propagation propagation) => propagation switch
    {
        Propagation.AllDirections => Tags + "IAlwaysPropagates",
        Propagation.GameToEcs => Tags + "IAlwaysPropagatesToEcsOnly",
        Propagation.EcsToGame => Tags + "IAlwaysPropagatesToGameOnly",
        Propagation.OwnershipBased => Tags + "IOwnershipBased",
        _ => throw new System.ArgumentOutOfRangeException(nameof(propagation), propagation, "Unhandled propagation of an event.")
    };

    /// <summary>The mapping tags of an event that a struct implements.</summary>
    public static List<string> EventTagsOf(INamedTypeSymbol data)
    {
        var known = System.Enum.GetValues(typeof(Propagation)).Cast<Propagation>().Select(Of).ToList();

        return [.. data.AllInterfaces.Select(i => i.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)).Where(known.Contains)];
    }

    public static string ShortName(string tag) => tag.Substring(tag.LastIndexOf('.') + 1);

    /// <summary>The propagation a Replication leaves no choice about, or null when the event says which it is.</summary>
    public static Propagation? ForcedBy(Replication? replication) => replication switch
    {
        Replication.ServerAuthoritative => Propagation.EcsToGame,
        Replication.OwnershipBased => Propagation.OwnershipBased,
        _ => null
    };
}

/// <summary>Mirrors <c>ReadyM.SDK.Attributes.Propagation</c>, which a generator cannot reference.</summary>
internal enum Propagation
{
    AllDirections,
    GameToEcs,
    EcsToGame,
    OwnershipBased
}
