using System.Reflection;
using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Xunit;

namespace ReadyM.Api.Generators.Tests;

/// <summary>What a project of a mod references, which is how the generators tell the sides apart.</summary>
public enum ModSide
{
    Common,
    Server,
    Client
}

/// <summary>
/// One project of a mod, built as the compiler builds it: every generator and every analyzer runs over it, and a generator that throws
/// fails the test. Behaviour is tested by <see cref="Load"/> and calling it, what is written by <see cref="AssertOutput"/>, and a mistake
/// by <see cref="AssertOnlyError"/>.
/// </summary>
internal sealed class GeneratedMod
{
    /// <summary>The name a project has to carry to reach what is internal to the SDK.</summary>
    public const string SdkInternals = "ReadyM.SDK.Tests";

    /// <summary>A shared project names who generates the members its shapes have on one side only; here nobody does.</summary>
    private static readonly IReadOnlyDictionary<string, string> NoCompanions = new Dictionary<string, string>
    {
        ["build_property.SdkClientCompanion"] = "None",
        ["build_property.SdkServerCompanion"] = "None"
    };

    private static readonly Assembly SharedSdk = typeof(SDK.Attributes.GameEventAttribute).Assembly;
    private static readonly Assembly ServerSdk = typeof(SDK.Server.Entities.IEntities).Assembly;
    private static readonly Assembly ServerRelaySdk = typeof(Relay.Server.Sdk.Rpc.ServerRpcHandlersBase).Assembly;
    private static readonly Assembly ClientSdk = typeof(SDK.Client.Entities.IEntities).Assembly;

    private readonly SourceGeneratorTestHelper.GeneratorRunResult _result;
    private readonly GeneratedMod[] _references;
    private readonly byte[] _image;
    private readonly IReadOnlyList<Diagnostic> _errors;

    private GeneratedMod(
        SourceGeneratorTestHelper.GeneratorRunResult result, IReadOnlyDictionary<string, string>? buildProperties, GeneratedMod[] references)
    {
        _result = result;
        _references = references;

        using var image = new MemoryStream();
        var emitted = result.OutputCompilation.Emit(image);
        _image = emitted.Success ? image.ToArray() : [];

        _errors = [.. emitted.Diagnostics
            .Concat(result.OutputDiagnostics)
            .Concat(result.CompilationDiagnostics)
            .Concat(AllOf<DiagnosticAnalyzer>().SelectMany(analyzer => SourceGeneratorTestHelper.Analyze(result.OutputCompilation, analyzer, buildProperties)))
            .Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
            .Distinct()];
    }

    /// <summary>Builds a project from one source file. Its references are other projects of the mod, seen as the compiled assemblies they are.</summary>
    public static GeneratedMod Build(
        ITestOutputHelper output,
        string source,
        ModSide side = ModSide.Common,
        string name = "Mod",
        params GeneratedMod[] references)
        => Build(output, [("Mod.cs", source)], side, name, references);

    public static GeneratedMod Build(
        ITestOutputHelper output,
        IEnumerable<(string Path, string Source)> sources,
        ModSide side = ModSide.Common,
        string name = "Mod",
        params GeneratedMod[] references)
    {
        foreach (var reference in references)
            reference.AssertBuilds();

        Assembly[] others = side switch
        {
            ModSide.Server => [ClientSdk],
            ModSide.Client => [ServerSdk, ServerRelaySdk],
            _ => [ClientSdk, ServerSdk, ServerRelaySdk]
        };

        var buildProperties = side == ModSide.Common ? NoCompanions : null;

        return new GeneratedMod(
            SourceGeneratorTestHelper.RunGenerators(
                sources,
                AllOf<IIncrementalGenerator>(),
                output,
                [SharedSdk, ServerSdk, ClientSdk],
                name,
                buildProperties,
                references.Select(reference => MetadataReference.CreateFromImage(reference._image)),
                others.Select(other => other.GetName().Name!)),
            buildProperties,
            references);
    }

    /// <summary>Everything generated, one file after the other.</summary>
    public string Generated => string.Concat(_result.GeneratedSyntaxTrees.Select(tree => tree.ToString()));

    public Compilation Compilation => _result.OutputCompilation;

    /// <summary>The mod builds: no generator, no analyzer and not the compiler has an error.</summary>
    public GeneratedMod AssertBuilds()
    {
        Assert.True(_errors.Count == 0, string.Join("\n", _errors));
        return this;
    }

    /// <summary>The build says this, once, and nothing else.</summary>
    public void AssertOnlyError(string id, string text) => AssertOnlyErrors(id, text);

    /// <summary>The build says this at each place the mistake is, and nothing else.</summary>
    public void AssertOnlyErrors(string id, params string[] texts)
    {
        var said = $"Expected {id} alone, and the build said:\n{string.Join("\n", _errors)}";

        Assert.True(_errors.Count == texts.Length && _errors.All(error => error.Id == id), said);

        var left = _errors.Select(error => error.GetMessage()).ToList();
        Assert.All(texts, text => Assert.True(left.Remove(left.Find(message => message.Contains(text))!), said));
    }

    /// <summary>The ids of every error there is, for a mistake the compiler has its own error for as well.</summary>
    public IReadOnlyList<string> ErrorIds => [.. _errors.Select(error => error.Id).Distinct().Order(StringComparer.Ordinal)];

    /// <summary>The whole of one generated file.</summary>
    public void AssertOutput(string file, string expected) => GeneratedText.AssertSame(expected, FileOf(file));

    /// <summary>The whole of one generated class, wherever it is.</summary>
    public void AssertClass(string name, string expected)
        => GeneratedText.AssertSame(expected, Assert.Single(_result.GeneratedSyntaxTrees
            .SelectMany(tree => tree.GetRoot().DescendantNodes().OfType<TypeDeclarationSyntax>()), type => type.Identifier.Text == name).ToString());

    public string FileOf(string file)
        => Assert.Single(_result.GeneratedSyntaxTrees, tree => Path.GetFileName(tree.FilePath) == file).ToString();

    /// <summary>Loads the mod and what it references, apart from every other test's.</summary>
    public Assembly Load()
    {
        AssertBuilds();

        var context = new AssemblyLoadContext(Compilation.AssemblyName);

        foreach (var reference in _references)
            context.LoadFromStream(new MemoryStream(reference._image));

        return context.LoadFromStream(new MemoryStream(_image));
    }

    /// <summary>Loads the mod and calls its <c>Mod.Test.Run()</c>, a test written in the mod itself, which returns what it saw.</summary>
    public string[] RunTest() => (string[])Load().GetType("Mod.Test", throwOnError: true)!.GetMethod("Run")!.Invoke(null, [])!;

    /// <summary>Every generator, or every analyzer, that the generator project holds.</summary>
    public static IReadOnlyList<T> AllOf<T>()
        => [.. typeof(GameEventContractGenerator).Assembly.GetTypes()
            .Where(type => type is { IsAbstract: false, IsClass: true } && type.IsAssignableTo(typeof(T)))
            .OrderBy(type => type.FullName, StringComparer.Ordinal)
            .Select(type => (T)Activator.CreateInstance(type)!)];
}
