using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;

namespace ReadyM.Abi.Generators;

/// <summary>
/// The schemas of the C# mods this one uses: the <c>[assembly: SdkSchema]</c> of each reference given an extern alias,
/// the same reference that gives it their exports. Their shapes, mixins, structs and enums are written here as types
/// of this assembly, so the other mod's assembly is never loaded; the alias keeps its own types out of scope.
/// </summary>
internal static class ReferencedSchemas
{
    private const string AttributeName = "ReadyM.Abi.SdkSchemaAttribute";

    public static ImmutableArray<SchemaSet> Read(Compilation compilation, CancellationToken ct)
    {
        var sets = ImmutableArray.CreateBuilder<SchemaSet>();
        foreach (var reference in compilation.References)
        {
            ct.ThrowIfCancellationRequested();
            var aliases = reference.Properties.Aliases;
            if (aliases.IsDefaultOrEmpty || aliases.Contains("global"))
                continue;

            if (compilation.GetAssemblyOrModuleSymbol(reference) is not IAssemblySymbol assembly)
                continue;

            var json = assembly.GetAttributes().FirstOrDefault(a => a.AttributeClass?.ToDisplayString() == AttributeName)?.ConstructorArguments.FirstOrDefault().Value as string;
            if (json is null)
                continue;

            // The other mod's own build reported anything wrong with it; what reads is used
            var schema = ShapeSchemaJson.Read(json, out _);
            if (!schema.IsEmpty)
                sets.Add(schema);
        }

        return sets.ToImmutable();
    }
}
