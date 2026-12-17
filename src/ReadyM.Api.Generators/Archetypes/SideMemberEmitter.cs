using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace ReadyM.Api.Generators.Archetypes;

/// <summary>
/// What a shape has on only one side, as the class a project for that side generates for it. A member that cannot
/// work on a side is not on that side's surface at all, which is why it is not on the shape: a shape is declared
/// once, in a project both sides compile, and a member put on it is on both.
/// </summary>
/// <remarks>
/// Every member defers to the accessors of the shape that declares the value, the way each member of a shape does, so
/// that a project in another assembly reaches the value without naming the component the declaring assembly keeps it in.
/// </remarks>
internal static class SideMemberEmitter
{
    public static string ClientClassOf(INamedTypeSymbol shape) => shape.Name + "ClientMembers";

    /// <summary>
    /// The client's members of a shape: the guess at each of its <c>[Predictable]</c> values, as extension members,
    /// under the names the shape's own accessors had. Null when the shape has none.
    /// </summary>
    /// <param name="model">The shape, read from this compilation or from the metadata of the assembly that declared it.</param>
    /// <param name="views">Whether the target carries chunk views, which an extended archetype's view is one of.</param>
    public static string? Client(DeclarationModel model, bool views)
    {
        var onShape = Own(model);
        var extended = Extended(model);

        if (onShape.Count == 0 && extended.Count == 0)
            return null;

        var writer = new SourceWriter();

        HandleEmitter.File(writer, model);

        writer.Line("/// <exclude />");
        writer.Line(ArchetypeNames.Hidden);

        using (writer.Braces($"{model.Access} static class {ClientClassOf(model.Symbol)}"))
        {
            if (onShape.Count > 0)
                Block(writer, $"in {model.QualifiedName} shape", $"{ArchetypeNames.EntityHandle}.Of(shape)", onShape);

            foreach (var (archetype, guesses) in extended)
            {
                writer.Line();
                Block(
                    writer,
                    $"in {archetype.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)} shape",
                    $"{ArchetypeNames.EntityHandle}.Of(shape)",
                    guesses);

                if (!views)
                    continue;

                writer.Line();
                Block(writer, $"in {ArchetypeNames.QualifiedViewOf(archetype)} view", "view.Handle", guesses);
            }
        }

        return writer.ToString();
    }

    /// <summary>
    /// The names of the members <see cref="Client"/> generates for a shape, each once: its own guesses, the ones its includes
    /// bring under the names it gives them, and the ones it puts on each archetype it extends. Empty when it generates none.
    /// </summary>
    public static ImmutableArray<string> ClientNames(DeclarationModel model)
        => [.. Own(model).Concat(Extended(model).SelectMany(extended => extended.Guesses)).Select(guess => guess.Member).Distinct()];

    /// <summary>What only the server has of a shape. Nothing yet.</summary>
    public static string? Server(DeclarationModel model) => null;

    /// <summary>
    /// A guess is a method rather than a setter, because it is not a write and nothing reading the code could otherwise
    /// tell which of the two a line meant.
    /// </summary>
    private static void Block(SourceWriter writer, string receiver, string handle, IReadOnlyList<Guess> guesses)
    {
        using (writer.Braces($"extension({receiver})"))
        {
            for (var at = 0; at < guesses.Count; at++)
            {
                var guess = guesses[at];

                if (at > 0)
                    writer.Line();

                writer.Line("/// <summary>Guesses at the value, inside the callback handed to <c>.Predicting()</c>.</summary>");

                if (guess.Hidden)
                    writer.Line(ArchetypeNames.Hidden);

                writer.Line($"public void {guess.Member}({guess.Type} value)");
                writer.Line($"    => {guess.Accessors}.Predict{guess.Value}({handle}, value);");
            }
        }
    }

    /// <summary>The shape's own values, then everything its includes bring under the names it gives them.</summary>
    private static List<Guess> Own(DeclarationModel model)
    {
        var guesses = new List<Guess>();

        foreach (var accessor in model.Accessors.Where(accessor => accessor.IsPredictable))
            guesses.Add(new Guess(accessor.Name, accessor.Name, accessor.Type, model.QualifiedAccessors, hidden: false));

        foreach (var (include, accessor) in model.FlattenedAccessors())
            if (accessor.IsPredictable && accessor.IsExposed)
                guesses.Add(new Guess(
                    include.Named(accessor.Name), accessor.Name, accessor.Type, include.Accessors, include.IsHidden));

        return guesses;
    }

    /// <summary>The values a mixin puts on each archetype it extends, which the archetype and its view then have.</summary>
    private static List<(INamedTypeSymbol Archetype, List<Guess> Guesses)> Extended(DeclarationModel model)
    {
        var extended = new List<(INamedTypeSymbol, List<Guess>)>();

        foreach (var (archetype, prefix) in model.Extends)
        {
            var guesses = model.Accessors
                .Where(accessor => accessor.IsPredictable && accessor.IsExposed)
                .Select(accessor => new Guess(prefix + accessor.Name, accessor.Name, accessor.Type, model.QualifiedAccessors, hidden: false))
                .ToList();

            if (guesses.Count > 0)
                extended.Add((archetype, guesses));
        }

        return extended;
    }

    /// <summary>One guess: the name it is made under, and the accessors of the shape that declares the value it goes to.</summary>
    private sealed class Guess(string name, string value, string type, string accessors, bool hidden)
    {
        /// <summary>The generated member, which is what <see cref="ClientNames"/> lists.</summary>
        public string Member { get; } = "Predict" + name;

        /// <summary>What the declaring shape calls the value, which its accessors name the helper after.</summary>
        public string Value { get; } = value;

        public string Type { get; } = type;

        public string Accessors { get; } = accessors;

        /// <summary>Whether the declaring shape is hidden, which hides what it brings onto the shape that took it.</summary>
        public bool Hidden { get; } = hidden;
    }
}
