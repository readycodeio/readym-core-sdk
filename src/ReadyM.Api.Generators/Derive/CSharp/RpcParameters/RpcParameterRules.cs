using System.Linq;
using Microsoft.CodeAnalysis;
using ReadyM.Api.Generators.Derive.CSharp.Serialization.Network;

namespace ReadyM.Api.Generators.Derive.CSharp.RpcParameters;

/// <summary>Which types a contract may name, and what to say about the others.</summary>
internal static class RpcParameterRules
{
    /// <summary>Why the type cannot be a parameter, or null when it can.</summary>
    public static string? ProblemOf(ITypeSymbol type)
    {
        if (!CSharpFieldSupportRegistry.RpcParameterVisitor.TryGetImpl(type, false, out var impl))
            return $"'{Display(type)}' cannot be sent{Hint(type)}";

        foreach (var value in impl.Values(type))
        {
            if (!CSharpFieldSupportRegistry.NetworkValueSerializeVisitor.TryGetImpl(value, false, out _))
            {
                return RpcEntityParams.IsShape(value, out _, out _)
                    ? $"'{Display(type)}' cannot be sent: a collection cannot hold archetypes or mixins"
                    : $"'{Display(type)}' cannot be sent, because its '{Display(value)}' cannot be{NetworkFallbackTypeSerializationImpl.Hint(value)}";
            }
        }

        return null;
    }

    private static string Hint(ITypeSymbol type)
    {
        if (type.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T)
            return ": send a bool beside it, or a struct that implements INetworkSerializable";

        if (SerializationHelper.IsNativeList(type, out _) || SerializationHelper.IsNativeDictionary(type, out _, out _, out _))
            return $": use '{Display(type)}.ReadOnly'";

        var collections = type.AllInterfaces.Concat(type is INamedTypeSymbol named ? [named] : [])
            .Where(i => i.ContainingNamespace?.ToDisplayString() == "System.Collections.Generic")
            .ToList();

        if (collections.FirstOrDefault(i => i.Name is "IDictionary" or "IReadOnlyDictionary") is { } dictionary)
            return $": use 'IReadOnlyDictionary<{Display(dictionary.TypeArguments[0])}, {Display(dictionary.TypeArguments[1])}>'";

        return collections.FirstOrDefault(i => i.Name == "IEnumerable") is { } items
            ? $": use 'IReadOnlyList<{Display(items.TypeArguments[0])}>'"
            : NetworkFallbackTypeSerializationImpl.Hint(type);
    }

    private static string Display(ITypeSymbol type)
        => type.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat);
}
