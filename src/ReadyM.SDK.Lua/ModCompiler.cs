using System.Reflection;
using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.Extensions.Logging;

namespace ReadyM.SDK.Lua;

/// <summary>C# into a mod's assembly, with the SDK's generators and analyzers, as a mod author's own build does it.</summary>
public static class ModCompiler
{
    /// <summary>
    /// Skipped when the file was built from the same C#, references and generators: a change inside a script's functions
    /// changes none of them. So a second start loads what the first built, without the compiler.
    /// </summary>
    public static void Compile(
        string path, string side, IReadOnlyList<string> sources, IReadOnlyCollection<string> references, ILogger logger)
    {
        var keyFile = path + ".key";
        var key = KeyOf(side, sources, references);
        if (File.Exists(path) && File.Exists(keyFile) && File.ReadAllText(keyFile) == key)
            return;

        var options = new CSharpParseOptions(LanguageVersion.Preview);
        var compilation = CSharpCompilation.Create(
            Path.GetFileNameWithoutExtension(path),
            sources.Select((source, i) => CSharpSyntaxTree.ParseText(source, options, $"Lua{i}.cs")),
            references.Select(reference => MetadataReference.CreateFromFile(reference)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true,
                optimizationLevel: OptimizationLevel.Release, nullableContextOptions: NullableContextOptions.Enable));

        var runtime = new SdkRuntimeOption(side, Path.GetFileNameWithoutExtension(path));
        var driver = CSharpGeneratorDriver.Create(OfTheSdk<GeneratorAttribute, IIncrementalGenerator>().Select(one => one.AsSourceGenerator()),
                parseOptions: options, optionsProvider: runtime)
            .RunGeneratorsAndUpdateCompilation(compilation, out var completed, out _);

        // A generator that throws contributes nothing and is only a warning to the compiler
        var problems = driver.GetRunResult().Results.Where(result => result.Exception is not null)
            .Select(result => $"{result.Generator.GetGeneratorType().Name}: {result.Exception}").ToList();

        // Written whole or not at all: a half-written dll would be loaded next time
        using var image = new MemoryStream();
        var emitted = completed.Emit(image);

        // The SDK's rules for what a mod declares are its analyzers', which a generator that met a breach leaves to say it
        var analyzed = completed.WithAnalyzers([.. OfTheSdk<DiagnosticAnalyzerAttribute, DiagnosticAnalyzer>()], new AnalyzerOptions([], runtime))
            .GetAnalyzerDiagnosticsAsync().GetAwaiter().GetResult();
        var said = driver.GetRunResult().Diagnostics.Concat(emitted.Diagnostics).Concat(analyzed).ToList();
        problems.AddRange(said.Where(one => one.Severity == DiagnosticSeverity.Error).Select(one => one.ToString()).Distinct());
        foreach (var warning in said.Where(one => one.Severity == DiagnosticSeverity.Warning && one.Id.StartsWith("READYM", StringComparison.Ordinal)))
            logger.LogWarning("{Assembly}: {Warning}", Path.GetFileName(path), warning.ToString());
        if (problems.Count > 0)
            throw new ModBuildException($"{Path.GetFileName(path)}: {string.Join(Environment.NewLine, problems)}");

        File.WriteAllBytes(path, image.ToArray());
        File.WriteAllText(keyFile, key);
    }

    private static string KeyOf(string side, IEnumerable<string> sources, IEnumerable<string> references)
    {
        var key = new System.Text.StringBuilder().AppendLine(side).AppendLine(typeof(ModCompiler).Module.ModuleVersionId.ToString())
            .AppendLine(Assembly.Load("ReadyM.Api.Generators").ManifestModule.ModuleVersionId.ToString());
        foreach (var file in references.Order(StringComparer.Ordinal).Select(path => new FileInfo(path)))
            key.AppendLine($"{file.Name} {file.Length} {file.LastWriteTimeUtc.Ticks}");
        foreach (var source in sources)
            key.AppendLine(source);
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(key.ToString())));
    }

    /// <summary>Every generator, or analyzer, the SDK's package has, as a C# mod's build runs them.</summary>
    private static IEnumerable<T> OfTheSdk<TAttribute, T>() where TAttribute : Attribute
        => Assembly.Load("ReadyM.Api.Generators").GetTypes()
            .Where(type => type.IsDefined(typeof(TAttribute), inherit: false) && type.IsAssignableTo(typeof(T)))
            .Select(type => (T)Activator.CreateInstance(type, nonPublic: true)!);

    /// <summary>The files of the roots and of all they reference, each assembly once.</summary>
    public static HashSet<string> ReferencesOf(AssemblyLoadContext context, IEnumerable<Assembly> roots)
    {
        var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var pending = new Queue<Assembly>(roots.Append(typeof(object).Assembly));

        // What the generated code names without the SDK referencing it is still the framework's
        foreach (var file in Directory.EnumerateFiles(Path.GetDirectoryName(typeof(object).Assembly.Location)!, "*.dll"))
            if (Path.GetFileName(file) is var name && (name.StartsWith("System.", StringComparison.Ordinal) || name is "mscorlib.dll" or "netstandard.dll")
                && !name.Contains("Native", StringComparison.Ordinal))
                files.TryAdd(Path.GetFileNameWithoutExtension(file), file);

        while (pending.TryDequeue(out var assembly))
        {
            if (assembly.Location.Length == 0 || !files.TryAdd(assembly.GetName().Name!, assembly.Location))
                continue;

            foreach (var reference in assembly.GetReferencedAssemblies().Where(reference => !files.ContainsKey(reference.Name!)))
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

        return [.. files.Values];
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
                // The Lua loader emits X.Server.dll alongside X.Common.dll.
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
