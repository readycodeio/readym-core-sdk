using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;

namespace ReadyM.Abi.Generators;

/// <summary>
/// C#'s front end: a struct declared with the SDK's <c>[Archetype]</c> or <c>[ArchetypeMixin]</c> and
/// <c>Exported = true</c> in, schema out. The shape or mixin is named by the struct's full name, its fields are the
/// struct's partial properties in the order they are written, in snake_case, and a field's struct or enum is read into
/// the schema with it. It emits no code: the back end never sees a symbol, only what this returns.
/// </summary>
internal static class CSharpSchemaReader
{
    public const string ArchetypeAttribute = "ReadyM.SDK.Attributes.ArchetypeAttribute";
    public const string MixinAttribute = "ReadyM.SDK.Attributes.ArchetypeMixinAttribute";
    private const string Attributes = "ReadyM.SDK.Attributes.";
    private const string HostString = "ReadyM.SDK.Server.Entities.HostString";

    /// <summary>
    /// What one struct declares, with the C# name of each field's property, which the back end completes. An include of
    /// a mixin the compilation does not hold yet, another mod's, is named by what was written, after a question mark.
    /// </summary>
    internal sealed record Declared(SchemaSet Schema, ImmutableArray<Diagnostic> Problems, ImmutableArray<(string Declaration, string Field, string Member)> Members);

    /// <summary>Null for a struct that is not exported: such a shape is a 1.0 one, and not this generator's.</summary>
    public static Declared? Read(INamedTypeSymbol type, bool mixin, CancellationToken ct)
    {
        var attribute = type.GetAttributes().FirstOrDefault(a => a.AttributeClass?.ToDisplayString() == (mixin ? MixinAttribute : ArchetypeAttribute));
        if (attribute is null || !Named(attribute, "Exported", false))
            return null;

        var problems = new List<Diagnostic>();
        var location = type.Locations.FirstOrDefault();
        void Problem(ISymbol at, string message) => problems.Add(Diagnostic.Create(SdkExportGenerator.CSharpDeclaration, at.Locations.FirstOrDefault() ?? location, message));

        var name = FullName(type);
        var what = mixin ? "mixin" : "shape";
        if (type.ContainingType is not null || type.ContainingNamespace.IsGlobalNamespace || type.IsGenericType)
            Problem(type, $"{type.Name}: an exported {what} is a struct of its own in a namespace, with no type parameters, so that it has a dotted name");

        // What an exported declaration cannot say yet, each with the milestone that brings it
        if (mixin ? attribute.ConstructorArguments.FirstOrDefault().Value is int replication && replication != 0 : Named(attribute, "Networked", true))
            Problem(type, mixin
                ? $"{name}: an exported mixin cannot be replicated yet: declare it with Replication.None"
                : $"{name}: an exported shape cannot be networked yet: state Networked = false");

        foreach (var other in type.GetAttributes().Select(a => a.AttributeClass?.ToDisplayString()))
        {
            if (other is Attributes + "ExtendsAttribute" or Attributes + "IncludeArchetypeAttribute")
                Problem(type, $"{name}: [{other.Substring(Attributes.Length).Replace("Attribute", "")}] is not available on an exported {what} yet");
        }

        var structs = new Dictionary<string, StructSchema>();
        var enums = new Dictionary<string, EnumSchema>();
        var fields = new List<ShapeField>();
        var members = new List<(string, string, string)>();

        foreach (var member in type.GetMembers().OrderBy(m => m.Locations.FirstOrDefault()?.SourceSpan.Start ?? 0))
        {
            ct.ThrowIfCancellationRequested();
            if (member.GetAttributes().Select(a => a.AttributeClass?.ToDisplayString()).FirstOrDefault(a =>
                    a is Attributes + "IndexAttribute" or Attributes + "CreateHandlerAttribute" or Attributes + "DeleteHandlerAttribute") is { } refused)
                Problem(member, $"{name}.{member.Name}: [{refused.Substring(Attributes.Length).Replace("Attribute", "")}] is not available on an exported {what} yet");

            if (member is not IPropertySymbol { IsPartialDefinition: true } property)
                continue;

            if (property.IsStatic || property.GetMethod is null || property.SetMethod is null || property.SetMethod.IsInitOnly)
            {
                Problem(property, $"{name}.{property.Name}: a field of an exported {what} is a partial property with get and set");
                continue;
            }

            var field = Names.Snake(property.Name);
            if (fields.Any(f => f.Name == field))
            {
                Problem(property, $"{name}.{property.Name}: another property is the field {field} already");
                continue;
            }

            if (FieldOf(field, property.Type, inStruct: false, structs, enums, [], out var why) is { } read)
            {
                fields.Add(read);
                members.Add((name, field, property.Name));
            }
            else
                Problem(property, $"{name}.{property.Name}: {why}");
        }

        var includes = new List<IncludeSchema>();
        foreach (var include in type.GetAttributes().Where(a => a.AttributeClass?.ToDisplayString() == Attributes + "IncludeAttribute"))
        {
            if (mixin)
            {
                Problem(type, $"{name}: only a shape includes mixins");
                continue;
            }

            var prefix = include.ConstructorArguments.Length > 1 ? include.ConstructorArguments[1].Value as string ?? "" : "";
            switch (include.ConstructorArguments.FirstOrDefault().Value)
            {
                // Another mod's mixin: its type is written by this same generator, so nothing by that name exists yet
                case IErrorTypeSymbol unknown:
                    includes.Add(new IncludeSchema("?" + unknown.Name, Names.Snake(prefix)));
                    break;
                case INamedTypeSymbol included:
                    includes.Add(new IncludeSchema(FullName(included), Names.Snake(prefix)));
                    break;
            }
        }

        var shapes = mixin ? [] : new List<ShapeSchema> { new(name, fields, 0) { Includes = includes } };
        var schema = new SchemaSet(shapes, [.. structs.Values], [.. enums.Values]) { Mixins = mixin ? [new MixinSchema(name, fields, 0)] : [] };
        return new Declared(schema, [.. problems], [.. members]);
    }

