using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace ReadyM.Api.Generators.Archetypes;

/// <summary>A kind of member a shape has on one side only.</summary>
internal enum SideMemberKind
{
    /// <summary>A guess at a <c>[Predictable]</c> value, which only a client makes.</summary>
    Guess,
}

/// <summary>
/// What a shape has on only one side, as the class a project for that side generates for it. A member that cannot
/// work on a side is not on that side's surface at all, which is why it is not on the shape: a shape is declared
/// once, in a project both sides compile, and a member put on it is on both.
/// </summary>
/// <remarks>
/// Every member defers to the accessors of the shape that declares the value, the way each member of a shape does, so
/// that a project in another assembly reaches the value without naming the component the declaring assembly keeps it in.
/// <para>
/// What a side has is one list per shape (<see cref="ClientMembers"/>, <see cref="ServerMembers"/>): the generated text
/// is written from it, and whoever asks what a shape has on a side reads the same list.
/// </para>
/// </remarks>
internal static class SideMemberEmitter
{
    /// <summary>The kinds of member the client has.</summary>
    private static readonly ImmutableArray<SideMemberKind> ClientKinds = [SideMemberKind.Guess];

    /// <summary>The kinds of member the server has: none yet.</summary>
    private static readonly ImmutableArray<SideMemberKind> ServerKinds = [];

    public static string ClientClassOf(INamedTypeSymbol shape) => shape.Name + "ClientMembers";

    public static string ServerClassOf(INamedTypeSymbol shape) => shape.Name + "ServerMembers";

    /// <summary>Whether the client has any kind of member, so that a shape can have client members at all.</summary>
    public static bool ClientHasKinds => !ClientKinds.IsEmpty;

    /// <summary>Whether the server has any kind of member, so that a shape can have server members at all.</summary>
    public static bool ServerHasKinds => !ServerKinds.IsEmpty;

    /// <summary>
    /// Every member the client generates for a shape, each on the receiver it is on: the guess at each of its own
    /// <c>[Predictable]</c> values and of those its includes bring, under the names it gives them, on the shape; and the
    /// guess at each it puts on an archetype it extends, on that archetype and on its view. Empty when it has none.
    /// </summary>
    /// <param name="model">The shape, read from this compilation or from the metadata of the assembly that declared it.</param>
    public static ImmutableArray<SideMember> ClientMembers(DeclarationModel model) => Members(model, ClientKinds);

    /// <summary>Every member the server generates for a shape. Empty while the server has no kind of member.</summary>
    public static ImmutableArray<SideMember> ServerMembers(DeclarationModel model) => Members(model, ServerKinds);

    /// <summary>The class of the client's members of a shape, written from <see cref="ClientMembers"/>. Null when it has none.</summary>
    /// <param name="model">The shape, read from this compilation or from the metadata of the assembly that declared it.</param>
    /// <param name="views">Whether the target carries chunk views, which an extended archetype's view is one of.</param>
    public static string? Client(DeclarationModel model, bool views)
        => Write(model, ClientClassOf(model.Symbol), ClientMembers(model), views);

    /// <summary>The class of the server's members of a shape, written from <see cref="ServerMembers"/>. Null when it has none.</summary>
    public static string? Server(DeclarationModel model, bool views)
        => Write(model, ServerClassOf(model.Symbol), ServerMembers(model), views);

    private static ImmutableArray<SideMember> Members(DeclarationModel model, ImmutableArray<SideMemberKind> kinds)
    {
        var members = ImmutableArray.CreateBuilder<SideMember>();

        foreach (var kind in kinds)
        {
            switch (kind)
            {
                case SideMemberKind.Guess:
                    Guesses(model, members);
                    break;
            }
        }

        return members.ToImmutable();
    }

    /// <summary>
    /// One extension block per receiver, in the order the members are listed. A view's block is left out where the target
    /// carries no views, as the view type is not there.
    /// </summary>
    private static string? Write(DeclarationModel model, string name, ImmutableArray<SideMember> members, bool views)
    {
        var written = members.Where(member => views || !member.OnView).ToList();

        if (written.Count == 0)
            return null;

        var writer = new SourceWriter();

        HandleEmitter.File(writer, model);

        writer.Line("/// <exclude />");
        writer.Line(ArchetypeNames.Hidden);

        using (writer.Braces($"{model.Access} static class {name}"))
        {
            for (var at = 0; at < written.Count;)
            {
                var first = written[at];
                var block = written.Skip(at).TakeWhile(member => member.SameReceiver(first)).ToList();

                if (at > 0)
                    writer.Line();

                Block(writer, first, block);
                at += block.Count;
            }
        }

        return writer.ToString();
    }

