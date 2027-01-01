using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using ReadyM.Api.Generators.Derive.CSharp;
using ReadyM.Api.Generators.Derive.CSharp.ConflictResolution;
using ReadyM.Api.Generators.Derive.CSharp.FieldSupport;
using ReadyM.Api.Generators.Derive.CSharp.Serialization;
using ReadyM.Api.Generators.Derive.CSharp.Serialization.Network;
using static ReadyM.Api.Generators.DeriveCSharpUtils;

namespace ReadyM.Api.Generators;

/// <summary>
/// Emits a component that replicates: the dirty and api masks, the change component, the
/// accessors that mark a field changed, and the serialization either side of the wire.
/// </summary>
/// <remarks>
/// Lifted out of <c>DeriveINetworkedComponentGenerator</c> so the archetype and mixin generators
/// can reach it too. Generators cannot chain, so a generated component cannot be handed to another
/// generator to finish: every entry point has to emit the whole thing from here.
///
/// Replicated is the SDK's word for the concept. INetworkedComponent is the runtime contract it
/// compiles down to, and that name is unchanged.
/// </remarks>
internal static class ReplicatedComponentEmitter
{
    /// <summary>A policy is the contract naming who may write the component, or null to leave it unsaid.</summary>
    internal static string Emit(DeriveTargetModel model, string? policy = null)
    {
        var info = model.Source;
        var members = model.Members;

        if (model.MaskInfo.Bits < members.Count)
        {
            if (model.Source.EmitDirtyMask)
            {
                model.MaskInfo.AddError(
                    $"Too many synced fields in `{model.Source.Name}` " +
                    $"to fit in a dirty mask. Maximum supported is {model.MaskInfo.Bits.ToString(CultureInfo.InvariantCulture)}" +
                    $", but {members.Count.ToString(CultureInfo.InvariantCulture)} were found.");
            }
            else
            {
                model.MaskInfo.AddError(
                    $"Too many synced members in `{model.Source.Name}` " +
                    $"to fit in the user-supplied _dirtyMask. Maximum supported is {model.MaskInfo.Bits.ToString(CultureInfo.InvariantCulture)}" +
                    $", but {members.Count.ToString(CultureInfo.InvariantCulture)} were found.");
            }
        }

        foreach (var member in members)
        {
            if (!HasGetEmitFieldSupportImpl(member, false))
            {
                member.Source.AddError($"Unsupported type '{member.Source.Type.ToDisplayString()}' for networked member '{member.Source.Name}'.");
            }
        }

        var sb = new StringBuilder();
        var moduleState = new CSharpModuleState();
        var classState = new CSharpClassState(moduleState);

        AddDefaultUsings(moduleState);

        var hasDispose = HasDispose(sb, model, classState);
        var interned = members.Any(m => m.Interned && IsInternable(m.Source.Type));

        var contracts = "INetworkedComponent"
            + (policy is null ? string.Empty : ", " + policy)
            + (hasDispose ? ", IDisposable" : string.Empty)
            + (interned ? ", global::ReadyM.Api.Multiplayer.Interning.IInternedComponent" : string.Empty);

        sb.Append($$"""
namespace {{info.Namespace}};

partial {{info.Keyword}} {{info.Name}} : {{contracts}}
{

""");

        if (info.HasErrors)
        {
            foreach (var error in info.Errors)
            {
                sb.AppendLine($"""
    #error {error}
""");
            }

            sb.AppendLine();
        }

        EmitChangeComponent(sb, model);

        EmitDirtyMask(sb, model);

        foreach (var member in members)
        {
            if (member.Source.ReadOnly)
                sb.AppendLine($"""
    #error Field {member.Source.Name} cannot be read-only
""");

            if (member.Interned && !IsInternable(member.Source.Type))
                sb.AppendLine($"""
    #error Field {member.Source.Name}: [Interned] only applies to NativeString256 and NativeList<NativeString256>
""");

            foreach (var problem in QuantizationProblems(member))
                sb.AppendLine($"""
    #error Field {member.Source.Name}: {problem}
""");

            if (member.Source.Type.ContainingNamespace is { } ns)
            {
                moduleState.AddUsing(ns.ToDisplayString());
            }

            EmitDirtyMethods(sb, member, model, classState);
            EmitAccessorMethods(sb, member, model, classState);
            EmitNotifyChangesMethods(sb, member, model, classState);
        }

        EmitFieldEnums(sb, model, classState);
        EmitApiFlagHelpers(sb, model);

        EmitSerialize(sb, model, classState);
        EmitDeserialize(sb, model, classState);
        EmitWriteDelta(sb, model, classState);
        EmitReadDelta(sb, model, classState);

        var maskType = model.MaskInfo!.Type.Name;

        sb.AppendLine($"""
    /// <exclude />
    [global::System.ComponentModel.EditorBrowsable(global::System.ComponentModel.EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void ClearDirty() => _dirtyMask = 0;
    
    /// <exclude />
    [global::System.ComponentModel.EditorBrowsable(global::System.ComponentModel.EditorBrowsableState.Never)]
    public bool IsDirty => _dirtyMask != 0;
    /// <exclude />
    [global::System.ComponentModel.EditorBrowsable(global::System.ComponentModel.EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void ClearDirty(int field) => _dirtyMask = ({maskType})(_dirtyMask & ~(({maskType})1 << field));
""");

        EmitAssign(sb, model, classState);

        if (hasDispose)
        {
            EmitDispose(sb, model, classState);
        }

        if (classState.Members.Count > 0)
        {
            foreach (var generatedMember in classState.Members)
            {
                if (generatedMember.IsThreadStatic)
                {
                    sb.AppendLine("""
    [ThreadStatic]
""");
                }

                var modifier = generatedMember.IsStatic ? "static " : " ";
                var memberType = FullyQualifiedTypeName(generatedMember.MemberType);

                sb.AppendLine($"""
    private {modifier}{memberType} {generatedMember.MemberName};
""");
            }
        }

        sb.AppendLine("""
}

#nullable disable
""");

        // NOTE: Emitting beginning of the file here so that all usings added during generation are added.
        var usingSb = new StringBuilder();
        usingSb.Append("""
// <auto-generated/>
#nullable enable

""");

        EmitUsings(usingSb, moduleState);

        sb.Insert(0, usingSb.ToString());

        return sb.ToString();
    }

