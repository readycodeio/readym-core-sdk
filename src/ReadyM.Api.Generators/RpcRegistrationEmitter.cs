using System.Text;
using Microsoft.CodeAnalysis;
using ReadyM.Api.Generators.Archetypes;

namespace ReadyM.Api.Generators;

/// <summary>
/// The registration that puts an RPC class in DI, which both sides emit the same way, through their handler base. A mod
/// names only its contracts, the way a <c>[Service]</c> names nothing at all.
/// </summary>
internal static class RpcRegistrationEmitter
{
    /// <param name="handlersBase">The handler base, which registers the class and late-binds what it left out.</param>
    /// <param name="manifest">The manifest of the contract set the class implements.</param>
    public static void Emit(StringBuilder sb, INamedTypeSymbol classSymbol, string handlersBase, string manifest)
    {
        var name = classSymbol.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);

        sb.AppendLine($$"""

    [global::System.ComponentModel.EditorBrowsable(global::System.ComponentModel.EditorBrowsableState.Never)]
    internal static class Registration
    {
        public static void Register({{ArchetypeNames.DependencyContainer}} services)
            => {{handlersBase}}.Register<{{name}}>(services, {{manifest}}.Id);
    }
""");
    }
}
