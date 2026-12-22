using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Text;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using ReadyM.Api.Generators.Derive.CSharp;
using ReadyM.Api.Generators.Derive.CSharp.Serialization;
using ReadyM.Api.Generators.Saves;
using ReadyM.Api.Generators.Saves.Columns;
using ReadyM.Api.Saves.Database;

namespace ReadyM.Api.Generators;

/// <summary>
/// Emits <c>WriteSave</c>/<c>ReadSave</c> for a struct marked <c>[DeriveSavableComponent]</c> (a component) or
/// <c>[DeriveSaveSerializable]</c> (a value type).
/// </summary>
[Generator]
[SuppressMessage("MicrosoftCodeAnalysisDesign", "RS1032:Define diagnostic message correctly")]
internal sealed class DeriveSavableComponentGenerator : IIncrementalGenerator
{
    private const string Database = "global::ReadyM.Api.Saves.Database";

    private static readonly DiagnosticDescriptor UnmappedField = new(
        id: "DSC002",
        title: "Saved field has no column",
        messageFormat: "Field '{0}' of '{1}' has type '{2}', which maps to no column: {3}.",
        category: "Generator",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    private static readonly DiagnosticDescriptor SharedColumn = new(
        id: "DSC003",
        title: "Two saved fields on one column",
        messageFormat: "Fields '{0}' and '{1}' of '{2}' both map to column '{3}'.",
        category: "Generator",
        defaultSeverity: DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var codeProvider = context.SyntaxProvider.CreateSyntaxProvider(Predicate, Transform);

        context.RegisterSourceOutput(codeProvider, (spc, result) =>
        {
            foreach (var diagnostic in result.Diagnostics)
                spc.ReportDiagnostic(diagnostic);

            if (result.Exception is not null)
            {
                spc.ReportDiagnostic(Diagnostic.Create(
                    new DiagnosticDescriptor(
                        id: "DSC001",
                        title: $"{nameof(DeriveSavableComponentGenerator)} generator failed",
                        messageFormat: "Save serializer generation failed: {0}",
                        category: "Generator",
                        defaultSeverity: DiagnosticSeverity.Error,
                        isEnabledByDefault: true),
                    Location.None,
                    string.Join("\\n", result.Exception.ToString().Split(["\r\n", "\r", "\n"], StringSplitOptions.None))));

                return;
            }

            if (string.IsNullOrEmpty(result.GenName))
                return;

            spc.AddSource($"{result.GenName}.Save.g.cs", result.GenCode);
        });
    }

    private bool Predicate(SyntaxNode syntaxNode, CancellationToken ct)
    {
        if (ct.IsCancellationRequested)
            return false;

        if (syntaxNode is not StructDeclarationSyntax { AttributeLists.Count: > 0 } structDecl)
            return false;

        return structDecl.AttributeLists
            .SelectMany(static x => x.Attributes)
            .Any(x => x.Name is IdentifierNameSyntax
            {
                Identifier.Text: "DeriveSavableComponent" or "DeriveSavableComponentAttribute"
                              or "DeriveSaveSerializable" or "DeriveSaveSerializableAttribute"
            });
    }

    private TransformResult Transform(GeneratorSyntaxContext context, CancellationToken ct)
    {
        var diagnostics = new List<Diagnostic>();
        try
        {
            if (ct.IsCancellationRequested)
                return TransformResult.Cancelled;

            var symbol = DeriveUtils.GetTargetSymbol(context, ct);
            var model = DeriveComponentUtils.GetTargetModel(false, symbol, context);
            var isComponent = AttributeUtils.HasAttribute(symbol, "DeriveSavableComponentAttribute");
            var code = GenerateSavableComponent(model, isComponent, diagnostics);
            var name = DeriveUtils.GetGeneratedFileName(symbol);

            return TransformResult.Success(name, code, diagnostics.ToArray());
        }
        catch (Exception ex)
        {
            // The field diagnostics found before the failure still name what is wrong.
            return TransformResult.FatalError(ex, diagnostics.ToArray());
        }
    }

    private string GenerateSavableComponent(DeriveTargetModel model, bool isComponent, List<Diagnostic> diagnostics)
    {
        var info = model.Source;
        var contract = isComponent ? "ISavableComponent" : "ISaveSerializable";

        var sb = new StringBuilder();
        var moduleState = new CSharpModuleState();
        var classState = new CSharpClassState(moduleState);
        moduleState.AddUsing("ReadyM.Api.Saves");
        moduleState.AddUsing("ReadyM.Api.Extensions");

        sb.Append($$"""
namespace {{info.Namespace}};

partial struct {{info.Name}} : {{contract}}
{

""");

        if (isComponent)
        {
            sb.AppendLine($$"""
    /// <exclude />
    [global::System.ComponentModel.EditorBrowsable(global::System.ComponentModel.EditorBrowsableState.Never)]
    public readonly string SaveName => "{{ResolveSaveName(info.Symbol)}}";
    /// <exclude />
    [global::System.ComponentModel.EditorBrowsable(global::System.ComponentModel.EditorBrowsableState.Never)]
    public readonly ushort SaveVersion => {{ResolveSaveVersion(info.Symbol)}};

""");
        }

        if (isComponent)
        {
            var plans = PlanColumns(model, diagnostics);
            EmitSaveTable(sb, ResolveSaveName(info.Symbol), plans);
            EmitWriteRow(sb, plans, classState);
            EmitReadRow(sb, plans, classState);
        }

        EmitWriteSave(sb, model, classState);
        EmitReadSave(sb, model, classState);

        sb.AppendLine("""
}
""");

        var usingSb = new StringBuilder();
        usingSb.Append("""
// <auto-generated/>
#nullable enable

""");

        foreach (var ns in moduleState.Usings.Distinct().OrderBy(static x => x, StringComparer.Ordinal))
        {
            usingSb.AppendLine($"using {ns};");
        }

        sb.Insert(0, usingSb.ToString());

        sb.AppendLine("""

#nullable disable
""");

        return sb.ToString();
    }

    private void EmitWriteSave(StringBuilder sb, DeriveTargetModel model, CSharpClassState classState)
    {
        sb.AppendLine("""
    /// <exclude />
    [global::System.ComponentModel.EditorBrowsable(global::System.ComponentModel.EditorBrowsableState.Never)]
    public void WriteSave(ISaveWriter writer, ISaveWriteContext context)
    {
        writer.BeginObject();
""");

        var methodState = new CSharpMethodState(classState);
        foreach (var member in model.Members)
        {
            if (!ShouldSerialize(member))
                continue;

            var context = new CSharpEmitSerializeContext(
                new CSharpEmitState(sb, methodState),
                CSharpFieldSupportRegistry.EmitSerializeVisitor,
                CSharpFieldSupportRegistry.SaveCodec);
            context.State.ResetIndent("        ");
            context.AppendLine($"writer.Name(\"{SaveKey(member.Source.Name)}\");");
            context.EmitSerializeVar(member.Source.Name, member.Source.Type);
        }

        sb.AppendLine("""
        writer.EndObject();
    }

""");
    }

    private void EmitReadSave(StringBuilder sb, DeriveTargetModel model, CSharpClassState classState)
    {
        sb.AppendLine("""
    /// <exclude />
    [global::System.ComponentModel.EditorBrowsable(global::System.ComponentModel.EditorBrowsableState.Never)]
    public void ReadSave(ISaveReader reader, ISaveLoadContext context)
    {
        reader.BeginObject();
""");

        var methodState = new CSharpMethodState(classState);
        foreach (var member in model.Members)
        {
            if (!ShouldSerialize(member))
                continue;

            var context = new CSharpEmitDeserializeContext(
                new CSharpEmitState(sb, methodState),
                CSharpFieldSupportRegistry.EmitDeserializeVisitor,
                CSharpFieldSupportRegistry.SaveCodec);
            context.State.ResetIndent("        ");

            context.AppendLine($"if (reader.TryName(\"{SaveKey(member.Source.Name)}\"))");
            using (context.WithCodeBlock())
            {
                context.EmitDeserializeVar(member.Source.Name, member.Source.Type);
            }
        }

        sb.AppendLine("""
        reader.EndObject();
    }
""");
    }

    // One plan per saved field; a field with none, or two fields on one column, is an error at the field.
    private static List<SaveColumnPlan> PlanColumns(DeriveTargetModel model, List<Diagnostic> diagnostics)
    {
        var plans = new List<SaveColumnPlan>();
        var owners = new Dictionary<string, string>(StringComparer.Ordinal) { [DatabaseNameHelper.EntityIdColumn] = "entity_id (the key)" };
        foreach (var member in model.Members.Where(ShouldSerialize))
        {
            var type = member.Source.Type;
            var map = SaveColumnRegistry.Visitor.TryGetImpl(type, false, out var mapping)
                ? mapping.Map(type, SaveKey(member.Source.Name))
                : SaveColumnMap.Refused(SaveColumnRegistry.NoMappingReason);
            if (map.Refusal is { } reason)
            {
                diagnostics.Add(Diagnostic.Create(UnmappedField, member.Source.Symbol.Locations.FirstOrDefault(),
                    member.Source.Name, model.Source.Name, type.ToDisplayString(), reason));
                continue;
            }

            foreach (var column in map.Columns)
            {
                if (owners.TryGetValue(column.Name, out var owner))
                {
                    diagnostics.Add(Diagnostic.Create(SharedColumn, member.Source.Symbol.Locations.FirstOrDefault(),
                        owner, member.Source.Name, model.Source.Name, column.Name));
                    continue;
                }
                owners.Add(column.Name, member.Source.Name);
            }
            plans.Add(new SaveColumnPlan(member, mapping!, map.Columns));
        }

        return plans;
    }

    private static void EmitSaveTable(StringBuilder sb, string saveName, List<SaveColumnPlan> plans)
    {
        var values = plans.SelectMany(p => p.Columns)
            .Select(c => $"new(\"{c.Name}\", {Database}.SaveColumnType.{c.Type}, {(c.Nullable ? "true" : "false")})");
        sb.AppendLine($$"""
    private static readonly {{Database}}.TableDescriptor SaveTableDescriptor = new(
        "{{DatabaseNameHelper.ComponentTable(saveName)}}",
        new {{Database}}.ColumnDescriptor[] { new("{{DatabaseNameHelper.EntityIdColumn}}", {{Database}}.SaveColumnType.Int64, false) },
        new {{Database}}.ColumnDescriptor[] { {{string.Join(", ", values)}} });

    /// <exclude />
    [global::System.ComponentModel.EditorBrowsable(global::System.ComponentModel.EditorBrowsableState.Never)]
    public readonly {{Database}}.TableDescriptor SaveTable => SaveTableDescriptor;

""");
    }

    private void EmitWriteRow(StringBuilder sb, List<SaveColumnPlan> plans, CSharpClassState classState)
    {
        sb.AppendLine($$"""
    /// <exclude />
    [global::System.ComponentModel.EditorBrowsable(global::System.ComponentModel.EditorBrowsableState.Never)]
    public void WriteRow(ref {{Database}}.RowWriter row, ISaveWriteContext context)
    {
""");
        var methodState = new CSharpMethodState(classState);
        foreach (var plan in plans)
            plan.Mapping.EmitWrite(new SaveRowEmitContext(sb, methodState, plan));

        sb.AppendLine("""
    }

""");
    }

    private void EmitReadRow(StringBuilder sb, List<SaveColumnPlan> plans, CSharpClassState classState)
    {
        sb.AppendLine($$"""
    /// <exclude />
    [global::System.ComponentModel.EditorBrowsable(global::System.ComponentModel.EditorBrowsableState.Never)]
    public void ReadRow(ref {{Database}}.RowReader row, ISaveLoadContext context)
    {
""");
        var methodState = new CSharpMethodState(classState);
        foreach (var plan in plans)
            plan.Mapping.EmitRead(new SaveRowEmitContext(sb, methodState, plan));

        sb.AppendLine("""
    }

""");
    }

    private static bool ShouldSerialize(DeriveMemberModel member)
        => !IsIgnored(member);

    private static bool IsIgnored(DeriveMemberModel member)
        => AttributeUtils.HasAttribute(member.Source.Symbol, "SaveIgnoreAttribute");

    // The on-disk field key: strip a leading underscore and capitalise, so "_items" reads as "Items".
    private static string SaveKey(string fieldName)
        => fieldName.Length > 1 && fieldName[0] == '_'
            ? char.ToUpperInvariant(fieldName[1]) + fieldName.Substring(2)
            : fieldName;

    // The [SaveName] override baked at generation time, else the type name.
    private static string ResolveSaveName(ISymbol symbol)
    {
        var attr = symbol.GetAttributes().FirstOrDefault(a =>
            a.AttributeClass?.Name is "SaveName" or "SaveNameAttribute");

        if (attr is { ConstructorArguments.Length: > 0 } && attr.ConstructorArguments[0].Value is string name && name.Length > 0)
            return name;

        return symbol.Name;
    }

    // The [SaveVersion] override baked at generation time, else 1.
    private static ushort ResolveSaveVersion(ISymbol symbol)
    {
        var attr = symbol.GetAttributes().FirstOrDefault(a =>
            a.AttributeClass?.Name is "SaveVersion" or "SaveVersionAttribute");

        if (attr is { ConstructorArguments.Length: > 0 } && attr.ConstructorArguments[0].Value is ushort version)
            return version;

        return 1;
    }

    private struct TransformResult(string genName, string genCode, Diagnostic[] diagnostics, Exception? exception)
    {
        public string GenName { get; } = genName;
        public string GenCode { get; } = genCode;
        public Diagnostic[] Diagnostics { get; } = diagnostics;
        public Exception? Exception { get; } = exception;

        public static TransformResult Success(string genName, string genCode, Diagnostic[] diagnostics)
            => new(genName, genCode, diagnostics, null);
        public static TransformResult FatalError(Exception exception, Diagnostic[] diagnostics)
            => new(string.Empty, string.Empty, diagnostics, exception);
        public static TransformResult Cancelled => new(string.Empty, string.Empty, [], null);
    }
}