    private static void AddDefaultUsings(CSharpModuleState moduleState)
    {
        moduleState.AddUsingList([
            "System",
            "System.Numerics",
            "System.Runtime.CompilerServices",
            "LiteNetLib.Utils",
            "ReadyM.Api.Generators",
            "ReadyM.Api.Multiplayer",
            "ReadyM.Api.Mapping.Data",
            "ReadyM.Api.Multiplayer.Extensions",
            "ReadyM.Api.Multiplayer.ECS.Components",
            "ReadyM.Api.Multiplayer.Serialization"
        ]);
    }

    private static void EmitUsings(StringBuilder sb, CSharpModuleState moduleState)
    {
        var usings = moduleState.Usings.Distinct().ToList();
        usings.Sort();

        foreach (var ns in usings)
        {
            sb.AppendLine($"""
using {ns};
""");
        }
    }

    private static void EmitChangeComponent(StringBuilder sb, DeriveTargetModel model)
    {
        sb.AppendLine($$"""

    /// <exclude />
    [global::System.ComponentModel.EditorBrowsable(global::System.ComponentModel.EditorBrowsableState.Never)]
    [global::Friflo.Engine.ECS.ComponentKey("{{model.Source.Name}}.ChangeComponent")]
    public struct ChangeComponent : global::Friflo.Engine.ECS.IComponent
    {
""");

        foreach (var member in model.Members)
        {
            sb.AppendLine($"""
        public uint {member.GeneratedPropertyName}LastChanged;
""");
        }

        sb.AppendLine("""
    }
    
    /// <exclude />
    [global::System.ComponentModel.EditorBrowsable(global::System.ComponentModel.EditorBrowsableState.Never)]
    public System.Type GetChangeComponent()
        => typeof(ChangeComponent);
    
""");
    }

