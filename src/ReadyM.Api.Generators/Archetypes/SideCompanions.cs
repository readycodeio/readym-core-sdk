using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

namespace ReadyM.Api.Generators.Archetypes;

/// <summary>
/// Who generates the side members of a shared assembly's shapes: worked out in the shared project, written into its
/// assembly, and read back from there by every project that references it.
/// </summary>
/// <remarks>
/// The shared project is the one place that knows both its companions, so it says who they are, and a companion
/// states nothing. Read from the referenced assembly, the answer is the same in every project that asks.
/// </remarks>
internal static class SideCompanions
{
    /// <summary>The build property that names the client companion, as a message tells an author to set it.</summary>
    public const string ClientSetting = "SdkClientCompanion";

    /// <summary>The build property that names the server companion.</summary>
    public const string ServerSetting = "SdkServerCompanion";

    private const string ClientProperty = "build_property." + ClientSetting;

    private const string ServerProperty = "build_property." + ServerSetting;

    private const string Attribute = "ReadyM.SDK.Attributes.SideCompanionsAttribute";

    private const string QualifiedAttribute = "global::ReadyM.SDK.Attributes.SideCompanions";

    /// <summary>The value that says a side has no companion, in any case.</summary>
    private const string None = "None";

    /// <summary>The suffix of a shared assembly whose companions are named after it.</summary>
    private const string Common = ".Common";

    /// <summary>
    /// The assembly names of a shared assembly's two companions. A side with no companion has a null name, and is either
    /// switched off (<c>None</c> stated) or not named at all.
    /// </summary>
    public sealed class Names(string? client, string? server, bool clientOff = false, bool serverOff = false) : IEquatable<Names>
    {
        public string? Client { get; } = client;

        public string? Server { get; } = server;

        /// <summary>Whether the client side is switched off: the shared project stated <c>None</c> for it.</summary>
        public bool ClientOff { get; } = clientOff;

        /// <summary>Whether the server side is switched off: the shared project stated <c>None</c> for it.</summary>
        public bool ServerOff { get; } = serverOff;

        public bool Equals(Names? other)
            => other is not null
               && Client == other.Client
               && Server == other.Server
               && ClientOff == other.ClientOff
               && ServerOff == other.ServerOff;

        public override bool Equals(object? obj) => Equals(obj as Names);

        public override int GetHashCode() => (Client?.GetHashCode() ?? 0) ^ (Server?.GetHashCode() ?? 0);

        public override string ToString() => $"Client = {Show(Client, ClientOff)}, Server = {Show(Server, ServerOff)}";

        private static string Show(string? name, bool off) => name ?? (off ? None : "not named");
    }

    /// <summary>
    /// <c>SdkClientCompanion</c> and <c>SdkServerCompanion</c> where stated (<c>None</c> switches that side off);
    /// otherwise, for an assembly named <c>X.Common</c>, <c>X.Client</c> and <c>X.Serverside</c>; otherwise not named.
    /// </summary>
    public static Names Resolve(string assemblyName, AnalyzerConfigOptionsProvider options)
    {
        var stem = assemblyName.Length > Common.Length && assemblyName.EndsWith(Common, StringComparison.Ordinal)
            ? assemblyName.Substring(0, assemblyName.Length - Common.Length)
            : null;

        var (client, clientOff) = Side(options, ClientProperty, stem is null ? null : stem + ".Client");
        var (server, serverOff) = Side(options, ServerProperty, stem is null ? null : stem + ".Serverside");

        return new Names(client, server, clientOff, serverOff);
    }

    /// <summary>
    /// Whether the project states either property. A build passes every compiler-visible property, set or not, so a blank
    /// value is not a stated one.
    /// </summary>
    public static bool Stated(AnalyzerConfigOptionsProvider options)
        => Value(options, ClientProperty) is not null || Value(options, ServerProperty) is not null;

