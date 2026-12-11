using System.Linq;
using Microsoft.CodeAnalysis;

namespace ReadyM.Api.Generators.Analyzers;

internal static class CreateHandlers
{
    /// <summary>Whether the code sits in a create handler, where the shape is authoring its own entity.</summary>
    public static bool Encloses(ISymbol? containing)
    {
        for (var symbol = containing; symbol is IMethodSymbol method; symbol = symbol.ContainingSymbol)
            if (method.GetAttributes().Any(attribute => attribute.AttributeClass?.Name == "CreateHandlerAttribute"))
                return true;

        return false;
    }
}