    private static void EmitDirtyMask(StringBuilder sb, DeriveTargetModel model)
    {
        var mask = model.MaskInfo;

        if (model.Source.EmitDirtyMask)
        {
            sb.AppendLine($"""
    private {FullyQualifiedTypeName(mask.Type)} _dirtyMask;
    private {FullyQualifiedTypeName(mask.Type)} _apiMask;

""");
        }

        if (mask.HasErrors)
        {
            foreach (var error in mask.Errors)
            {
                sb.AppendLine($"""
    #error {error}

""");
            }
        }
    }

    private static void EmitDirtyMethods(
        StringBuilder sb,
        DeriveMemberModel member,
        DeriveTargetModel model,
        CSharpClassState classState)
    {
        var impl = GetEmitFieldSupportImpl(member, true);
        var context = CreateEmitContext(sb, member, model, classState);

        context.State.ResetIndent("    ");
        impl.EmitDirtyMethods(member.Source.Type, context);
    }

    private static void EmitAccessorMethods(
        StringBuilder sb,
        DeriveMemberModel member,
        DeriveTargetModel model,
        CSharpClassState classState)
    {
        if (member.Source.HasErrors)
        {
            foreach (var error in member.Source.Errors)
            {
                sb.AppendLine($"""
    #error {error}

""");
            }
        }

        var impl = GetEmitFieldSupportImpl(member, true);
        var context = CreateEmitContext(sb, member, model, classState);

        context.State.ResetIndent("    ");
        impl.EmitAccessorMethods(member.Source.Type, context);
    }

    private static void EmitNotifyChangesMethods(
        StringBuilder sb,
        DeriveMemberModel member,
        DeriveTargetModel model,
        CSharpClassState classState)
    {
        var impl = GetEmitFieldSupportImpl(member, true);
        var context = CreateEmitContext(sb, member, model, classState);

        context.State.ResetIndent("    ");
        impl.EmitNotifyChangesMethods(member.Source.Type, context);
    }

    private static void EmitFieldEnums(
        StringBuilder sb,
        DeriveTargetModel model,
        CSharpClassState classState)
    {
        sb.AppendLine("""
    /// <exclude />
    [global::System.ComponentModel.EditorBrowsable(global::System.ComponentModel.EditorBrowsableState.Never)]
    public static class Fields
    {
""");
        foreach (var member in model.Members)
        {
            var impl = GetEmitFieldSupportImpl(member, true);
            var context = CreateEmitContext(sb, member, model, classState);
            context.State.ResetIndent("        ");
            impl.EmitFieldEnum(member.Source.Type, context);
        }

        sb.AppendLine("""
    }

""");
    }

    private static void EmitApiFlagHelpers(StringBuilder sb, DeriveTargetModel model)
    {
        var allFields = model.Members.Aggregate(0UL, (mask, member) => mask | (1UL << member.MaskIndex));
        var allFieldsLiteral = "0x" + allFields.ToString("X", CultureInfo.InvariantCulture) + "UL";
        var maskType = model.MaskInfo!.Type.Name;

        sb.AppendLine($"""
    /// <exclude />
    [global::System.ComponentModel.EditorBrowsable(global::System.ComponentModel.EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void ClearApiFlag() => _apiMask = 0;
    /// <exclude />
    [global::System.ComponentModel.EditorBrowsable(global::System.ComponentModel.EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void ClearApiFlag(int field) => _apiMask = ({maskType})(_apiMask & ~(({maskType})1 << field));
    /// <exclude />
    [global::System.ComponentModel.EditorBrowsable(global::System.ComponentModel.EditorBrowsableState.Never)]
    public readonly bool ChangedFromApi => _apiMask != 0;
    /// <exclude />
    [global::System.ComponentModel.EditorBrowsable(global::System.ComponentModel.EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void MarkChangedFromApi() => _apiMask = _dirtyMask;
    /// <exclude />
    [global::System.ComponentModel.EditorBrowsable(global::System.ComponentModel.EditorBrowsableState.Never)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void MarkAllChangedFromApi() => _apiMask = unchecked(({maskType}){allFieldsLiteral});

""");
    }

