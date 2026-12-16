using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using ReadyM.Api.Generators.Archetypes;

namespace ReadyM.Api.Generators.Mods;

/// <summary>
/// What a class has to look like to be a mod's entry point, for the generator and the analyzer alike.
/// </summary>
internal static class ModEntryShape
{
    public const string InitName = "Init";

    public const string RegisterName = "Register";

    public static readonly DiagnosticDescriptor NotPartial = new(
        "READYM027",
        "Mod entry point is not partial",
        "'{0}' is a mod entry point, so the generator has a half of it to write. Declare it partial.",
        "ReadyM",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor NotSealed = new(
        "READYM044",
        "Mod entry point is not sealed",
        "'{0}' is a mod entry point, and the loader builds exactly one of it. Deriving from it would "
        + "not give you a second one, so declare it sealed.",
        "ReadyM",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor NotAHook = new(
        "READYM045",
        "Mod entry point method cannot be run",
        "'{0}.{1}' cannot be called by the loader: it has to be a private instance method returning "
        + "void and taking one IDependencyResolver, to resolve what the mod uses.",
        "ReadyM",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor NotARegister = new(
        "READYM055",
        "Mod entry point Register cannot be run",
        "'{0}.Register' cannot be called by the scan: it has to be a private instance method returning "
        + "void and taking one IDependencyRegistrar. It declares what the mod adds to the container.",
        "ReadyM",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor NotCreatable = new(
        "READYM056",
        "Mod entry point takes constructor parameters",
        "'{0}' is created by its mod loader before the container exists, so its constructor takes nothing. "
        + "Resolve what it uses in Init.",
        "ReadyM",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor NotAlone = new(
        "READYM030",
        "More than one mod entry point",
        "'{0}' is a second [ModEntry] class in this mod, and a mod is entered through exactly one. "
        + "'{1}' declares the other.",
        "ReadyM",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor[] All = [NotPartial, NotSealed, NotAHook, NotARegister, NotCreatable, NotAlone];

    public static Entry Read(INamedTypeSymbol entry)
    {
        var at = entry.Locations.FirstOrDefault() ?? Location.None;
        var problems = new List<Diagnostic>();

        if (!IsPartial(entry))
            return Entry.Refused(Diagnostic.Create(NotPartial, at, entry.Name));

        if (!entry.IsSealed)
            problems.Add(Diagnostic.Create(NotSealed, at, entry.Name));

        if (!entry.InstanceConstructors.Any(constructor => constructor.Parameters.Length == 0))
            problems.Add(Diagnostic.Create(NotCreatable, at, entry.Name));

        return new Entry(ReadInit(entry, at, problems), ReadRegister(entry, at, problems), [.. problems]);
    }

    public static bool IsModEntry(ISymbol symbol)
        => symbol.GetAttributes().Any(attribute
            => attribute.AttributeClass?.ToDisplayString() == ArchetypeNames.ModEntryAttribute);

    /// <summary>The init the loader calls, or null when the entry point declared none it can call.</summary>
    private static IMethodSymbol? ReadInit(INamedTypeSymbol entry, Location at, List<Diagnostic> problems)
    {
        var named = entry.GetMembers(InitName).OfType<IMethodSymbol>().ToList();

        if (named.Count == 0)
            return null;

        // C# refuses a second overload taking the same parameter, so at most one is callable.
        if (named.FirstOrDefault(method => Takes(method, ArchetypeNames.DependencyResolver)) is { } callable)
            return callable;

        problems.Add(Diagnostic.Create(
            NotAHook, named[0].Locations.FirstOrDefault() ?? at, entry.Name, InitName));

        return null;
    }

    /// <summary>The register the scan calls, or null when the entry point declared none it can call.</summary>
    private static IMethodSymbol? ReadRegister(INamedTypeSymbol entry, Location at, List<Diagnostic> problems)
    {
        var named = entry.GetMembers(RegisterName).OfType<IMethodSymbol>().ToList();

        if (named.Count == 0)
            return null;

        if (named.FirstOrDefault(method => Takes(method, ArchetypeNames.DependencyRegistrar)) is { } registers)
            return registers;

        problems.Add(Diagnostic.Create(
            NotARegister, named[0].Locations.FirstOrDefault() ?? at, entry.Name));

        return null;
    }

    // A private instance method returning void and taking exactly one parameter of the given type
    private static bool Takes(IMethodSymbol method, string parameterType)
        => method is
        {
            IsStatic: false,
            DeclaredAccessibility: Accessibility.Private,
            Parameters.Length: 1,
            TypeParameters.Length: 0,
            ReturnsVoid: true
        }
        && method.Parameters[0].Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) == parameterType;

    private static bool IsPartial(INamedTypeSymbol symbol)
        => symbol.DeclaringSyntaxReferences
            .Select(reference => reference.GetSyntax())
            .OfType<ClassDeclarationSyntax>()
            .Any(declaration => declaration.Modifiers.Any(modifier => modifier.ValueText == "partial"));

    internal readonly struct Entry(IMethodSymbol? init, IMethodSymbol? register, Diagnostic[] problems)
    {
        public IMethodSymbol? Init { get; } = init;

        public IMethodSymbol? Register { get; } = register;

        public Diagnostic[] Problems { get; } = problems;

        public static Entry Refused(Diagnostic problem) => new(null, null, [problem]);
    }
}
