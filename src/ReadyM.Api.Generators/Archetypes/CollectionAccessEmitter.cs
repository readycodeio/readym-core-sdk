using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace ReadyM.Api.Generators.Archetypes;

/// <summary>Emits the wrapper a mapping handler is handed for one collection.</summary>
internal static class CollectionAccessEmitter
{
    public static string NameOf(DeclarationModel model, string collection) => model.Name + collection;

    public static string QualifiedNameOf(DeclarationModel model, string collection)
    {
        var ns = ArchetypeNames.NamespaceOf(model.Symbol);
        var name = NameOf(model, collection);

        return ns.Length == 0 ? "global::" + name : $"global::{ns}.{name}";
    }

    /// <summary>The collections a shape holds, declared or named on a component it borrows.</summary>
    public static IEnumerable<(string Name, string? Held, IReadOnlyList<ForwardModel> Members)> Of(DeclarationModel model)
    {
        if (!model.IsReplicated)
            yield break;

        if (model.EmitsComponent)
        {
            foreach (var accessor in model.Accessors.Where(accessor => accessor.IsNativeContainer))
                yield return (accessor.Name, accessor.Type, NativeCollectionForwards.For(accessor, model.Name));

            yield break;
        }

        foreach (var collection in model.Collections)
        {
            var members = model.Forwards.Where(forward => forward.Name.Contains(collection)).ToList();

            yield return (collection, HeldAs(members, collection), members);
        }
    }

    /// <summary>What the component holds a borrowed collection in, read off its whole-collection setter.</summary>
    private static string? HeldAs(IReadOnlyList<ForwardModel> members, string collection)
    {
        foreach (var member in members)
            if (member.Name == "Set" + collection && member.Parameters.Count == 1)
                return member.Parameters[0].Type;

        return null;
    }

    public static void Emit(StringBuilder sb, DeclarationModel model)
    {
        foreach (var (collection, _, members) in Of(model))
            One(sb, model, collection, members);
    }

    private static void One(
        StringBuilder sb,
        DeclarationModel model,
        string collection,
        IReadOnlyList<ForwardModel> members)
    {
        var name = NameOf(model, collection);
        var handle = ArchetypeNames.EntityHandle;

        sb.AppendLine($"""

/// <summary>The {collection} collection of a {model.Name}.</summary>
""");

        if (model.IsHidden)
            sb.AppendLine($"""
{ArchetypeNames.Hidden}
""");

        sb.AppendLine($$"""
#if NET
{{model.Access}} readonly ref struct {{name}}
#else
{{model.Access}} readonly struct {{name}}
#endif
{
    private readonly {{handle}} _handle;

    /// <exclude />
    public {{name}}(in {{handle}} handle) => _handle = handle;
""");

        foreach (var forward in members)
            Member(sb, forward, collection, model.QualifiedAccessors);

        sb.AppendLine("""
}
""");
    }

    /// <summary>The member as a collection reads it, with the value name taken back out.</summary>
    private static void Member(StringBuilder sb, ForwardModel forward, string value, string accessors)
    {
        var name = forward.Name.Replace(value, string.Empty);
        var call = $"{accessors}.{forward.Name}";

        if (forward.IsProperty)
        {
            sb.AppendLine($"""

    public {forward.ReturnType} {name} => {call}(_handle);
""");
            return;
        }

        sb.AppendLine($"""

    public {forward.Declaration(name)}
        => {call}(_handle{forward.Separator}{forward.Arguments});
""");
    }
}
