using System.Text;
using Microsoft.CodeAnalysis;
using ReadyM.Api.Generators.Derive.CSharp;

namespace ReadyM.Api.Generators.Saves.Columns;

/// <summary>Where one field's row code goes: the field, its columns, and the <c>WriteRow</c> or <c>ReadRow</c> being emitted.</summary>
internal sealed class SaveRowEmitContext(StringBuilder sb, CSharpMethodState methodState, SaveColumnPlan plan)
{
    // A statement of the method body
    private const string Indent = "        ";

    public string Field => plan.Field.Source.Name;
    public ITypeSymbol Type => plan.Field.Source.Type;
    public string TypeName => DeriveCSharpUtils.FullyQualifiedTypeName(Type);
    public SaveColumn[] Columns => plan.Columns;

    /// <summary>A local name no other field's code in this method uses.</summary>
    public string NewVarName(string name) => methodState.NewVarName(name);

    /// <summary>One line of the body; <paramref name="line"/> starts with its own indent inside a block.</summary>
    public void AppendLine(string line) => sb.Append(Indent).AppendLine(line);

    /// <summary>A state for the shared save code emitters, writing inside a block this field's code opened.</summary>
    public CSharpEmitState BlockEmitState()
    {
        var state = new CSharpEmitState(sb, methodState);
        state.ResetIndent(Indent + "    ");
        return state;
    }
}
