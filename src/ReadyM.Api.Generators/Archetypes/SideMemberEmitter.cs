using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;

namespace ReadyM.Api.Generators.Archetypes;

/// <summary>A kind of member a shape has on one side only.</summary>
internal enum SideMemberKind
{
    /// <summary>A guess at a <c>[Predictable]</c> value, which only a client makes.</summary>
    Guess,

    /// <summary>
    /// The walk by view: the <c>GetEnumerator</c> a plain foreach over the side's query of the shape binds, which yields
    /// the shape's view. Each side has its own, as each half has its own query type.
    /// </summary>
    Walk,
}

/// <summary>What a side member is on.</summary>
internal enum SideReceiver
{
    /// <summary>The shape.</summary>
    Shape,

    /// <summary>The shape's view.</summary>
    View,

    /// <summary>The side's query of the shape.</summary>
    Query,

    /// <summary>The side's scoped query of the shape.</summary>
    ScopedQuery,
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
    private static readonly ImmutableArray<SideMemberKind> ClientKinds = [SideMemberKind.Guess, SideMemberKind.Walk];

    /// <summary>The kinds of member the server has.</summary>
    private static readonly ImmutableArray<SideMemberKind> ServerKinds = [SideMemberKind.Walk];

    public static string ClientClassOf(INamedTypeSymbol shape) => shape.Name + "ClientMembers";

    public static string ServerClassOf(INamedTypeSymbol shape) => shape.Name + "ServerMembers";

    /// <summary>Whether the client has any kind of member, so that a shape can have client members at all.</summary>
    public static bool ClientHasKinds => !ClientKinds.IsEmpty;

    /// <summary>Whether the server has any kind of member, so that a shape can have server members at all.</summary>
    public static bool ServerHasKinds => !ServerKinds.IsEmpty;

    /// <summary>
    /// Every member the client generates for a shape, each on the receiver it is on: the guess at each of its own
    /// <c>[Predictable]</c> values and of those its includes bring, under the names it gives them, on the shape; the
    /// guess at each it puts on an archetype it extends, on that archetype and on its view; and the walk by view, on the
    /// client's query of the shape, when the shape has a view. Empty when it has none.
    /// </summary>
    /// <param name="model">The shape, read from this compilation or from the metadata of the assembly that declared it.</param>
    /// <param name="viewed">
    /// Whether the shape has a view, which the walk yields: for a shape of this compilation, whether the target carries
    /// views; for one read from metadata, whether its assembly has the view.
    /// </param>
    public static ImmutableArray<SideMember> ClientMembers(DeclarationModel model, bool viewed)
        => Members(model, ClientKinds, SdkRuntime.ClientQuery, viewed);

    /// <summary>Every member the server generates for a shape: the walk by view, when the shape has a view.</summary>
    /// <param name="model">The shape.</param>
    /// <param name="viewed">See <see cref="ClientMembers"/>.</param>
    public static ImmutableArray<SideMember> ServerMembers(DeclarationModel model, bool viewed)
        => Members(model, ServerKinds, SdkRuntime.ServerQuery, viewed);

    /// <summary>The class of the client's members of a shape, written from <see cref="ClientMembers"/>. Null when it has none.</summary>
    /// <param name="model">The shape, read from this compilation or from the metadata of the assembly that declared it.</param>
    /// <param name="views">Whether the target carries chunk views, which an extended archetype's view is one of.</param>
    /// <param name="viewed">Whether the shape has a view (see <see cref="ClientMembers"/>).</param>
    public static string? Client(DeclarationModel model, bool views, bool viewed)
        => Write(model, ClientClassOf(model.Symbol), ClientMembers(model, viewed), views);

    /// <summary>The class of the server's members of a shape, written from <see cref="ServerMembers"/>. Null when it has none.</summary>
    public static string? Server(DeclarationModel model, bool views, bool viewed)
        => Write(model, ServerClassOf(model.Symbol), ServerMembers(model, viewed), views);

