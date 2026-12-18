using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace ReadyM.Api.Generators.Archetypes;

/// <summary>
/// Writes an entity handler registration: a class the scan registers, whose constructor takes what the handler needs.
/// Explicit fields and constructor, since generated code keeps the mod's language version.
/// </summary>
internal static class EntityHandlerRegistrationEmitter
{
    /// <param name="registration">The registration base, create or delete.</param>
    /// <param name="shape">The expression of the shape's components.</param>
    /// <param name="dependencies">The constructor's parameters, each held in a field named after it.</param>
    /// <param name="run">The body of Run, which reads the fields as <c>_name</c>.</param>
    public static void Emit(
        SourceWriter writer,
        Compilation compilation,
        string className,
        string registration,
        string shape,
        bool declaredByShape,
        IReadOnlyList<(string Type, string Name)> dependencies,
        IReadOnlyList<string> run)
    {
        writer.Line();
        writer.Line(ArchetypeNames.Hidden);

        using (writer.Braces($"internal sealed class {className} : {registration}"))
        {
            foreach (var (type, name) in dependencies)
                writer.Line($"private readonly {type} _{name};");

            if (dependencies.Count > 0)
                writer.Line();

            var parameters = string.Join(", ", dependencies.Select(dependency => $"{dependency.Type} {Escaped(dependency.Name)}"));

            writer.Line($"public {className}({parameters})");
            writer.Line($"    : base({shape}, declaredByShape: {(declaredByShape ? "true" : "false")})");

            using (writer.Braces(""))
                foreach (var (_, name) in dependencies)
                    writer.Line($"_{name} = {Escaped(name)};");

            writer.Line();
            writer.Line($"public static void Register({ArchetypeNames.DependencyContainer} services)");
            writer.Line($"    => services.RegisterSingleton<{registration}, {className}>();");
            writer.Line();

            using (writer.Braces($"{RunModifier(compilation)} override void Run(in {ArchetypeNames.EntityHandle} handle)"))
                foreach (var line in run)
                    writer.Line(line);
        }
    }

    // A compilation that sees the SDK's internals overrides the protected internal Run as protected internal
    private static string RunModifier(Compilation compilation)
    {
        var run = compilation.GetTypeByMetadataName(ArchetypeNames.EntityHandlerRegistrationMetadata)?.GetMembers("Run").FirstOrDefault();

        return run is not null && compilation.IsSymbolAccessibleWithin(run, compilation.Assembly)
            ? "protected internal"
            : "protected";
    }

    private static string Escaped(string name)
        => SyntaxFacts.GetKeywordKind(name) == SyntaxKind.None ? name : "@" + name;
}
