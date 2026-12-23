using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.Extensions.Logging;

namespace ReadyM.SDK.Lua;

/// <summary>
/// Builds a mod's Lua files into the assemblies its loader then loads as any mod's: runs the files, writes what they
/// declared as C#, and compiles it with the SDK's generators.
/// </summary>
public static class LuaMods
{
    public const string SharedFile = "shared.lua";

    // The built assembly finds its script here by the mod's id: it is created by the loader, which knows nothing of Lua
    private static readonly ConcurrentDictionary<string, LuaMod> Built = new(StringComparer.Ordinal);

    public static LuaMod Of(string id) => Built[id];

    /// <summary>
    /// Builds the mod in the folder, if it is a Lua one. sdk: the assemblies this side's mods are written against;
    /// loaded: the mods loaded before it, whose types it may name.
    /// </summary>
    /// <param name="side">Server or Client, as SdkRuntime says it.</param>
    /// <exception cref="LuaBuildException">What it declared does not compile.</exception>
    public static bool Build(
        string id, string folder, string side, IReadOnlyList<Assembly> sdk, IReadOnlyList<Assembly> loaded, ILogger logger)
    {
        var main = Path.Combine(folder, side.ToLowerInvariant() + ".lua");
        if (!File.Exists(main))
            return false;

        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        var mod = new LuaMod(id, logger);
        var shared = Path.Combine(folder, SharedFile);
        if (File.Exists(shared))
            mod.Run(shared, shared: true);
        mod.Run(main, shared: false);
        mod.EndDeclaring();
        var ran = System.Diagnostics.Stopwatch.GetElapsedTime(started);

        var ns = string.Concat(id.Select(c => char.IsLetterOrDigit(c) || c == '.' ? c : '_'));
        var context = AssemblyLoadContext.GetLoadContext(sdk[0])!;
        var core = new[] { typeof(LuaMods).Assembly };
        var declared = mod.Declarations;
        string? common = null;

        if (declared.Shared.Count > 0)
        {
            // Built alike on both sides, so without either's half of the SDK
            common = Path.Combine(folder, ns + ".Common.dll");
            var both = loaded.Where(assembly => !References(assembly, sdk)).ToList();
            Compile(common, "Common", [LuaModSource.Types(ns, declared.Shared)], ReferencesOf(context, [.. core, .. both]), logger);
        }

        var references = ReferencesOf(context, [.. core, .. sdk, .. loaded]);
        if (common is not null)
            references.Add(common);
        var own = Path.Combine(folder, $"{ns}.{side}.dll");
        Compile(own, side, [LuaModSource.Types(ns, declared.Own), LuaModSource.Mod(ns, id, side, declared)], references, logger);

        Built[id] = mod;
        logger.LogInformation("Built the Lua mod {Id}: its files ran in {Ran:F0} ms, its build took {Built:F0} ms", id,
            ran.TotalMilliseconds, (System.Diagnostics.Stopwatch.GetElapsedTime(started) - ran).TotalMilliseconds);
        return true;
    }

    /// <summary>Once the mod's assemblies are loaded: each type the script declared gets its C# one.</summary>
    public static void Bind(string id, IEnumerable<Assembly> assemblies)
    {
        if (!Built.TryGetValue(id, out var mod))
            return;

        var types = assemblies.SelectMany(assembly => assembly.GetExportedTypes()).ToLookup(type => type.Name, StringComparer.Ordinal);
        foreach (var declared in mod.Declarations.Shared.Concat(mod.Declarations.Own))
            declared.Type = types[declared.Name].Single();
    }

    /// <summary>
    /// Skipped when the file was built from the same C#, references and generators: a change inside a script's functions
    /// changes none of them. So a second start loads what the first built, without the compiler.
    /// </summary>
    private static void Compile(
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

        var runtime = new SdkRuntimeOption(side);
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
            throw new LuaBuildException($"{Path.GetFileName(path)}: {string.Join(Environment.NewLine, problems)}");

        File.WriteAllBytes(path, image.ToArray());
        File.WriteAllText(keyFile, key);
    }

    private static string KeyOf(string side, IEnumerable<string> sources, IEnumerable<string> references)
    {
        var key = new System.Text.StringBuilder().AppendLine(side).AppendLine(typeof(LuaMods).Module.ModuleVersionId.ToString())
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
    private static HashSet<string> ReferencesOf(AssemblyLoadContext context, IEnumerable<Assembly> roots)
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

    private static bool References(Assembly assembly, IReadOnlyList<Assembly> any)
        => assembly.GetReferencedAssemblies().Any(reference => any.Any(one => one.GetName().Name == reference.Name));

    /// <summary>The one build property the generators read: which side the assembly is for.</summary>
    private sealed class SdkRuntimeOption(string side) : AnalyzerConfigOptionsProvider
    {
        public override AnalyzerConfigOptions GlobalOptions { get; } = new Options(side);

        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => GlobalOptions;

        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => GlobalOptions;

        private sealed class Options(string side) : AnalyzerConfigOptions
        {
            public override bool TryGetValue(string key, out string value)
            {
                value = side;
                return key == "build_property.SdkRuntime";
            }
        }
    }
}

/// <summary>A Lua mod's declarations did not compile, with what the compiler and the SDK's generators said.</summary>
public sealed class LuaBuildException(string message) : Exception(message);