    private static ImmutableArray<SideMember> Members(
        DeclarationModel model,
        ImmutableArray<SideMemberKind> kinds,
        SdkRuntime.QueryTarget query,
        bool viewed)
    {
        var members = ImmutableArray.CreateBuilder<SideMember>();

        foreach (var kind in kinds)
        {
            switch (kind)
            {
                case SideMemberKind.Guess:
                    Guesses(model, members);
                    break;

                case SideMemberKind.Walk:
                    if (viewed)
                    {
                        members.Add(Walk(model, query.Qualified, SideReceiver.Query));
                        members.Add(Walk(model, query.Scoped, SideReceiver.ScopedQuery));
                    }
                    break;
            }
        }

        return members.ToImmutable();
    }

    /// <summary>
    /// One extension block per receiver, in the order the members are listed. A block on a view or a query is left out
    /// where the target carries no views, as the view type is not there.
    /// </summary>
    private static string? Write(DeclarationModel model, string name, ImmutableArray<SideMember> members, bool views)
    {
        var written = members.Where(member => views || member.Receives == SideReceiver.Shape).ToList();

        if (written.Count == 0)
            return null;

        var sb = new StringBuilder();

        HandleEmitter.File(sb, model);

        sb.AppendLine($$"""
/// <exclude />
{{ArchetypeNames.Hidden}}
{{model.Access}} static class {{name}}
{
""");

        for (var at = 0; at < written.Count;)
        {
            var first = written[at];
            var block = written.Skip(at).TakeWhile(member => member.SameReceiver(first)).ToList();

            if (at > 0)
                sb.AppendLine();

            Block(sb, first, block);
            at += block.Count;
        }

        sb.AppendLine("""
}
""");

        return sb.ToString();
    }

    private static void Block(StringBuilder sb, SideMember receiver, List<SideMember> members)
    {
        var (header, handle) = receiver.Receives switch
        {
            SideReceiver.View => ($"in {receiver.ReceiverType} view", "view.Handle"),
            SideReceiver.Query or SideReceiver.ScopedQuery => ($"{receiver.ReceiverType} query", string.Empty),
            _ => ($"in {receiver.ReceiverType} shape", $"{ArchetypeNames.EntityHandle}.Of(shape)"),
        };

        sb.AppendLine($$"""
    extension({{header}})
    {
""");

        for (var at = 0; at < members.Count; at++)
        {
            if (at > 0)
                sb.AppendLine();

            Member(sb, members[at], handle);
        }

        sb.AppendLine("""
    }
""");
    }

