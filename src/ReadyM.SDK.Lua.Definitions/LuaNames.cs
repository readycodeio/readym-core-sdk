using Microsoft.CodeAnalysis;

namespace ReadyM.SDK.Lua.Definitions;

internal static class LuaNames
{
    internal static string Name(INamedTypeSymbol type) =>
        type is { TypeKind: TypeKind.Interface, Name: ['I', >= 'A' and <= 'Z', ..] } ? type.Name[1..] : type.Name;

    internal static bool Identifier(string name) =>
        name.Length > 0 && !char.IsAsciiDigit(name[0]) && name.All(c => char.IsAsciiLetterOrDigit(c) || c == '_') &&
        name is not ("and" or "break" or "do" or "else" or "elseif" or "end" or "false" or "for" or "function"
            or "goto" or "if" or "in" or "local" or "nil" or "not" or "or" or "repeat" or "return" or "then"
            or "true" or "until" or "while");

    internal static string Type(ITypeSymbol type, SdkMetadata sdk, bool expandDelegates = true)
    {
        var result = NonNullable(type, sdk, expandDelegates);
        return type.NullableAnnotation == NullableAnnotation.Annotated && result != "any" && !result.EndsWith("|nil")
            ? result + "|nil" : result;
    }

    private static string NonNullable(ITypeSymbol type, SdkMetadata sdk, bool expandDelegates)
    {
        if (type is IArrayTypeSymbol array) return $"table<integer, {Type(array.ElementType, sdk, expandDelegates)}>";
        if (type is not INamedTypeSymbol named || type.TypeKind == TypeKind.Error) return "any";
        switch (named.SpecialType)
        {
            case SpecialType.System_Boolean: return "boolean";
            case SpecialType.System_String: return "string";
            case SpecialType.System_Char:
            case >= SpecialType.System_SByte and <= SpecialType.System_UInt64: return "integer";
            case SpecialType.System_Single or SpecialType.System_Double or SpecialType.System_Decimal: return "number";
            case SpecialType.System_Object: return "any";
        }
        if (named.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T)
            return NonNullable(named.TypeArguments[0], sdk, expandDelegates) + "|nil";
        if (named.Name is "EntityQuery" or "ScopedQuery" &&
            named.ContainingNamespace.ToDisplayString() is "ReadyM.SDK.Server.Entities" or "ReadyM.SDK.Client.Entities" &&
            named.TypeArguments is [INamedTypeSymbol row] && LuaDefinitions.Shape(row) &&
            sdk.Types.ContainsKey(Name(row)))
            return (named.Name == "EntityQuery" ? "__ReadyMQuery_" : "__ReadyMScopedQuery_") + Name(row);
        if (named.TypeArguments.Length == 1 && named.Name is "List" or "IList" or "IReadOnlyList" or "IEnumerable")
            return $"table<integer, {Type(named.TypeArguments[0], sdk, expandDelegates)}>";
        if (named.TypeArguments.Length == 2 && named.Name is "Dictionary" or "IDictionary" or "IReadOnlyDictionary")
            return $"table<{Type(named.TypeArguments[0], sdk, expandDelegates)}, {Type(named.TypeArguments[1], sdk, expandDelegates)}>";
        if (named.AllInterfaces.Any(i => i.Name == "INativeString")) return "string";
        if (named.DelegateInvokeMethod is { } invoke)
            return expandDelegates ? "(" + Signature(invoke, sdk, null, false, delegateSignature: true) + ")" : "function";

        var name = Name(named);
        return sdk.Types.TryGetValue(name, out var shown) && SymbolEqualityComparer.Default.Equals(shown, named)
            ? name : "any";
    }

    internal static IEnumerable<string> MethodSignatures(IMethodSymbol method, SdkMetadata sdk, string? receiver, bool extension)
    {
        yield return Signature(method, sdk, receiver, extension);
        int inputs = method.Parameters.Length;
        while (inputs > 0 && method.Parameters[inputs - 1].RefKind == RefKind.Out)
            inputs--;
        if (inputs < method.Parameters.Length)
            yield return Signature(method, sdk, receiver, extension, inputCount: inputs);
    }

    internal static string Signature(IMethodSymbol method, SdkMetadata sdk, string? receiver, bool extension,
        bool delegateSignature = false, int? inputCount = null)
    {
        var args = new List<string>();
        if (receiver != null) args.Add("self:" + receiver);
        foreach (var parameter in method.Parameters.Take(inputCount ?? method.Parameters.Length).Skip(extension ? 1 : 0))
        {
            string name = Identifier(parameter.Name) && parameter.Name != "self" ? parameter.Name : "arg" + parameter.Ordinal;
            var type = parameter.Type;
            string ParameterType(ITypeSymbol t)
            {
                string original = Type(t, sdk, expandDelegates: !delegateSignature);
                if (delegateSignature || parameter.RefKind == RefKind.Out || original == "any" ||
                    !sdk.Conversions.Contains(t)) return original;
                var accepted = sdk.Conversions[t].Select(source => Type(source, sdk))
                    .Where(s => s != "any" && s != original).Distinct().Order(StringComparer.Ordinal);
                return string.Join("|", accepted.Prepend(original));
            }
            args.Add(parameter.IsParams && type is IArrayTypeSymbol array
                ? "...:" + ParameterType(array.ElementType)
                : name + (parameter.IsOptional ? "?:" : ":") + ParameterType(type));
        }
        string returns = method.MethodKind == MethodKind.Constructor ? ":" + Name(method.ContainingType)
            : method.ReturnsVoid ? "" : ":" + Type(method.ReturnType, sdk, expandDelegates: !delegateSignature);
        if (inputCount is int count)
            foreach (var output in method.Parameters.Skip(count))
                returns += (returns.Length == 0 ? ":" : ",") + Type(output.Type, sdk);
        return $"fun({string.Join(", ", args)}){returns}";
    }
}
