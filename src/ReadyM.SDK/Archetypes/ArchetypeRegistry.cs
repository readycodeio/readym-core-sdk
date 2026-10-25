using System.ComponentModel;

namespace ReadyM.SDK.Archetypes;

/// <summary>What each archetype gains from the mods that are loaded, which is what creating one carries.</summary>
// FixMe(2026-10-18-twins-archetypes): a stateful static, filled by generated code from module initializers. The
// shapes, their tags and their extensions become archetype registrations, and this goes.
[EditorBrowsable(EditorBrowsableState.Never)]
public static class ArchetypeRegistry
{
    private static readonly Dictionary<Type, List<(Type Shape, ComponentSet Components)>> Added = [];
    private static readonly Dictionary<Type, ComponentSet> Resolved = [];

    private static readonly Dictionary<ComponentSet, Type> Shapes = new(ByReference.Instance);

    private static readonly Dictionary<Type, List<Type>> Tagged = [];

    private static readonly HashSet<Type> AllDeclared = [];

#if NET
    private static readonly Lock Gate = new();
#else
    private static readonly object Gate = new();
#endif

    /// <summary>Called by generated code for a shape's [Tag]s. Safe to call more than once.</summary>
    public static void Tag(Type archetype, params Type[] tags)
    {
        lock (Gate)
        {
            if (!Tagged.TryGetValue(archetype, out var held))
                Tagged[archetype] = held = [];

            foreach (var tag in tags)
                if (!held.Contains(tag))
                    held.Add(tag);
        }
    }

    internal static IReadOnlyList<Type> TaggedShapes()
    {
        lock (Gate)
            return [.. Tagged.Keys];
    }

    /// <summary>Called by generated code for every [Archetype], so the SDK knows one exists.</summary>
    public static void Declare(Type archetype)
    {
        lock (Gate)
            AllDeclared.Add(archetype);
    }

    /// <summary>Every [Archetype] the loaded mods declared.</summary>
    internal static IReadOnlyList<Type> Declared()
    {
        lock (Gate)
            return [.. AllDeclared];
    }

    /// <summary>The tags a shape declared, in the order it declared them.</summary>
    internal static IReadOnlyList<Type> TagsFor(Type archetype)
    {
        lock (Gate)
            return Tagged.TryGetValue(archetype, out var held) ? [.. held] : [];
    }

    /// <summary>Called by generated code for each [Extends]. Safe to call more than once for the same pair.</summary>
    /// <param name="shape">The shape that added them, which is what says whose components they are.</param>
    public static void Extend(Type archetype, Type shape, ComponentSet components)
    {
        lock (Gate)
        {
            if (!Added.TryGetValue(archetype, out var sets))
                Added[archetype] = sets = [];

            if (!sets.Contains((shape, components)))
                sets.Add((shape, components));

            Resolved.Remove(archetype);
        }
    }

    /// <summary>Only the added components the SDK generated.</summary>
    internal static IReadOnlyList<Type> GeneratedAddedTo(Type archetype)
    {
        lock (Gate)
        {
            if (!Added.TryGetValue(archetype, out var sets))
                return [];

            return
            [
                .. sets.SelectMany(entry => entry.Components.Types
                    .Where(component => component.Assembly == entry.Shape.Assembly))
            ];
        }
    }

    internal static IReadOnlyList<Type> Extended()
    {
        lock (Gate)
            return [.. Added.Keys];
    }

    internal static ComponentSet AddedTo(Type archetype)
    {
        lock (Gate)
        {
            return Added.TryGetValue(archetype, out var sets) && sets.Count > 0
                ? ComponentSet.Combine([.. sets.Select(entry => entry.Components)])
                : ComponentSet.Empty;
        }
    }

    /// <summary>The archetype's own components plus everything added to it.</summary>
    internal static ComponentSet SetFor(Type archetype, ComponentSet own)
    {
        lock (Gate)
        {
            if (Resolved.TryGetValue(archetype, out var cached))
                return cached;

            if (!Added.TryGetValue(archetype, out var sets))
                return Named(archetype, own);

            var all = new ComponentSet[sets.Count + 1];

            all[0] = own;

            for (var i = 0; i < sets.Count; i++)
                all[i + 1] = sets[i].Components;

            return Named(archetype, ComponentSet.Archetype(own.Replicated, all));
        }
    }

    /// <summary>The shape a set belongs to, or null for one nothing declared.</summary>
    internal static Type? ShapeOf(ComponentSet components)
    {
        lock (Gate)
            return Shapes.TryGetValue(components, out var shape) ? shape : null;
    }

    private static ComponentSet Named(Type archetype, ComponentSet components)
    {
        Shapes[components] = archetype;
        return Resolved[archetype] = components;
    }

    // Not ReferenceEqualityComparer, which netstandard2.0 does not have.
    private sealed class ByReference : IEqualityComparer<ComponentSet>
    {
        internal static readonly ByReference Instance = new();

        public bool Equals(ComponentSet? left, ComponentSet? right) => ReferenceEquals(left, right);

        public int GetHashCode(ComponentSet set) => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(set);
    }
}