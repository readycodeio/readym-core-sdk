using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ReadyM.Api.Generators;

internal static class DeriveDiscoverUtils
{
    internal sealed class TargetCandidate(
        bool isExternal,
        INamedTypeSymbol symbol,
        AttributeData? attribute,
        Location? location,
        GeneratorSyntaxContext? context,
        IReadOnlyList<AttributeData>? fieldAttributes = null)
    {
        public bool IsExternal { get; } = isExternal;
        public INamedTypeSymbol Symbol { get; } = symbol;
        public AttributeData? Attribute { get; } = attribute;
        public Location? Location { get; } = location;
        public GeneratorSyntaxContext? Context { get; } = context;
        public IReadOnlyList<AttributeData>? FieldAttributes { get; } = fieldAttributes;
    }
    
    internal sealed class AssemblyFieldAttributeCandidate(
        INamedTypeSymbol forType,
        string? forField,
        AttributeData attribute)
    {
        public INamedTypeSymbol ForType { get; } = forType;
        public string? ForField { get; } = forField;
        public AttributeData Attribute { get; } = attribute;
    }

    /// <summary>The structs that carry the attribute.</summary>
    public static IncrementalValuesProvider<TargetCandidate?> MarkedTypes(
        IncrementalGeneratorInitializationContext context,
        string attributeName)
        => context.SyntaxProvider.CreateSyntaxProvider(
            (node, _) => node is TypeDeclarationSyntax type
                         && type.Kind() is SyntaxKind.StructDeclaration or SyntaxKind.RecordStructDeclaration
                         && HasAttributeName(type, attributeName),
            (syntax, ct) => TransformTypeLevel(syntax, ct, attributeName));

    /// <summary>The types that the attribute names on the assembly, without those it skips.</summary>
    public static IncrementalValuesProvider<TargetCandidate?> TypesMarkedByAssembly(
        IncrementalGeneratorInitializationContext context,
        string attributeName,
        string skipAttributePropertyName)
        => context.SyntaxProvider.CreateSyntaxProvider(
            (node, ct) => AssemblyPredicate(node, ct, attributeName),
            (syntax, ct) => TransformAssemblyLevel(syntax, ct, attributeName, skipAttributePropertyName));

    public static IncrementalValuesProvider<TargetCandidate?> Concat(
        this IncrementalValuesProvider<TargetCandidate?> first,
        IncrementalValuesProvider<TargetCandidate?> second)
        => first
            .Collect()
            .Combine(second.Collect())
            .SelectMany((result, _) => result.Left.Concat(result.Right));

    /// <summary>Adds the attributes that the assembly gives the fields of each type.</summary>
    public static IncrementalValuesProvider<TargetCandidate?> WithAssemblyFieldAttributes(
        this IncrementalValuesProvider<TargetCandidate?> candidates,
        IncrementalGeneratorInitializationContext context)
        => candidates
            .Collect()
            .Combine(context.SyntaxProvider.CreateSyntaxProvider(AssemblyFieldAttributePredicate, TransformAssemblyFieldAttribute).Collect())
            .SelectMany((result, _) => result.Left.Select(candidate => AttachFieldAttributes(candidate, result.Right)));

    private static bool HasAttributeName(TypeDeclarationSyntax type, string attributeName)
        => type.AttributeLists.SelectMany(static x => x.Attributes).Any(x => IsAttributeName(x.Name, attributeName));

    public static bool AssemblyPredicate(
        SyntaxNode syntaxNode,
        CancellationToken cancellationToken,
        params string[] attributeNames)
    {
        if (cancellationToken.IsCancellationRequested)
            return false;

        var attribute = syntaxNode as AttributeSyntax;
        if (attribute == null)
            return false;

        var attributeList = attribute.Parent as AttributeListSyntax;
        if (attributeList == null)
            return false;

        if (attributeList.Target == null || attributeList.Target.Identifier.Text != "assembly")
            return false;

        return IsAttributeName(attribute.Name, attributeNames);
    }
    
    public static bool AssemblyFieldAttributePredicate(SyntaxNode syntaxNode, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
            return false;

        var attribute = syntaxNode as AttributeSyntax;
        if (attribute == null)
            return false;

        var attributeList = attribute.Parent as AttributeListSyntax;
        if (attributeList == null)
            return false;

        if (attributeList.Target == null || attributeList.Target.Identifier.Text != "assembly")
            return false;

        var argumentList = attribute.ArgumentList;
        if (argumentList == null)
            return false;

        var hasForType = argumentList.Arguments.Any(static x =>
            x.NameEquals is { Name.Identifier.Text: "forType" } ||
            x.NameColon is { Name.Identifier.Text: "forType" });

        if (!hasForType)
            return false;

        var hasForField = argumentList.Arguments.Any(static x =>
            x.NameEquals is { Name.Identifier.Text: "forField" } ||
            x.NameColon is { Name.Identifier.Text: "forField" });

        return hasForField;
    }