    /// <summary>The field a C# type is; null, with why, for a type no exported shape can hold.</summary>
    private static ShapeField? FieldOf(
        string name, ITypeSymbol type, bool inStruct, Dictionary<string, StructSchema> structs, Dictionary<string, EnumSchema> enums, HashSet<string> open, out string? why)
    {
        why = null;
        switch (type.SpecialType)
        {
            case SpecialType.System_Boolean: return new ShapeField(name, ShapeKind.Bool);
            case SpecialType.System_SByte: return new ShapeField(name, ShapeKind.I8);
            case SpecialType.System_Byte: return new ShapeField(name, ShapeKind.U8);
            case SpecialType.System_Int16: return new ShapeField(name, ShapeKind.I16);
            case SpecialType.System_UInt16: return new ShapeField(name, ShapeKind.U16);
            case SpecialType.System_Int32: return new ShapeField(name, ShapeKind.I32);
            case SpecialType.System_UInt32: return new ShapeField(name, ShapeKind.U32);
            case SpecialType.System_Int64: return new ShapeField(name, ShapeKind.I64);
            case SpecialType.System_UInt64: return new ShapeField(name, ShapeKind.U64);
            case SpecialType.System_Single: return new ShapeField(name, ShapeKind.F32);
            case SpecialType.System_Double: return new ShapeField(name, ShapeKind.F64);
            case SpecialType.System_String when !inStruct && type.NullableAnnotation != NullableAnnotation.Annotated:
                return new ShapeField(name, ShapeKind.String);
            case SpecialType.System_String:
                why = inStruct ? "a struct holds text as HostString, which is the identifier the server keeps" : "a string of an exported shape is never null: declare it as string";
                return null;
        }

        var full = type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat).Replace("global::", "");
        switch (full)
        {
            case "System.Numerics.Vector2": return new ShapeField(name, ShapeKind.Named, CoreSchema.Vector2);
            case "System.Numerics.Vector3": return new ShapeField(name, ShapeKind.Named, CoreSchema.Vector3);
            case "System.Numerics.Quaternion": return new ShapeField(name, ShapeKind.Named, CoreSchema.Quaternion);
            case HostString when inStruct: return new ShapeField(name, ShapeKind.String);
        }

        if (type is not INamedTypeSymbol { IsGenericType: false, ContainingType: null } named || named.ContainingNamespace.IsGlobalNamespace)
        {
            why = $"{type.ToDisplayString()} is nothing an exported shape can hold: use a number, bool, string, an enum, or a struct of those declared in a namespace";
            return null;
        }

        if (named.TypeKind == TypeKind.Enum)
        {
            if (named.EnumUnderlyingType?.SpecialType != SpecialType.System_Int32)
            {
                why = $"the enum {full} is not backed by int, which every exported enum is";
                return null;
            }

            if (!enums.ContainsKey(full))
            {
                enums[full] = new EnumSchema(full,
                    [.. named.GetMembers().OfType<IFieldSymbol>().Where(f => f.HasConstantValue).Select(f => new EnumValue(Names.Snake(f.Name), (int)f.ConstantValue!))], 0);
            }

            return new ShapeField(name, ShapeKind.Named, full);
        }

        if (named.TypeKind != TypeKind.Struct)
        {
            why = $"{full} is a {named.TypeKind.ToString().ToLowerInvariant()}, which the server cannot hold: an exported shape holds numbers, bools, strings, enums and structs of those";
            return null;
        }

        if (structs.ContainsKey(full))
            return new ShapeField(name, ShapeKind.Named, full);

        if (!open.Add(full))
        {
            why = $"the struct {full} holds itself";
            return null;
        }

        var layout = named.GetAttributes().FirstOrDefault(a => a.AttributeClass?.ToDisplayString() == "System.Runtime.InteropServices.StructLayoutAttribute");
        if (layout is not null && layout.ConstructorArguments.FirstOrDefault().Value is int kind && kind != 0)
        {
            why = $"the struct {full} is not laid out in sequence, which the server's layout is";
            return null;
        }

        var held = new List<ShapeField>();
        foreach (var member in named.GetMembers().OfType<IFieldSymbol>().Where(f => !f.IsStatic && !f.IsConst))
        {
            if (member.DeclaredAccessibility != Accessibility.Public || member.IsImplicitlyDeclared)
            {
                why = $"the struct {full} holds {member.Name.TrimStart('<').Split('>')[0]} out of sight: every field of an exported struct is a public field, and it has no property that stores";
                return null;
            }

            if (FieldOf(Names.Snake(member.Name), member.Type, inStruct: true, structs, enums, open, out why) is not { } inner)
            {
                why = $"in the struct {full}, {member.Name}: {why}";
                return null;
            }

            held.Add(inner);
        }

        open.Remove(full);
        structs[full] = new StructSchema(full, held, 0);
        return new ShapeField(name, ShapeKind.Named, full);
    }

    private static bool Named(AttributeData attribute, string property, bool otherwise) =>
        attribute.NamedArguments.FirstOrDefault(a => a.Key == property) is { Key: not null } found && found.Value.Value is bool value ? value : otherwise;

    private static string FullName(INamedTypeSymbol type) => type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat).Replace("global::", "");
}