    private static void EmitSerialize(
        StringBuilder sb,
        DeriveTargetModel model,
        CSharpClassState classState)
    {
        sb.AppendLine("""
    public void WriteNetwork(NetDataWriter writer, in NetworkSerializationContext context)
    {
""");

        var methodContext = new CSharpMethodState(classState);
        foreach (var member in model.Members)
        {
            var impl = GetEmitFieldSupportImpl(member, true);
            var context = CreateEmitContext(sb, member, model, methodContext);

            context.State.ResetIndent("        ");
            impl.EmitSerializeBody(member.Source.Type, context);
        }

        sb.AppendLine("""
    }

""");
    }

    private static void EmitDeserialize(
        StringBuilder sb,
        DeriveTargetModel model,
        CSharpClassState classState)
    {
        sb.AppendLine("""
    public bool TryReadNetwork(NetDataReader reader, in NetworkSerializationContext context)
    {
        var ok = true;
""");

        EmitReadBody(sb, model, classState, delta: false, resolveConflicts: false);

        sb.AppendLine("""
    }

    /// <exclude />
    [global::System.ComponentModel.EditorBrowsable(global::System.ComponentModel.EditorBrowsableState.Never)]
    public bool TryReadNetworkTracking(NetDataReader reader, in NetworkSerializationContext context, int id)
    {
        var ok = true;
""");

        EmitReadBody(sb, model, classState, delta: false, resolveConflicts: true);

        sb.AppendLine("""
    }

""");
    }

    // Every field is read before the first is assigned, so a broken message changes nothing
    private static void EmitReadBody(
        StringBuilder sb,
        DeriveTargetModel model,
        CSharpClassState classState,
        bool delta,
        bool resolveConflicts)
    {
        var methodContext = new CSharpMethodState(classState);
        var targets = new string[model.Members.Count];
        for (var i = 0; i < targets.Length; i++)
        {
            var member = model.Members[i];
            var impl = GetEmitFieldSupportImpl(member, true);
            var context = CreateReadContext(sb, member, model, methodContext);

            targets[i] = impl.EmitDeserializeTarget(member.Source.Type, context);
            if (delta)
                impl.EmitReadDeltaBody(member.Source.Type, context, targets[i]);
            else
                impl.EmitDeserializeBody(member.Source.Type, context, targets[i]);
        }

        sb.AppendLine("""
        if (!ok)
            return false;

""");

        for (var i = 0; i < targets.Length; i++)
        {
            var member = model.Members[i];
            var impl = GetEmitFieldSupportImpl(member, true);
            var context = CreateReadContext(sb, member, model, methodContext);

            if (delta)
                impl.EmitAssignReadDeltaBody(member.Source.Type, context, targets[i], resolveConflicts);
            else
                impl.EmitAssignReadBody(member.Source.Type, context, targets[i], resolveConflicts);
        }

        sb.AppendLine("""
        return true;
""");
    }

    private static CSharpEmitFieldSupportContext CreateReadContext(
        StringBuilder sb,
        DeriveMemberModel member,
        DeriveTargetModel model,
        CSharpMethodState methodState)
    {
        var context = CreateEmitContext(sb, member, model, methodState);
        context.SetCurrentMaskVarName("mask");
        context.State.ResetIndent("        ");
        return context;
    }

