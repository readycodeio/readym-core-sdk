using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Xml;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace ReadyM.SDK.Lua.Definitions;

/// <summary>Read the SDK as data. Target assemblies and their custom attributes are never executed.</summary>
internal sealed class SdkMetadata
{
    private readonly Dictionary<string, XElement> _docs = new(StringComparer.Ordinal);
    private readonly List<string> _warnings = [];
    public IReadOnlyList<string> Warnings => _warnings;
    public SortedDictionary<string, INamedTypeSymbol> Types { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, INamedTypeSymbol> Catalogs { get; } = new(StringComparer.Ordinal);
    public List<IMethodSymbol> Extensions { get; } = [];
    public ILookup<ITypeSymbol, ITypeSymbol> Conversions { get; private set; } = null!;

    private static (Dictionary<string, string> Files, HashSet<string> Visible) Resolve(
        IEnumerable<string> roots, IEnumerable<string> searchDirectories)
    {
        var paths = roots.Select(Path.GetFullPath).Distinct().Order(StringComparer.Ordinal).ToArray();
        var dirs = paths.Select(path => Path.GetDirectoryName(path)!)
            .Concat(searchDirectories.Select(Path.GetFullPath)).Distinct().ToArray();
        foreach (var dir in dirs)
            if (!Directory.Exists(dir))
                throw new DirectoryNotFoundException($"Missing reference directory: {dir}");

        var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var visible = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var pending = new Queue<(string Path, bool Visible)>();
        var queued = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in paths)
        {
            pending.Enqueue((path, true));
            queued.Add(Path.GetFileNameWithoutExtension(path));
        }
        // Resolve system symbols against the running .NET framework, not the tool's application dependencies.
        var framework = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
        foreach (var dll in Directory.EnumerateFiles(framework, "*.dll"))
            if (Path.GetFileName(dll).StartsWith("System.", StringComparison.Ordinal) ||
                Path.GetFileName(dll) is "mscorlib.dll" or "netstandard.dll")
                files.Add(Path.GetFileNameWithoutExtension(dll), dll);

        while (pending.TryDequeue(out var item))
        {
            using var stream = File.OpenRead(item.Path);
            using var image = new PEReader(stream);
            var reader = image.GetMetadataReader();
            string name = reader.GetString(reader.GetAssemblyDefinition().Name);
            if (!files.TryAdd(name, item.Path) && files[name] != item.Path)
                throw new InvalidOperationException($"Conflicting assemblies for {name}: {files[name]} and {item.Path}");
            if (!item.Visible || !visible.Add(name)) continue;

            foreach (var handle in reader.AssemblyReferences)
            {
                string dependency = reader.GetString(reader.GetAssemblyReference(handle).Name);
                bool sdk = dependency.StartsWith("ReadyM.", StringComparison.Ordinal) &&
                           dependency is not ("ReadyM.SDK.Lua" or "ReadyM.Api.Generators");
                if (files.ContainsKey(dependency) || !queued.Add(dependency)) continue;

                // Only resolve simple assembly names inside the chosen search paths.
                if (dependency.IndexOfAny(['/', '\\', ':']) >= 0)
                    throw new InvalidDataException($"Invalid reference name in {name}: {dependency}");
                string? match = dirs.Select(dir => Path.Combine(dir, dependency + ".dll")).FirstOrDefault(File.Exists);
                if (match != null) pending.Enqueue((match, sdk));
                else if (sdk) throw new FileNotFoundException($"{name} requires {dependency}.dll. Supply --reference-dir.");
            }
        }

        if (visible.Contains("ReadyM.SDK.Client") && visible.Contains("ReadyM.SDK.Server"))
            throw new InvalidOperationException("Generate server and client SDK libraries separately.");
        return (files, visible);
    }

