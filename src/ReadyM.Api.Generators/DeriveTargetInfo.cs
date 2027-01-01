using System;
using System.Collections.Generic;
using Microsoft.CodeAnalysis;

namespace ReadyM.Api.Generators;

internal sealed class DeriveTargetInfo(
    bool isExternal,
    ITypeSymbol symbol,
    string name,
    string @namespace,
    IReadOnlyList<DeriveMemberInfo> members,
    bool isNullable,
    IReadOnlyList<string> errors,
    ITypeSymbol? requestedDirtyMaskType,
    bool emitDirtyMask,
    bool emitBindDelete,
    DeriveMapSettings mapSettings,
    string? accessibility = null,
    string? qualifiedName = null)
{
    public bool IsExternal { get; } = isExternal;

    /// <summary>
    /// How the component is declared. Given explicitly for a component that is being generated, so
    /// it does not have to exist as a symbol before it can be emitted.
    /// </summary>
    public string Accessibility { get; } = accessibility
        ?? symbol.DeclaredAccessibility.ToString().ToLowerInvariant();

    /// <summary>The component's own name, qualified. Same reason: a generated component has no symbol to ask.</summary>
    public string QualifiedName { get; } = qualifiedName
        ?? DeriveCSharpUtils.FullyQualifiedTypeName(symbol);

    public ITypeSymbol Symbol { get; } = symbol ?? throw new ArgumentNullException(nameof(symbol));
    public string Name { get; } = name ?? throw new ArgumentNullException(nameof(name));
    public string Namespace { get; } = @namespace ?? throw new ArgumentNullException(nameof(@namespace));

    /// <summary>What a generated part of it has to be declared as.</summary>
    public string Keyword { get; } = symbol is { IsRecord: true } ? "record struct" : "struct";

    private readonly List<DeriveMemberInfo> _members = members != null ? [..members] : throw new ArgumentNullException(nameof(members));
    public IReadOnlyList<DeriveMemberInfo> Members => _members;
    
    public bool IsNullable { get; } = isNullable;
    public ITypeSymbol? RequestedDirtyMaskType { get; } = requestedDirtyMaskType;
    public bool EmitDirtyMask { get; } = emitDirtyMask;
    public bool EmitBindDelete { get; } = emitBindDelete;
    public DeriveMapSettings MapSettings { get; } = mapSettings;

    private readonly List<string> _errors = [..errors ?? throw new ArgumentNullException(nameof(errors))];
    
    public bool HasErrors
        => _errors.Count > 0;

    public IReadOnlyList<string> Errors => _errors;
    
    public void AddError(string error)
    {
        _errors.Add(error);
    }
    
    public void AddMember(DeriveMemberInfo memberInfo)
    {
        _members.Add(memberInfo);
    }
}