    private static void EmitWriteDelta(
        StringBuilder sb,
        DeriveTargetModel model,
        CSharpClassState classState)
    {
        sb.AppendLine("""
    /// <exclude />
    [global::System.ComponentModel.EditorBrowsable(global::System.ComponentModel.EditorBrowsableState.Never)]
    public void WriteDelta(NetDataWriter writer, in NetworkSerializationContext context)
    {
        var mask = _dirtyMask;
        writer.Put(mask);
""");

        var methodContext = new CSharpMethodState(classState);
        foreach (var member in model.Members)
        {
            var impl = GetEmitFieldSupportImpl(member, true);
            var context = CreateEmitContext(sb, member, model, methodContext);

            context.State.ResetIndent("        ");
            impl.EmitWriteDeltaBody(member.Source.Type, context);
        }

        sb.AppendLine("""
    }

""");
    }

    private static void EmitReadDelta(
        StringBuilder sb,
        DeriveTargetModel model,
        CSharpClassState classState)
    {
        var readMask = "Try" + GetDeserializationMethod(model.MaskInfo.Type);

        sb.AppendLine($$"""
    /// <exclude />
    [global::System.ComponentModel.EditorBrowsable(global::System.ComponentModel.EditorBrowsableState.Never)]
    public bool TryReadDelta(NetDataReader reader, in NetworkSerializationContext context)
    {
        var ok = reader.{{readMask}}(out var mask);
""");

        EmitReadBody(sb, model, classState, delta: true, resolveConflicts: false);

        sb.AppendLine($$"""
    }

    /// <exclude />
    [global::System.ComponentModel.EditorBrowsable(global::System.ComponentModel.EditorBrowsableState.Never)]
    public bool TryReadDeltaTracking(NetDataReader reader, in NetworkSerializationContext context, int id)
    {
        var ok = reader.{{readMask}}(out var mask);
""");

        EmitReadBody(sb, model, classState, delta: true, resolveConflicts: true);

        sb.AppendLine("""
    }

""");
    }

    private static bool HasDispose(
        StringBuilder sb,
        DeriveTargetModel model,
        CSharpClassState classState)
    {
        var result = false;
        var methodContext = new CSharpMethodState(classState);
        foreach (var member in model.Members)
        {
            var impl = GetEmitFieldSupportImpl(member, true);
            var context = CreateEmitContext(sb, member, model, methodContext);

            result = result || impl.HasDispose(member.Source.Type, context);
        }

        return result;
    }

    private static void EmitDispose(
        StringBuilder sb,
        DeriveTargetModel model,
        CSharpClassState classState)
    {
        sb.AppendLine("""
    /// <exclude />
    [global::System.ComponentModel.EditorBrowsable(global::System.ComponentModel.EditorBrowsableState.Never)]
    public void Dispose()
    {
""");

        var methodContext = new CSharpMethodState(classState);
        foreach (var member in model.Members)
        {
            var impl = GetEmitFieldSupportImpl(member, true);
            var context = CreateEmitContext(sb, member, model, methodContext);

            context.State.ResetIndent("        ");
            impl.EmitDisposeBody(member.Source.Type, context);
        }

        sb.AppendLine("""
    }

""");
    }

    private static void EmitAssign(
        StringBuilder sb,
        DeriveTargetModel model,
        CSharpClassState classState)
    {
        sb.AppendLine($$"""

    internal void Assign(in {{model.Source.QualifiedName}} value)
    {
""");

        var methodContext = new CSharpMethodState(classState);
        foreach (var member in model.Members)
        {
            var impl = GetEmitFieldSupportImpl(member, true);
            var context = CreateEmitContext(sb, member, model, methodContext);

            context.State.ResetIndent("        ");
            impl.EmitAssignComponentBody(member.Source.Type, context);
        }

        sb.AppendLine("""
    }

""");
    }

