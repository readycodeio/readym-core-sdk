using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Runtime.InteropServices;
using Microsoft.CodeAnalysis;

namespace ReadyM.Api.Generators;

/// <summary>Where the runtime puts the fields of a struct that it copies to C++ as it is.</summary>
internal static class DeriveLayoutUtils
{
    private const int PointerSize = 8;
    private const int DefaultPack = 8;

    internal sealed class Layout(int size, int alignment, IReadOnlyList<(IFieldSymbol Field, int Offset, int Size)> fields)
    {
        public int Size { get; } = size;
        public int Alignment { get; } = alignment;
        public IReadOnlyList<(IFieldSymbol Field, int Offset, int Size)> Fields { get; } = fields;
    }

    /// <returns>
    /// Null when the type does not reach C++ as it is: it holds a reference, or a bool or a char, which the runtime gives another size,
    /// or its layout is automatic, as a tuple's is.
    /// </returns>
    public static Layout? Of(ITypeSymbol type)
    {
        if (type is INamedTypeSymbol { EnumUnderlyingType: { } underlying })
            return Of(underlying);

        if (type.TypeKind is TypeKind.Pointer or TypeKind.FunctionPointer)
            return Primitive(PointerSize);

        return type.SpecialType switch
        {
            SpecialType.System_SByte or SpecialType.System_Byte => Primitive(1),
            SpecialType.System_Int16 or SpecialType.System_UInt16 => Primitive(2),
            SpecialType.System_Int32 or SpecialType.System_UInt32 or SpecialType.System_Single => Primitive(4),
            SpecialType.System_Int64 or SpecialType.System_UInt64 or SpecialType.System_Double => Primitive(8),
            SpecialType.System_IntPtr or SpecialType.System_UIntPtr => Primitive(PointerSize),
            SpecialType.None when type is INamedTypeSymbol
                { TypeKind: TypeKind.Struct, IsUnmanagedType: true, IsTupleType: false, OriginalDefinition.SpecialType: SpecialType.None } named => OfStruct(named),
            _ => null
        };
    }

    private static Layout Primitive(int size) => new(size, size, []);

    private static Layout? OfStruct(INamedTypeSymbol type)
    {
        var declared = DeclaredLayout.Of(type);

        if (declared.Kind == LayoutKind.Auto)
            return null;

        var fields = new List<(IFieldSymbol Field, int Offset, int Size)>();
        var end = 0;
        var alignment = 1;

        foreach (var field in type.GetMembers().OfType<IFieldSymbol>().Where(field => !field.IsStatic))
        {
            // The type of a fixed buffer is a pointer to its elements
            var buffer = field is { IsFixedSizeBuffer: true, Type: IPointerTypeSymbol pointer } ? pointer.PointedAtType : null;

            if (Of(buffer ?? field.Type) is not { } layout)
                return null;

            var aligned = Math.Min(layout.Alignment, declared.Pack);
            var offset = declared.Kind == LayoutKind.Explicit ? declared.OffsetOf(field) : RoundUp(end, aligned);

            var size = layout.Size * (buffer is null ? 1 : field.FixedSize);

            fields.Add((field, offset, size));
            end = Math.Max(end, offset + size);
            alignment = Math.Max(alignment, aligned);
        }

        end *= AttributeUtils.GetAttribute(type, "InlineArrayAttribute", "length", 1);

        return new Layout(Math.Max(1, Math.Max(declared.Size, RoundUp(end, alignment))), alignment, fields);
    }

    private static int RoundUp(int value, int alignment) => (value + alignment - 1) / alignment * alignment;

    /// <summary>What [StructLayout] and [FieldOffset] say, which a compiled struct keeps in its metadata and not as attributes.</summary>
    private sealed class DeclaredLayout(LayoutKind kind, int pack, int size, Func<IFieldSymbol, int> offsetOf)
    {
        public LayoutKind Kind { get; } = kind;
        public int Pack { get; } = pack == 0 ? DefaultPack : pack;
        public int Size { get; } = size;
        public int OffsetOf(IFieldSymbol field) => offsetOf(field);

        public static DeclaredLayout Of(INamedTypeSymbol type)
        {
            if (type.ContainingModule.GetMetadata() is { } metadata)
            {
                var reader = metadata.GetMetadataReader();
                var definition = reader.GetTypeDefinition(MetadataTokens.TypeDefinitionHandle(RowOf(type)));
                var layout = definition.GetLayout();

                return new DeclaredLayout(
                    (definition.Attributes & TypeAttributes.LayoutMask) switch
                    {
                        TypeAttributes.SequentialLayout => LayoutKind.Sequential,
                        TypeAttributes.ExplicitLayout => LayoutKind.Explicit,
                        _ => LayoutKind.Auto
                    },
                    layout.PackingSize,
                    layout.Size,
                    field => reader.GetFieldDefinition(MetadataTokens.FieldDefinitionHandle(RowOf(field))).GetOffset());
            }

            var kind = AttributeUtils.GetAttributeData(type, "StructLayoutAttribute") is { ConstructorArguments.Length: 1 } stated
                ? (LayoutKind)Convert.ToInt32(stated.ConstructorArguments[0].Value)
                : LayoutKind.Sequential;

            return new DeclaredLayout(
                kind,
                AttributeUtils.GetAttribute(type, "StructLayoutAttribute", "Pack", 0),
                AttributeUtils.GetAttribute(type, "StructLayoutAttribute", "Size", 0),
                field => AttributeUtils.GetAttribute(field, "FieldOffsetAttribute", "offset", 0));
        }

        private static int RowOf(ISymbol symbol) => MetadataTokens.GetRowNumber(MetadataTokens.EntityHandle(symbol.OriginalDefinition.MetadataToken));
    }
}