    private static void Block(SourceWriter writer, SideMember receiver, List<SideMember> members)
    {
        var handle = receiver.OnView ? "view.Handle" : $"{ArchetypeNames.EntityHandle}.Of(shape)";

        using (writer.Braces($"extension(in {receiver.ReceiverType} {(receiver.OnView ? "view" : "shape")})"))
        {
            for (var at = 0; at < members.Count; at++)
            {
                if (at > 0)
                    writer.Line();

                Member(writer, members[at], handle);
            }
        }
    }

    /// <summary>
    /// A guess is a method rather than a setter, because it is not a write and nothing reading the code could otherwise
    /// tell which of the two a line meant.
    /// </summary>
    private static void Member(SourceWriter writer, SideMember member, string handle)
    {
        switch (member.Kind)
        {
            case SideMemberKind.Guess:
                writer.Line("/// <summary>Guesses at the value, inside the callback handed to <c>.Predicting()</c>.</summary>");

                if (member.Hidden)
                    writer.Line(ArchetypeNames.Hidden);

                writer.Line($"public void {member.Name}({member.Type} value)");
                writer.Line($"    => {member.Accessors}.Predict{member.Value}({handle}, value);");
                break;
        }
    }

    /// <summary>
    /// The shape's own values and everything its includes bring under the names it gives them, on the shape; then the
    /// values a mixin puts on each archetype it extends, on the archetype and on its view.
    /// </summary>
    private static void Guesses(DeclarationModel model, ImmutableArray<SideMember>.Builder members)
    {
        var self = model.QualifiedName;

        foreach (var accessor in model.Accessors.Where(accessor => accessor.IsPredictable))
            members.Add(Guess(model.Symbol, self, onView: false, accessor.Name, accessor, model.QualifiedAccessors, hidden: false));

        foreach (var (include, accessor) in model.FlattenedAccessors())
            if (accessor.IsPredictable && accessor.IsExposed)
                members.Add(Guess(model.Symbol, self, onView: false, include.Named(accessor.Name), accessor, include.Accessors, include.IsHidden));

        foreach (var (archetype, prefix) in model.Extends)
        {
            var extended = model.Accessors.Where(accessor => accessor.IsPredictable && accessor.IsExposed).ToList();
            var shape = archetype.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
            var view = ArchetypeNames.QualifiedViewOf(archetype);

            foreach (var accessor in extended)
                members.Add(Guess(archetype, shape, onView: false, prefix + accessor.Name, accessor, model.QualifiedAccessors, hidden: false));

            foreach (var accessor in extended)
                members.Add(Guess(archetype, view, onView: true, prefix + accessor.Name, accessor, model.QualifiedAccessors, hidden: false));
        }
    }

    private static SideMember Guess(
        INamedTypeSymbol receiver,
        string receiverType,
        bool onView,
        string name,
        AccessorModel accessor,
        string accessors,
        bool hidden)
        => new(SideMemberKind.Guess, receiver, receiverType, onView, "Predict" + name, accessor.Name, accessor.Type, accessors, hidden);

    /// <summary>
    /// One generated member: the receiver it is on (a shape, or the view of one), its name, and what its text is made
    /// from. Never part of a pipeline model, as it holds the receiver's symbol.
    /// </summary>
    internal sealed class SideMember(
        SideMemberKind kind,
        INamedTypeSymbol receiver,
        string receiverType,
        bool onView,
        string name,
        string value,
        string type,
        string accessors,
        bool hidden)
    {
        public SideMemberKind Kind { get; } = kind;

        /// <summary>The shape the member is on, or whose view it is on.</summary>
        public INamedTypeSymbol Receiver { get; } = receiver;

        /// <summary>The receiver as the extension block names it: the shape, or its view.</summary>
        public string ReceiverType { get; } = receiverType;

        /// <summary>Whether the member is on the receiver's view rather than on the receiver.</summary>
        public bool OnView { get; } = onView;

        /// <summary>The generated member's name.</summary>
        public string Name { get; } = name;

        /// <summary>What the declaring shape calls the value, which its accessors name the helper after.</summary>
        public string Value { get; } = value;

        public string Type { get; } = type;

        /// <summary>The accessors of the shape that declares the value.</summary>
        public string Accessors { get; } = accessors;

        /// <summary>Whether the declaring shape is hidden, which hides what it brings onto the shape that took it.</summary>
        public bool Hidden { get; } = hidden;

        public bool SameReceiver(SideMember other)
            => OnView == other.OnView && SymbolEqualityComparer.Default.Equals(Receiver, other.Receiver);
    }
}