    private static string GetDeserializationMethod(ITypeSymbol type)
        => SerializationHelper.GetDeserializationMethod(type.SpecialType);

    private static bool HasGetEmitFieldSupportImpl(DeriveMemberModel member, bool fallback)
        => IsQuantized(member) || CSharpFieldSupportRegistry.FieldTypeSupportVisitor.TryGetImpl(member.Source.Type, fallback, out _);

    private static ICSharpFieldTypeSupportImpl GetEmitFieldSupportImpl(DeriveMemberModel member, bool fallback)
        => IsQuantized(member)
            ? QuantizedFieldTypeSupportImpl.Instance
            : CSharpFieldSupportRegistry.FieldTypeSupportVisitor.GetImpl(member.Source.Type, fallback);

    // A misused quantization attribute is reported as an error and the field falls back to its plain encoding
    private static bool IsQuantized(DeriveMemberModel member)
        => member.Quantization is not null && !QuantizationProblems(member).Any();

    private static IEnumerable<string> QuantizationProblems(DeriveMemberModel member)
    {
        if (member.Quantization is null)
            return [];

        if (member.QuantizationAttributeCount > 1)
            return ["use only one of [Quantize], [QuantizeAngle] and [HalfPrecision]"];

        return member.Quantization.Problems(member.Source.Type);
    }

    private static CSharpEmitFieldSupportContext CreateEmitContext(
        StringBuilder sb,
        DeriveMemberModel member,
        DeriveTargetModel model,
        CSharpClassState classState)
    {
        var methodState = new CSharpMethodState(classState);
        return CreateEmitContext(sb, member, model, methodState);
    }

    private static CSharpEmitFieldSupportContext CreateEmitContext(
        StringBuilder sb,
        DeriveMemberModel member,
        DeriveTargetModel model,
        CSharpMethodState methodState)
    {
        var emitState = new CSharpEmitState(sb, methodState);
        var context = new CSharpEmitFieldSupportContext(
            emitState,
            member,
            model,
            CSharpFieldSupportRegistry.NetworkSerializeVisitor,
            CSharpFieldSupportRegistry.NetworkDeserializeVisitor,
            CodecOf(member));
        var fieldName = member.Source.Name;
        var fieldType = member.Source.Type;
        context.State.ResetCurrent(fieldName, fieldType);

        context.SetAutoMark("global::ReadyM.Api.Multiplayer.ComponentWriteContext.Current.AutoMarkApiOnWrite");
        var changeContext = new CSharpEmitConflictSupportContext(emitState, member, model);
        changeContext.SetResolver(
            "global::ReadyM.Api.Multiplayer.ComponentWriteContext.Current.ConflictResolver",
            "global::ReadyM.Api.Multiplayer.ComponentWriteContext.Current.LastObservedTime");
        context.SetEmitConflictResolver(new DefaultEmitConflictSupportImpl(), changeContext);

        return context;
    }

    private static ICSharpSerializationCodec CodecOf(DeriveMemberModel member)
    {
        if (IsQuantized(member))
            return new QuantizedNetDataSerializationCodec(CSharpFieldSupportRegistry.NetDataCodec, member.Quantization!);

        return member.Interned && IsInternable(member.Source.Type)
            ? CSharpFieldSupportRegistry.InternedNetDataCodec
            : CSharpFieldSupportRegistry.NetDataCodec;
    }

    private const string NativeString256Name = "ReadyM.Native.Container.NativeString256";

    private static bool IsInternable(ITypeSymbol type)
        => type.ToDisplayString() == NativeString256Name
           || type is INamedTypeSymbol { IsGenericType: true } list
           && list.OriginalDefinition.ToDisplayString() == "ReadyM.Native.Container.NativeList<T>"
           && list.TypeArguments[0].ToDisplayString() == NativeString256Name;
}