    /// <summary>
    /// Whether a companion name names an assembly. Assemblies are told apart by simple name without regard to case.
    /// </summary>
    public static bool Matches(string? companion, string? assemblyName)
        => companion is not null && string.Equals(companion, assemblyName, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The declaration for the shared project to compile in, such as
    /// <c>[assembly: global::ReadyM.SDK.Attributes.SideCompanions(Client = "X.Client", Server = null)]</c>: a named side
    /// with its name, a side switched off as null, and a side that is not named left out. Null when neither side is named
    /// or switched off.
    /// </summary>
    public static string? Declare(string assemblyName, AnalyzerConfigOptionsProvider options)
    {
        var names = Resolve(assemblyName, options);
        var arguments = new List<string>();

        Argument(arguments, "Client", names.Client, names.ClientOff);
        Argument(arguments, "Server", names.Server, names.ServerOff);

        if (arguments.Count == 0)
            return null;

        var writer = new SourceWriter();

        writer.Line("// <auto-generated/>");
        writer.Line();
        writer.Line($"[assembly: {QualifiedAttribute}({string.Join(", ", arguments)})]");

        return writer.ToString();
    }

    /// <summary>
    /// What a referenced assembly's <c>SideCompanionsAttribute</c> says; null when it carries none. A side set to null is
    /// switched off; a side left out is not named.
    /// </summary>
    public static Names? Of(IAssemblySymbol assembly)
    {
        foreach (var attribute in assembly.GetAttributes())
        {
            if (attribute.AttributeClass?.ToDisplayString() != Attribute)
                continue;

            string? client = null;
            string? server = null;
            var clientOff = false;
            var serverOff = false;

            foreach (var argument in attribute.NamedArguments)
            {
                var name = argument.Value.Value as string;

                if (argument.Key == "Client")
                    (client, clientOff) = (name, name is null);
                else if (argument.Key == "Server")
                    (server, serverOff) = (name, name is null);
            }

            return new Names(client, server, clientOff, serverOff);
        }

        return null;
    }

    /// <summary>Whether a project has a side's members of a shape, and if not, why: see <see cref="ReachOf"/>.</summary>
    public enum Reach
    {
        /// <summary>The members are generated here or in a companion this project references.</summary>
        Here,

        /// <summary>The project has no such side.</summary>
        NoSide,

        /// <summary>The shared assembly switched the side off: <c>None</c> was stated.</summary>
        Off,

        /// <summary>The shared assembly names no companion for the side.</summary>
        NotNamed,

        /// <summary>The shared assembly names a companion this project does not reference.</summary>
        NotReferenced,

        /// <summary>
        /// The shape is declared in a project for the other side, which generated its members for that side only.
        /// </summary>
        OtherSide,
    }

    /// <summary>
    /// Whether this project has the members of one side of a shape, and if not, why, with the companion's name for
    /// <see cref="Reach.NotReferenced"/> and <see cref="Reach.Here"/>. A project for the side has the members of its own
    /// shapes, of the shapes of a project for the side it references (which generated them itself), and of a shared
    /// assembly's shapes when it is that assembly's companion for the side or references it.
    /// </summary>
    public static (Reach Reach, string? Companion) ReachOf(
        Compilation compilation,
        SdkSupportKind kind,
        INamedTypeSymbol shape,
        bool client)
    {
        if (!(client ? SdkRuntime.HasClient(kind) : SdkRuntime.HasServer(kind)))
            return (Reach.NoSide, null);

        var declaring = shape.ContainingAssembly;

        if (SymbolEqualityComparer.Default.Equals(declaring, compilation.Assembly))
            return (Reach.Here, null);

        // A project for a side declares no companions: it generated its shapes' members of its own side itself, and
        // they are in its assembly beside the shape.
        if (Carries(declaring, shape, client))
            return (Reach.Here, declaring.Name);

        if (Carries(declaring, shape, !client))
            return (Reach.OtherSide, null);

        var named = Of(declaring);

        if (client ? named is { ClientOff: true } : named is { ServerOff: true })
            return (Reach.Off, null);

        if ((client ? named?.Client : named?.Server) is not { } companion)
            return (Reach.NotNamed, null);

        if (Matches(companion, compilation.AssemblyName)
            || compilation.SourceModule.ReferencedAssemblySymbols.Any(assembly => Matches(companion, assembly.Name)))
            return (Reach.Here, companion);

        return (Reach.NotReferenced, companion);
    }

    /// <summary>Whether an assembly holds the class of a side's members of a shape, which only a project for the side has.</summary>
    public static bool Carries(IAssemblySymbol assembly, INamedTypeSymbol shape, bool client)
        => assembly.GetTypeByMetadataName(MembersClassOf(shape, client)) is not null;

    /// <summary>The metadata name of the class of a side's members of a shape, which is in the shape's namespace.</summary>
    public static string MembersClassOf(INamedTypeSymbol shape, bool client)
    {
        var name = client ? SideMemberEmitter.ClientClassOf(shape) : SideMemberEmitter.ServerClassOf(shape);
        var ns = shape.ContainingNamespace is { IsGlobalNamespace: false } containing ? containing.ToDisplayString() : null;

        return ns is null ? name : $"{ns}.{name}";
    }

    /// <summary>
    /// The namespace to import for a side's members of a shape to be seen at a position, or null when it cannot be said
    /// for sure: the shape is in the global namespace, which is always in scope, or the class of its members is already
    /// found from that position, so whatever keeps the member from binding is something else.
    /// </summary>
    public static string? NotImported(SemanticModel model, int position, INamedTypeSymbol shape, bool client)
    {
        if (shape.ContainingNamespace is not { IsGlobalNamespace: false } ns)
            return null;

        var name = client ? SideMemberEmitter.ClientClassOf(shape) : SideMemberEmitter.ServerClassOf(shape);

        return model.LookupNamespacesAndTypes(position, name: name).IsEmpty ? ns.ToDisplayString() : null;
    }

    /// <summary>The build property that names a side's companion.</summary>
    public static string SettingOf(bool client) => client ? ClientSetting : ServerSetting;

    private static void Argument(List<string> arguments, string side, string? name, bool off)
    {
        if (name is not null)
            arguments.Add($"{side} = {SymbolDisplay.FormatLiteral(name, quote: true)}");
        else if (off)
            arguments.Add($"{side} = null");
    }

    /// <summary>One side: the stated name, switched off for <c>None</c>, or the default when nothing is stated.</summary>
    private static (string? Name, bool Off) Side(AnalyzerConfigOptionsProvider options, string property, string? fallback)
        => Value(options, property) switch
        {
            null => (fallback, false),
            var stated when stated.Equals(None, StringComparison.OrdinalIgnoreCase) => (null, true),
            var stated => (stated, false),
        };

    /// <summary>The trimmed value of a property, or null when it is unset or blank.</summary>
    private static string? Value(AnalyzerConfigOptionsProvider options, string property)
        => options.GlobalOptions.TryGetValue(property, out var value) && !string.IsNullOrWhiteSpace(value)
            ? value.Trim()
            : null;
}
