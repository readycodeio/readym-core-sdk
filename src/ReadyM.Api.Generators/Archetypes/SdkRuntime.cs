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
    /// <summary>A shared project: no query binding, nothing restricted.</summary>
    None,

    /// <summary>A client mod: replicated values are written only by override.</summary>
    Client,

    /// <summary>A server mod.</summary>
    Server,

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

    private const string ClientHalf = "ReadyM.SDK.Client";

    private const string ServerHalf = "ReadyM.SDK.Server";

    public const string Allowed = "Auto, Client, Server, ClientHost, ServerHost, Both, None";

    public static readonly DiagnosticDescriptor UnknownValue = new(
        "READYM054",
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

    /// <summary>Only a client restricts how replicated values are written.</summary>
    public static bool RestrictsWrites(SdkSupportKind kind) => kind == SdkSupportKind.Client;

    private static SdkSupportKind? Stated(AnalyzerConfigOptionsProvider options)
        => options.GlobalOptions.TryGetValue(Property, out var value)
           && System.Enum.TryParse<SdkSupportKind>(value.Trim(), ignoreCase: true, out var kind)
           && System.Enum.IsDefined(typeof(SdkSupportKind), kind)
            ? kind
            : null;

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
            _ => SdkSupportKind.None,
        };
    }
}
