using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;

namespace ReadyM.Abi.Generators;

/// <summary>
/// The [SdkExport] interfaces of the mods this one calls: references given an extern alias, such as
/// <c>&lt;ProjectReference Include="..\OtherMod\OtherMod.csproj" Private="false" Aliases="OtherMod" /&gt;</c>. Each is
/// copied into this assembly, interface, proxy and ids, so the mod never loads the other mod's assembly: calls cross the
/// host by function id, and the ids come from the same signature. The alias keeps the other mod's own types out of scope,
/// so the copy is the only one this mod sees.
/// </summary>
internal static class ReferencedExports
{
    private const string AttributeName = "ReadyM.Abi.SdkExportAttribute";

    public static ImmutableArray<SdkExportGenerator.BuildResult> Build(Compilation compilation, CancellationToken ct)
    {
        var results = new List<SdkExportGenerator.BuildResult>();
        foreach (var reference in compilation.References)
        {
            var aliases = reference.Properties.Aliases;
            if (aliases.IsDefaultOrEmpty || aliases.Contains("global"))
                continue;
            if (compilation.GetAssemblyOrModuleSymbol(reference) is not IAssemblySymbol assembly)
                continue;

            foreach (var type in Interfaces(assembly.GlobalNamespace))
            {
                ct.ThrowIfCancellationRequested();
                if (!type.GetAttributes().Any(a => a.AttributeClass?.ToDisplayString() == AttributeName))
                    continue;

                // The other mod's own build reported anything wrong with it; a copy is made only of a valid one
                if (SdkExportGenerator.Build(type, ct).Model is not { } model)
                    continue;

                // A record of the other mod's is copied with every member nullable: one this mod leaves null is not sent
                var methods = model.Methods.Select(m => m with
                {
                    Doc = Summary(type.GetMembers(m.Name).FirstOrDefault()),
                    Params = new EquatableArray<ExportParam>([.. m.Params.Select(p => p.Record.Length > 0 ? p with { Optional = true } : p)]),
                }).ToArray();
                results.Add(new SdkExportGenerator.BuildResult(
                    model with { Methods = new EquatableArray<ExportMethod>(methods), Declared = $"{model.FullName} of {assembly.Name}" }, []));
            }
        }

        return [.. results];
    }

    private static IEnumerable<INamedTypeSymbol> Interfaces(INamespaceSymbol ns)
    {
        foreach (var type in ns.GetTypeMembers().Where(t => t.TypeKind == TypeKind.Interface && t.DeclaredAccessibility == Accessibility.Public))
            yield return type;
        foreach (var inner in ns.GetNamespaceMembers())
            foreach (var type in Interfaces(inner))
                yield return type;
    }

    // The member's <summary>, when the other mod ships its XML docs beside it
    private static EquatableArray<string> Summary(ISymbol? member)
    {
        var xml = member?.GetDocumentationCommentXml();
        if (string.IsNullOrWhiteSpace(xml))
            return new EquatableArray<string>([]);
        try
        {
            var summary = XElement.Parse(xml).Element("summary")?.Value ?? "";
            return new EquatableArray<string>([.. summary.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0)]);
        }
        catch (System.Xml.XmlException)
        {
            return new EquatableArray<string>([]);
        }
    }
}
