using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace ReadyM.Api.Generators.Archetypes;

/// <summary>
/// Which side a project is for. One build property, <c>SdkRuntime</c>, says so, and everything that depends on the
/// side reads it. It is <c>Auto</c> unless a project states otherwise, which guesses from the SDK halves the project
/// references; any other value is taken as stated, whatever the project references.
/// </summary>
internal enum SdkSupportKind
{
    /// <summary>A mod's shared project: no query binding, nothing restricted.</summary>
    Common,

    /// <summary>A client mod: replicated values are written only by override.</summary>
    Client,

    /// <summary>A server mod.</summary>
    Server,

    /// <summary>The game integration's own shared project, which is no mod's: no query binding, and the helpers a host has.</summary>
    CommonHost,

    /// <summary>The game integration on the client: it writes the values as the game reports them.</summary>
    ClientHost,

    /// <summary>The game integration on the server.</summary>
    ServerHost,

    /// <summary>A project that tests both halves: nothing restricted.</summary>
    Both,
}

/// <summary>
/// A client never writes a value straight into a chunk: that path skips the component's policy and its masks, which
/// is the whole of what a client write has to obey. A server writes what it likes, so it keeps them.
/// </summary>
internal static class SdkRuntime
{
    private const string Property = "build_property.SdkRuntime";

    private const string CompanionProperty = "build_property.SdkCompanionOf";

    private const string ClientHalf = "ReadyM.SDK.Client";

    private const string ServerHalf = "ReadyM.SDK.Server";

    public const string Allowed = "Auto, Common, Client, Server, CommonHost, ClientHost, ServerHost, Both";

    public static readonly DiagnosticDescriptor UnknownValue = new(
        "READYM057",
        "Unknown SdkRuntime value",
        "SdkRuntime is '{0}', which is not one of " + Allowed + "; it is treated as Auto",
        "ReadyM",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true,
        description: "SdkRuntime says which side a project is for. Auto, or leaving it out, guesses from the SDK "
            + "halves the project references.");

    /// <summary>
    /// A stated value is that side, whatever the project references. <c>Auto</c>, an unset property and a value
    /// that is none of the allowed ones (see <see cref="Unrecognised"/>) take the side from the referenced halves.
    /// </summary>
    public static SdkSupportKind Of(Compilation compilation, AnalyzerConfigOptionsProvider options)
        => Stated(options) ?? Guess(compilation);

    /// <summary>The value the project set that is not an allowed one, or null.</summary>
    public static string? Unrecognised(AnalyzerConfigOptionsProvider options)
        => options.GlobalOptions.TryGetValue(Property, out var value)
           && !string.IsNullOrWhiteSpace(value)
           && !value.Trim().Equals("Auto", System.StringComparison.OrdinalIgnoreCase)
           && Stated(options) is null
            ? value
            : null;

    /// <summary>
    /// The query types a binding is emitted for: the client's for a client side, the server's for a server side, both for
    /// <see cref="SdkSupportKind.Both"/>, and none for <see cref="SdkSupportKind.Common"/> and <see cref="SdkSupportKind.CommonHost"/>. Whether the project references
    /// that half is not asked: a side that states it is for the client, and does not reference it, gets a binding that
    /// does not compile, and that is the message.
    /// </summary>
    public static ImmutableArray<QueryTarget> Queries(SdkSupportKind kind) => kind switch
    {
        SdkSupportKind.Client or SdkSupportKind.ClientHost => [Client()],
        SdkSupportKind.Server or SdkSupportKind.ServerHost => [Server()],
        SdkSupportKind.Both => [Client(), Server()],
        _ => [],
    };

    // Both halves have a query over one to six shapes, which is as many as a view is composed of (ChunkViews goes to
    // six). A binding for an arity a half did not have would not compile.
    private static QueryTarget Client() => new("global::ReadyM.SDK.Client.Entities.EntityQuery", [1, 2, 3, 4, 5, 6]);

    private static QueryTarget Server() => new("global::ReadyM.SDK.Server.Entities.EntityQuery", [1, 2, 3, 4, 5, 6]);

    /// <summary>One half's query type, and how many shapes it can be asked for.</summary>
    internal sealed class QueryTarget(string qualified, ImmutableArray<int> arities)
    {
        public string Qualified { get; } = qualified;

        public bool Supports(int arity) => arities.Contains(arity);
    }

    /// <summary>
    /// The kinds that are the game integration's: they convert from the internal component API to the views, which
    /// a mod does not. <see cref="SdkSupportKind.Both"/> is the SDK's own test projects, which test those helpers.
    /// </summary>
    public static bool IsHost(SdkSupportKind kind)
        => kind is SdkSupportKind.CommonHost or SdkSupportKind.ClientHost or SdkSupportKind.ServerHost or SdkSupportKind.Both;

    /// <summary>Whether the project is for the client: it generates the client's members of the shapes it is the companion of.</summary>
    public static bool HasClient(SdkSupportKind kind)
        => kind is SdkSupportKind.Client or SdkSupportKind.ClientHost or SdkSupportKind.Both;

    /// <summary>Whether the project is for the server: it generates the server's members of the shapes it is the companion of.</summary>
    public static bool HasServer(SdkSupportKind kind)
        => kind is SdkSupportKind.Server or SdkSupportKind.ServerHost or SdkSupportKind.Both;

    /// <summary>
    /// The assemblies this project is the companion of, from <c>SdkCompanionOf</c>: names separated by <c>;</c>, trimmed,
    /// with empty entries dropped. Unset gives none.
    /// </summary>
    public static ImmutableArray<string> CompanionOf(AnalyzerConfigOptionsProvider options)
    {
        if (!options.GlobalOptions.TryGetValue(CompanionProperty, out var value) || string.IsNullOrWhiteSpace(value))
            return ImmutableArray<string>.Empty;

        return [.. value.Split(';').Select(name => name.Trim()).Where(name => name.Length > 0)];
    }

    /// <summary>Only a client restricts how replicated values are written.</summary>
    public static bool RestrictsWrites(SdkSupportKind kind) => kind == SdkSupportKind.Client;

    /// <summary>
    /// Only the member names, in any case and padded with whitespace. <c>Enum.TryParse</c> would also take a number or a
    /// comma list, which are not something anyone means by it.
    /// </summary>
    private static SdkSupportKind? Stated(AnalyzerConfigOptionsProvider options)
    {
        if (!options.GlobalOptions.TryGetValue(Property, out var value))
            return null;

        var trimmed = value.Trim();

        foreach (SdkSupportKind kind in System.Enum.GetValues(typeof(SdkSupportKind)))
            if (trimmed.Equals(kind.ToString(), System.StringComparison.OrdinalIgnoreCase))
                return kind;

        return null;
    }

    private static SdkSupportKind Guess(Compilation compilation)
    {
        var client = false;
        var server = false;

        foreach (var assembly in compilation.SourceModule.ReferencedAssemblySymbols)
        {
            client |= assembly.Name == ClientHalf;
            server |= assembly.Name == ServerHalf;
        }

        return (client, server) switch
        {
            (true, true) => SdkSupportKind.Both,
            (true, false) => SdkSupportKind.Client,
            (false, true) => SdkSupportKind.Server,
            _ => SdkSupportKind.Common,
        };
    }
}
