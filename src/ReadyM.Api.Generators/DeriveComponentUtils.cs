using System;
using System.Collections.Generic;
using Microsoft.CodeAnalysis;

namespace ReadyM.Api.Generators;

internal static class DeriveComponentUtils
{
    internal const string ScalarComparisonEpsilon = "0.1";
    internal const string VectorComparisonEpsilon = "0.01";

    internal static DeriveTargetModel GetTargetModel(
        bool isExternal,
        INamedTypeSymbol symbol,
        GeneratorSyntaxContext context,
        IReadOnlyList<AttributeData>? fieldAttributes = null)
    {
        return GetTargetModel(isExternal, symbol, context.SemanticModel.Compilation, null, fieldAttributes);
    }

    internal static DeriveTargetModel GetTargetModel(INamedTypeSymbol symbol, Compilation compilation)
        => GetTargetModel(false, symbol, compilation, null, null);

    /// <summary>What a struct saves: every field, unless it is marked <c>[SaveIgnore]</c>.</summary>
    internal static DeriveTargetModel GetSaveTargetModel(INamedTypeSymbol symbol)
    {
        var everyField = DeriveUtils.GetMapSettings((1 << 0) | (1 << 2) | (1 << 3) | (1 << 4));
        var targetInfo = DeriveUtils.GetTargetInfo(false, symbol, emitDirtyMask: false, emitBindDelete: false, everyField, DeriveFormat.Save);

        return new DeriveTargetModel(targetInfo, DeriveMemberUtils.GetMemberModelList(targetInfo, null), null);
    }

    internal static DeriveTargetModel GetTargetModel(
        bool isExternal,
        INamedTypeSymbol symbol,
        AttributeData? nativeComponentAttribute,
        IReadOnlyList<AttributeData>? fieldAttributes)
    {
        return GetTargetModel(isExternal, symbol, null, nativeComponentAttribute, fieldAttributes);
    }

    private static DeriveTargetModel GetTargetModel(
        bool isExternal,
        INamedTypeSymbol symbol,
        Compilation? compilation,
        AttributeData? nativeComponentAttribute,
        IReadOnlyList<AttributeData>? fieldAttributes)
    {
        var isNetComponent = AttributeUtils.HasAttribute(symbol, "DeriveINetworkedComponentAttribute");

        byte mode;
        if (AttributeUtils.HasAttribute(symbol, "DeriveINetworkedComponentAttribute"))
        {
            mode = AttributeUtils.GetAttribute<byte>(
                symbol,
                "DeriveINetworkedComponentAttribute",
                "mode",
                (1 << 0) | (1 << 2));
        }
        else if (AttributeUtils.HasAttribute(symbol, "DeriveINetworkSerializableAttribute"))
        {
            mode = AttributeUtils.GetAttribute<byte>(
                symbol,
                "DeriveINetworkSerializableAttribute",
                "mode",
                (1 << 0) | (1 << 2));
        }
        else if (AttributeUtils.HasAttribute(symbol, "DeriveSavableComponentAttribute"))
        {
            mode = (1 << 0) | (1 << 2);
        }
        else if (AttributeUtils.HasAttribute(symbol, "DeriveSaveSerializableAttribute"))
        {
            mode = (1 << 0) | (1 << 2) | (1 << 3) | (1 << 4);
        }
        else
        {
            mode = (1 << 0) | (1 << 2);
        }
        
        var mapSettings = DeriveUtils.GetMapSettings(mode);

        var emitDirtyMask = false;
        if (AttributeUtils.HasAttribute(symbol, "DeriveINetworkedComponentAttribute"))
        {
            emitDirtyMask = AttributeUtils.GetAttribute(
                symbol,
                "DeriveINetworkedComponentAttribute",
                "emitDirtyMask",
                true);
        }

        var emitBindDelete = false;
            
        if (nativeComponentAttribute != null)
        {
            emitBindDelete = AttributeUtils.GetAttributeValue<bool>(
                nativeComponentAttribute,
                "bindDelete",
                false);
        }
        else if (AttributeUtils.HasAttribute(symbol, "NativeComponentAttribute"))
        {
            emitBindDelete = AttributeUtils.GetAttribute<bool>(
                symbol,
                "NativeComponentAttribute",
                "bindDelete",
                false);
        }
        
        var targetInfo = DeriveUtils.GetTargetInfo(isExternal, symbol, emitDirtyMask, emitBindDelete, mapSettings, DeriveFormat.Network);
        DeriveMemberUtils.ExtendTargetInfo(targetInfo, fieldAttributes);
        var members = DeriveMemberUtils.GetMemberModelList(targetInfo, fieldAttributes);

        DeriveMaskInfo? mask = null;
        if (isNetComponent)
        {
            if (compilation == null)
                throw new InvalidOperationException("The compilation is required to derive dirty mask information.");

            mask = GetMaskInfo(targetInfo, compilation);
        }
        
        return new DeriveTargetModel(targetInfo, members, mask);
    }

    internal static DeriveMaskInfo GetMaskInfo(DeriveTargetInfo targetInfo, Compilation compilation)
    {
        var memberCount = targetInfo.Members.Count;
        var requestedMaskType = targetInfo.RequestedDirtyMaskType;
        var emitDirtyMask = targetInfo.EmitDirtyMask;
        var errors = new List<string>();
        
        ITypeSymbol maskType;

        if (!emitDirtyMask)
        {
            if (requestedMaskType == null)
            {
                maskType = compilation.GetSpecialType(SpecialType.System_UInt64);
            }
            else
            {
                maskType = requestedMaskType;
            }
        }
        else
        {
            if (memberCount <= sizeof(byte) * 8)
                maskType = compilation.GetSpecialType(SpecialType.System_Byte);
            else if (memberCount <= sizeof(ushort) * 8)
                maskType = compilation.GetSpecialType(SpecialType.System_UInt16);
            else if (memberCount <= sizeof(uint) * 8)
                maskType = compilation.GetSpecialType(SpecialType.System_UInt32);
            else if (memberCount <= sizeof(ulong) * 8)
                maskType = compilation.GetSpecialType(SpecialType.System_UInt64);
            else
            {
                maskType = compilation.GetSpecialType(SpecialType.System_UInt64);
                errors.Add($"The number of members ({memberCount}) exceeds the maximum supported by the largest dirty mask type (64 bits).");
            }
        }

        int bits;

        switch (maskType.SpecialType)
        {
            case SpecialType.System_Byte:
                bits = sizeof(byte) * 8;
                break;
            case SpecialType.System_UInt16:
                bits = sizeof(ushort) * 8;
                break;
            case SpecialType.System_UInt32:
                bits = sizeof(uint) * 8;
                break;
            case SpecialType.System_UInt64:
                bits = sizeof(ulong) * 8;
                break;
            default:
                bits = sizeof(ulong) * 8;
                errors.Add($"The specified dirty mask type '{maskType.ToDisplayString()}' is not a supported integral type. Supported types are byte, ushort, uint, and ulong.");
                break;
        }

        if (bits < memberCount)
        {
            errors.Add($"The number of members ({memberCount}) exceeds the number of bits in the dirty mask type ({bits}).");
        }

        return new DeriveMaskInfo(maskType, bits, errors);
    }
}