    public static SdkMetadata Read(IEnumerable<string> roots, IEnumerable<string> searchDirectories)
    {
        var (files, visible) = Resolve(roots, searchDirectories);
        var references = files.ToDictionary(p => p.Key, p => MetadataReference.CreateFromFile(p.Value),
            StringComparer.OrdinalIgnoreCase);
        var compilation = CSharpCompilation.Create("Editor", references: references.Values);
        var metadata = new SdkMetadata();
        var types = new HashSet<INamedTypeSymbol>(SymbolEqualityComparer.Default);
        foreach (string name in visible.Order(StringComparer.Ordinal))
        {
            metadata.ReadDocs(Path.ChangeExtension(files[name], ".xml"));
            var assembly = (IAssemblySymbol)compilation.GetAssemblyOrModuleSymbol(references[name])!;
            var game = Has(assembly, "ReadyM.SDK.Attributes.GameSdkAttribute");
            foreach (var type in Exported(assembly.GlobalNamespace))
            {
                if (type.IsStatic)
                {
                    var methods = type.GetMembers().OfType<IMethodSymbol>().ToArray();
                    metadata.Extensions.AddRange(methods.Where(m =>
                        m.DeclaredAccessibility == Accessibility.Public && m.IsStatic &&
                        (m.IsExtensionMethod || m.Parameters.Length == 1 && m.Name.StartsWith("get_", StringComparison.Ordinal))));
                    // Roslyn consumes ExtensionAttribute when importing metadata.
                    if (methods.Any(m => m.IsExtensionMethod || m.Parameters.Length == 1 &&
                                         m.Name.StartsWith("get_", StringComparison.Ordinal))) continue;
                }
                if (Has(type, "System.Runtime.CompilerServices.ExtensionAttribute") || Hidden(type) || IsAttribute(type))
                    continue;
                types.Add(type);
                if (!game || type.TypeKind != TypeKind.Interface) continue;
                foreach (var parameter in type.GetMembers().OfType<IMethodSymbol>().SelectMany(m => m.Parameters))
                    if (parameter.Type is INamedTypeSymbol { TypeKind: TypeKind.Enum, DeclaredAccessibility: Accessibility.Public } value)
                        types.Add(value);
            }
        }
        foreach (string system in new[] { "System.Numerics.Vector2", "System.Numerics.Vector3", "System.Numerics.Vector4",
                     "System.Numerics.Quaternion", "System.TimeSpan", "System.DateTime", "System.Guid" })
            if (compilation.GetTypeByMetadataName(system) is { } type)
                types.Add(type);

        metadata.Index(types);
        return metadata;
    }

    private void Index(IEnumerable<INamedTypeSymbol> types)
    {
        // LuaTypes.Find merges a service interface with one static catalog of the same name.
        foreach (var group in types.GroupBy(LuaNames.Name).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            if (!LuaNames.Identifier(group.Key)) continue;
            if (group.Count() == 1)
                Types.Add(group.Key, group.Single());
            else if (group.Count() == 2 && group.FirstOrDefault(t => t.TypeKind == TypeKind.Interface &&
                         t.Name == "I" + group.Key) is { } service && group.FirstOrDefault(t => t.IsStatic) is { } catalog)
            {
                Types.Add(group.Key, service);
                Catalogs.Add(group.Key, catalog);
            }
            else
                _warnings.Add($"Omitting ambiguous global {group.Key}: " +
                    string.Join(", ", group.Select(t => t.ToDisplayString()).Order(StringComparer.Ordinal)));
        }
        // LuaValues.TryConvert looks for implicit operators on both the source and the destination.
        Conversions = Types.Values.SelectMany(type => type.GetMembers("op_Implicit"))
            .OfType<IMethodSymbol>().Where(m => m.DeclaredAccessibility == Accessibility.Public && m.Parameters.Length == 1)
            .ToLookup<IMethodSymbol, ITypeSymbol, ITypeSymbol>(m => m.ReturnType, m => m.Parameters[0].Type,
                SymbolEqualityComparer.Default);
    }

    private static IEnumerable<INamedTypeSymbol> Exported(INamespaceSymbol ns) =>
        ns.GetTypeMembers().Where(t => t.DeclaredAccessibility == Accessibility.Public && !t.IsGenericType)
            .Concat(ns.GetNamespaceMembers().SelectMany(Exported));

    private static bool IsAttribute(INamedTypeSymbol type)
    {
        for (var parent = type.BaseType; parent != null; parent = parent.BaseType)
            if (parent.ToDisplayString() == "System.Attribute") return true;
        return false;
    }

    internal static bool Has(ISymbol symbol, string attribute) =>
        symbol.GetAttributes().Any(a => a.AttributeClass?.ToDisplayString() == attribute);

    internal static bool Hidden(ISymbol symbol) => symbol.GetAttributes().Any(a =>
        a.AttributeClass?.ToDisplayString() == "System.ComponentModel.EditorBrowsableAttribute" &&
        a.ConstructorArguments is [{ Value: 1 }]);

    private void ReadDocs(string path)
    {
        if (!File.Exists(path)) return;
        using var reader = XmlReader.Create(path, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit });
        foreach (var member in XDocument.Load(reader).Descendants("member"))
            if (member.Attribute("name")?.Value is { } key) _docs.TryAdd(key, member);
    }

    public string Summary(ISymbol symbol)
    {
        var id = symbol.OriginalDefinition.GetDocumentationCommentId();
        // Generated archetype fields inherit the corresponding mixin's XML documentation.
        for (int depth = 0; depth < 16 && id != null && _docs.TryGetValue(id, out var doc); depth++)
        {
            if (doc.Element("summary") is { } summary)
            {
                var value = string.Concat(summary.Nodes().Select(node => node switch
                {
                    XText text => text.Value,
                    XElement e => e.Attribute("cref")?.Value.Split('.').Last() ?? e.Attribute("name")?.Value ?? e.Value,
                    _ => ""
                }));
                return string.Join(" ", value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            }
            id = doc.Element("inheritdoc")?.Attribute("cref")?.Value;
        }
        return "";
    }
}
