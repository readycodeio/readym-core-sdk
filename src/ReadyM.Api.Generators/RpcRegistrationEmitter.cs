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
    public static void Emit(StringBuilder sb, INamedTypeSymbol classSymbol, string handlersBase)
    {
        var name = classSymbol.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);

        sb.AppendLine();
        sb.AppendLine("    [global::System.ComponentModel.EditorBrowsable(global::System.ComponentModel.EditorBrowsableState.Never)]");
        sb.AppendLine("    internal static class Registration");
        sb.AppendLine("    {");
        sb.AppendLine($"        public static void Register({ArchetypeNames.DependencyContainer} services)");
        sb.AppendLine($"            => {handlersBase}.Register<{name}>(services);");
        sb.AppendLine("    }");
    }
}