    public static bool IsAttributeName(NameSyntax name, params string[] attributeNames)
    {
        if (name is IdentifierNameSyntax identifierName)
            return IsAttributeIdentifier(identifierName.Identifier.Text, attributeNames);

        if (name is QualifiedNameSyntax qualifiedName)
            return IsAttributeName(qualifiedName.Right, attributeNames);

        if (name is AliasQualifiedNameSyntax aliasQualifiedName)
            return IsAttributeIdentifier(aliasQualifiedName.Name.Identifier.Text, attributeNames);

        return false;
    }

    public static TargetCandidate? TransformTypeLevel(
        GeneratorSyntaxContext context,
        CancellationToken ct,
        string attributeMetadataName)
    {
        if (ct.IsCancellationRequested)
            return null;

        var symbol = DeriveUtils.GetTargetSymbol(context, ct);

        var attr = AttributeUtils.GetAttributeData(
            symbol,
            attributeMetadataName);

        return new TargetCandidate(
            false,
            symbol,
            attr,
            symbol.Locations.FirstOrDefault(),
            context);
    }

    public static TargetCandidate? TransformAssemblyLevel(
        GeneratorSyntaxContext context,
        CancellationToken ct,
        string attributeMetadataName,
        string? skipAttributePropertyName = null)
    {
        if (ct.IsCancellationRequested)
            return null;

        var attributeSyntax = context.Node as AttributeSyntax;
        if (attributeSyntax == null)
            return null;

        var attr = AttributeUtils.GetAttributeData(
            context.SemanticModel.Compilation.Assembly,
            attributeMetadataName,
            attributeSyntax);

        if (attr == null)
            return null;

        if (!string.IsNullOrEmpty(skipAttributePropertyName))
        {
            var skip = AttributeUtils.GetAttributeValue<bool>(
                attr,
                skipAttributePropertyName!,
                false);

            if (skip)
                return null;
        }
        
        var targetSymbol = AttributeUtils.GetAttributeValue<INamedTypeSymbol?>(
            attr,
            "forType",
            null);

        if (targetSymbol == null)
            return null;

        return new TargetCandidate(
            true,
            targetSymbol,
            attr,
            attributeSyntax.GetLocation(),
            null);
    }
    
    public static AssemblyFieldAttributeCandidate? TransformAssemblyFieldAttribute(GeneratorSyntaxContext context, CancellationToken ct)
    {
        if (ct.IsCancellationRequested)
            return null;

        var attributeSyntax = context.Node as AttributeSyntax;
        if (attributeSyntax == null)
            return null;

        var attr = AttributeUtils.GetAttributeData(
            context.SemanticModel.Compilation.Assembly,
            attributeSyntax);

        if (attr == null)
            return null;

        var forType = AttributeUtils.GetAttributeValue<INamedTypeSymbol?>(
            attr,
            "forType",
            null);

        if (forType == null)
            return null;

        var forField = AttributeUtils.GetAttributeValue<string?>(
            attr,
            "forField",
            null);

        if (string.IsNullOrEmpty(forField))
            return null;

        return new AssemblyFieldAttributeCandidate(
            forType,
            forField,
            attr);
    }

    public static IReadOnlyList<AttributeData> GetAssemblyFieldAttributesFor(
        INamedTypeSymbol symbol,
        IEnumerable<AssemblyFieldAttributeCandidate?> fieldAttributes)
    {
        return fieldAttributes
            .Where(x =>
                x != null &&
                SymbolEqualityComparer.Default.Equals(x.ForType, symbol))
            .Select(x => x!.Attribute)
            .ToArray();
    }

    private static TargetCandidate? AttachFieldAttributes(
        TargetCandidate? candidate,
        IEnumerable<AssemblyFieldAttributeCandidate?> fieldAttributes)
    {
        if (candidate == null)
            return null;

        var matchingFieldAttributes = GetAssemblyFieldAttributesFor(candidate.Symbol, fieldAttributes);

        if (matchingFieldAttributes.Count == 0)
            return candidate;

        return new TargetCandidate(
            candidate.IsExternal,
            candidate.Symbol,
            candidate.Attribute,
            candidate.Location,
            candidate.Context,
            matchingFieldAttributes);
    }

    private static bool IsAttributeIdentifier(string identifier, IEnumerable<string> attributeNames)
    {
        foreach (var attributeName in attributeNames)
        {
            if (identifier == attributeName)
                return true;

            if (attributeName.EndsWith("Attribute") &&
                identifier == attributeName.Substring(0, attributeName.Length - "Attribute".Length))
                return true;

            if (!attributeName.EndsWith("Attribute") &&
                identifier == attributeName + "Attribute")
                return true;
        }

        return false;
    }
}
