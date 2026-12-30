using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.Extensions.Logging;

namespace ReadyM.SDK.Lua;

/// <summary>C# into a mod's assembly, with the SDK's generators and analyzers, as a mod author's own build does it.</summary>
public sealed class ModCompiler(AssemblyLoadContext context)
{
    // One load pass. Later mods can compile against earlier mods even when they have no path.
    private readonly Dictionary<Assembly, MetadataReference> _generated = new();
    private readonly Dictionary<string, MetadataReference> _files = new(StringComparer.Ordinal);

    internal Assembly Load(byte[] image, MetadataReference? reference = null)
    {
        using var stream = new MemoryStream(image, writable: false);
        // The relay can start several worlds in one CLR. They must share the same component types.
        // Reuse only an identical deterministic build. A changed schema needs a new load context.
        using var pe = new PEReader(stream, PEStreamOptions.LeaveOpen);
        var metadata = pe.GetMetadataReader();
        var id = metadata.GetGuid(metadata.GetModuleDefinition().Mvid);
        var name = metadata.GetString(metadata.GetAssemblyDefinition().Name);
        var assembly = context.Assemblies.FirstOrDefault(a => string.Equals(a.GetName().Name, name, StringComparison.OrdinalIgnoreCase));
        if (assembly is null)
        {
            stream.Position = 0;
            assembly = context.LoadFromStream(stream);
        }
        else if (assembly.ManifestModule.ModuleVersionId != id)
            throw new ModBuildException($"{name} has already loaded with different declarations. Restart the host to change them.");
        _generated.Add(assembly, reference ?? MetadataReference.CreateFromImage(image));
        return assembly;
    }

    /// <summary>Emit a managed image without creating any files. The caller chooses its load context.</summary>
    public static byte[] Compile(
        string name, string side, IReadOnlyList<string> sources, IEnumerable<MetadataReference> references, ILogger logger)
    {
        var options = new CSharpParseOptions(LanguageVersion.Preview);
        var compilation = CSharpCompilation.Create(
            name,
            sources.Select((source, i) => CSharpSyntaxTree.ParseText(source, options, $"Lua{i}.cs")),
            references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true, deterministic: true,
                optimizationLevel: OptimizationLevel.Release, nullableContextOptions: NullableContextOptions.Enable));

        var runtime = new SdkRuntimeOption(side, name);
        var driver = CSharpGeneratorDriver.Create(OfTheSdk<GeneratorAttribute, IIncrementalGenerator>().Select(one => one.AsSourceGenerator()),
                parseOptions: options, optionsProvider: runtime)
            .RunGeneratorsAndUpdateCompilation(compilation, out var completed, out _);

        // A generator that throws contributes nothing and is only a warning to the compiler
        var problems = driver.GetRunResult().Results.Where(result => result.Exception is not null)
            .Select(result => $"{result.Generator.GetGeneratorType().Name}: {result.Exception}").ToList();

        using var image = new MemoryStream();
        var emitted = completed.Emit(image);

        // The SDK's rules for what a mod declares are its analyzers', which a generator that met a breach leaves to say it
        var analyzed = completed.WithAnalyzers([.. OfTheSdk<DiagnosticAnalyzerAttribute, DiagnosticAnalyzer>()], new AnalyzerOptions([], runtime))
            .GetAnalyzerDiagnosticsAsync().GetAwaiter().GetResult();
        var said = driver.GetRunResult().Diagnostics.Concat(emitted.Diagnostics).Concat(analyzed).ToList();
        problems.AddRange(said.Where(one => one.Severity == DiagnosticSeverity.Error).Select(one => one.ToString()).Distinct());
        foreach (var warning in said.Where(one => one.Severity == DiagnosticSeverity.Warning && one.Id.StartsWith("READYM", StringComparison.Ordinal)))
            logger.LogWarning("{Assembly}: {Warning}", name, warning.ToString());
        if (problems.Count > 0)
            throw new ModBuildException($"{name}: {string.Join(Environment.NewLine, problems)}");

        return image.ToArray();
    }

    /// <summary>Every generator, or analyzer, the SDK's package has, as a C# mod's build runs them.</summary>
    private static IEnumerable<T> OfTheSdk<TAttribute, T>() where TAttribute : Attribute
        => Assembly.Load("ReadyM.Api.Generators").GetTypes()
            .Where(type => type.IsDefined(typeof(TAttribute), inherit: false) && type.IsAssignableTo(typeof(T)))
            .Select(type => (T)Activator.CreateInstance(type, nonPublic: true)!);

    /// <summary>One metadata reference per assembly name, whether installed or generated by this pass.</summary>
    internal List<MetadataReference> ReferencesOf(IEnumerable<Assembly> roots)
    {
        var references = new Dictionary<string, MetadataReference>(StringComparer.OrdinalIgnoreCase);
        var pending = new Queue<Assembly>(roots.Append(typeof(object).Assembly));

        MetadataReference FromFile(string path)
        {
            if (!_files.TryGetValue(path, out var reference))
                _files.Add(path, reference = MetadataReference.CreateFromFile(path));
            return reference;
        }

        // Generators can mention framework types that no mod or SDK assembly references directly.
        foreach (var file in Directory.EnumerateFiles(Path.GetDirectoryName(typeof(object).Assembly.Location)!, "*.dll"))
            if (Path.GetFileName(file) is var name && (name.StartsWith("System.", StringComparison.Ordinal) || name is "mscorlib.dll" or "netstandard.dll")
                && !name.Contains("Native", StringComparison.Ordinal))
                references.TryAdd(Path.GetFileNameWithoutExtension(file), FromFile(file));

        while (pending.TryDequeue(out var assembly))
        {
            var name = assembly.GetName().Name!;
            if (references.ContainsKey(name))
                continue;
            if (_generated.TryGetValue(assembly, out var image))
                references.Add(name, image);
            else if (!assembly.IsDynamic && assembly.Location.Length > 0)
                references.Add(name, FromFile(assembly.Location));
            else
                continue;

            foreach (var reference in assembly.GetReferencedAssemblies().Where(reference => !references.ContainsKey(reference.Name!)))
            {
                try
                {
                    pending.Enqueue(context.LoadFromAssemblyName(reference));
                }
                catch (FileNotFoundException)
                {
                    // Not shipped, so nothing a mod can name
                }
            }
        }

        return [.. references.Values];
    }

    /// <summary>Build properties for the SDK generators, including the managed server companion assembly.</summary>
    private sealed class SdkRuntimeOption(string side, string assemblyName) : AnalyzerConfigOptionsProvider
    {
        public override AnalyzerConfigOptions GlobalOptions { get; } = new Options(side, assemblyName);

        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => GlobalOptions;

        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => GlobalOptions;

        private sealed class Options(string side, string assemblyName) : AnalyzerConfigOptions
        {
            public override bool TryGetValue(string key, out string value)
            {
                // The generated common and server assemblies share a name prefix.
                if (key == "build_property.SdkServerCompanion" && side == "Common" && assemblyName.EndsWith(".Common", StringComparison.Ordinal))
                {
                    value = assemblyName[..^".Common".Length] + ".Server";
                    return true;
                }
                value = side;
                return key == "build_property.SdkRuntime";
            }
        }
    }
}

/// <summary>A mod's C# did not compile, with what the compiler and the SDK's generators said.</summary>
public sealed class ModBuildException(string message) : Exception(message);
