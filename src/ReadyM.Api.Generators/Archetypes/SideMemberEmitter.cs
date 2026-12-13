using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace ReadyM.Api.Generators.Archetypes;

/// <summary>
/// What a shape has on only one side, as the class a project for that side generates for it. A member that cannot
/// work on a side is not on that side's surface at all, which is why it is not on the shape: a shape is declared
/// once, in a project both sides compile, and a member put on it is on both.
/// </summary>
internal static class SideMemberEmitter
{
    private const string ClientAccess = "global::ReadyM.SDK.Client.ClientAccess";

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
                writer.Line($"public void Predict{guess.Name}({guess.Type} value)");
                writer.Line($"    => {ClientAccess}.Predict({handle}, {guess.Entry}, value, \"{guess.Member}\");");
            }
        }
    }

    /// <summary>The shape's own values, then everything its includes bring under the names it gives them.</summary>
    private static List<Guess> Own(DeclarationModel model)
    {
        var guesses = new List<Guess>();

        foreach (var accessor in model.Accessors.Where(accessor => accessor.IsPredictable))
            guesses.Add(Guess.Of(accessor, accessor.Name, model.QualifiedComponent, model.Name));

        var components = new Dictionary<string, string>();

        foreach (var (include, accessor) in model.FlattenedAccessors())
        {
            if (!accessor.IsPredictable || !accessor.IsExposed)
                continue;

            // What the include's shape calls its component, which the shape that took it cannot be asked.
            var key = include.TypeName;

            if (!components.TryGetValue(key, out var component))
                components[key] = component = DeclarationModel.For(include.Type).QualifiedComponent;

            guesses.Add(Guess.Of(accessor, include.Named(accessor.Name), component, include.Type.Name));
        }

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
                .Select(accessor => Guess.Of(accessor, prefix + accessor.Name, model.QualifiedComponent, model.Name))
                .ToList();

            if (guesses.Count > 0)
                extended.Add((archetype, guesses));
        }

        return extended;
    }

    /// <summary>One guess: the name it is made under, and what it writes.</summary>
    private sealed class Guess(string name, string type, string entry, string member)
    {
        public string Name { get; } = name;

        public string Type { get; } = type;

        /// <summary>The field of the declaring shape's component the guess goes into.</summary>
        public string Entry { get; } = entry;

        /// <summary>The value as its declaring shape names it, so a guess that cannot be made says which one it was about.</summary>
        public string Member { get; } = member;

        public static Guess Of(AccessorModel accessor, string name, string component, string declaring)
            => new(name, accessor.Type, $"{component}.Fields.{accessor.FieldEntry}", $"{declaring}.{accessor.Name}");
    }
}