    /// <summary>
    /// A guess is a method rather than a setter, because it is not a write and nothing reading the code could otherwise
    /// tell which of the two a line meant.
    /// </summary>
    private static void Member(StringBuilder sb, SideMember member, string handle)
    {
        switch (member.Kind)
        {
            case SideMemberKind.Guess:
                sb.AppendLine("""
        /// <summary>Guesses at the value, inside the callback handed to <c>.Predicting()</c>.</summary>
""");

                if (member.Hidden)
                    sb.AppendLine($"""
        {ArchetypeNames.Hidden}
""");

                sb.AppendLine($"""
        public void {member.Name}({member.Type} value)
            => {member.Accessors}.Predict{member.Value}({handle}, value);
""");
                break;

            case SideMemberKind.Walk:
                var enumerator = member.Receives == SideReceiver.ScopedQuery
                    ? $"{ChunkNames.ScopedViewEnumerator}<{member.Type}>"
                    : $"{ChunkNames.ChunkQuery}<{member.Type}>.Enumerator";

                sb.AppendLine($"""
        /// <summary>
        /// Walks the query by view, which is what a plain foreach over it does: the loop variable is the view,
        /// valid only inside the loop. <c>.Entities()</c> walks it by entity instead.
        /// </summary>
        {ArchetypeNames.Hidden}
        public {enumerator} {member.Name}()
            => query.Chunks<{member.Type}>();
""");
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
            members.Add(Guess(model.Symbol, self, SideReceiver.Shape, accessor.Name, accessor, model.QualifiedAccessors, hidden: false));

        foreach (var (include, accessor) in model.FlattenedAccessors())
            if (accessor.IsPredictable && accessor.IsExposed)
                members.Add(Guess(model.Symbol, self, SideReceiver.Shape, include.Named(accessor.Name), accessor, include.Accessors, include.IsHidden));

        foreach (var (archetype, prefix) in model.Extends)
        {
            var extended = model.Accessors.Where(accessor => accessor.IsPredictable && accessor.IsExposed).ToList();
            var shape = archetype.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
            var view = ArchetypeNames.QualifiedViewOf(archetype);

            foreach (var accessor in extended)
                members.Add(Guess(archetype, shape, SideReceiver.Shape, prefix + accessor.Name, accessor, model.QualifiedAccessors, hidden: false));

            foreach (var accessor in extended)
                members.Add(Guess(archetype, view, SideReceiver.View, prefix + accessor.Name, accessor, model.QualifiedAccessors, hidden: false));
        }
    }

    private static SideMember Guess(
        INamedTypeSymbol receiver,
        string receiverType,
        SideReceiver receives,
        string name,
        AccessorModel accessor,
        string accessors,
        bool hidden)
        => new(SideMemberKind.Guess, receiver, receiverType, receives, "Predict" + name, accessor.Name, accessor.Type, accessors, hidden);

    /// <summary>
    /// The walk by view, on the side's query of the shape. Its type is the view it yields; it reads nothing through the
    /// accessors, as the view does that.
    /// </summary>
    private static SideMember Walk(DeclarationModel model, string query, SideReceiver receiver)
        => new(
            SideMemberKind.Walk,
            model.Symbol,
            $"{query}<{model.QualifiedName}>",
            receiver,
            "GetEnumerator",
            value: string.Empty,
            ArchetypeNames.QualifiedViewOf(model.Symbol),
            accessors: string.Empty,
            hidden: true);

    /// <summary>
    /// One generated member: the receiver it is on (a shape, the view of one, or the side's query of one), its name, and
    /// what its text is made from. Never part of a pipeline model, as it holds the receiver's symbol.
    /// </summary>
    internal sealed class SideMember(
        SideMemberKind kind,
        INamedTypeSymbol receiver,
        string receiverType,
        SideReceiver receives,
        string name,
        string value,
        string type,
        string accessors,
        bool hidden)
    {
        public SideMemberKind Kind { get; } = kind;

        /// <summary>The shape the member is on, or whose view or query it is on.</summary>
        public INamedTypeSymbol Receiver { get; } = receiver;

        /// <summary>The receiver as the extension block names it: the shape, its view, or the side's query of it.</summary>
        public string ReceiverType { get; } = receiverType;

        /// <summary>What the member is on.</summary>
        public SideReceiver Receives { get; } = receives;

        /// <summary>The generated member's name.</summary>
        public string Name { get; } = name;

        /// <summary>What the declaring shape calls the value, which its accessors name the helper after.</summary>
        public string Value { get; } = value;

        /// <summary>The value's type, or for the walk, the view it yields.</summary>
        public string Type { get; } = type;

        /// <summary>The accessors of the shape that declares the value.</summary>
        public string Accessors { get; } = accessors;

        /// <summary>Whether the declaring shape is hidden, which hides what it brings onto the shape that took it.</summary>
        public bool Hidden { get; } = hidden;

        /// <summary>How a message names the member: <c>Receiver.Member</c>, or for the walk, the loop that binds it.</summary>
        public string Display => Kind == SideMemberKind.Walk
            ? $"the walk by view of {Receiver.Name} (a plain foreach over its query)"
            : $"{Receiver.Name}.{Name}";

        public bool SameReceiver(SideMember other)
            => Receives == other.Receives && SymbolEqualityComparer.Default.Equals(Receiver, other.Receiver);
    }
}
