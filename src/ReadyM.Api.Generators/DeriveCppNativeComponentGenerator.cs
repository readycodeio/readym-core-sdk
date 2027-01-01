using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using Microsoft.CodeAnalysis;
using ReadyM.Api.Generators.Derive.Cpp;
using ReadyM.Api.Generators.Derive.Cpp.FieldSupport;
using static ReadyM.Api.Generators.DeriveCppUtils;

namespace ReadyM.Api.Generators;

[Generator]
internal sealed class DeriveCppNativeComponentGenerator : IIncrementalGenerator
{
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var codeProvider =
            DeriveDiscoverUtils.MarkedTypes(context, "NativeComponentAttribute")
                .Concat(DeriveDiscoverUtils.TypesMarkedByAssembly(context, "NativeComponentForAttribute", "skipCpp"))
                .WithAssemblyFieldAttributes(context)
                .Where(static x => x != null)
                .Select(Transform);

        DeriveCppFileUtils.RegisterHeaders(context, codeProvider);
    }

    private (string Name, string Code) Transform(DeriveDiscoverUtils.TargetCandidate? candidate, CancellationToken ct)
    {
        if (ct.IsCancellationRequested || candidate == null)
            return (string.Empty, string.Empty);

        var symbol = candidate.Symbol;
        DeriveTargetModel targetModel;

        if (candidate.Context != null)
        {
            targetModel = DeriveComponentUtils.GetTargetModel(
                candidate.IsExternal,
                symbol,
                candidate.Context.Value,
                candidate.FieldAttributes);
        }
        else
        {
            targetModel = DeriveComponentUtils.GetTargetModel(
                candidate.IsExternal,
                symbol,
                candidate.Attribute,
                candidate.FieldAttributes);
        }

        var code = GenerateCppFragment(targetModel);
        var genName = DeriveUtils.GetGeneratedFileName(symbol) + "GeneratedBase";

        return (genName, code);
    }

    private string GenerateCppFragment(DeriveTargetModel model)
    {
        var info = model.Source;
        var members = model.Members;
        var maskInfo = model.MaskInfo;

        if (maskInfo != null)
        {
            if (maskInfo.Bits < members.Count)
            {
                if (model.Source.EmitDirtyMask)
                {
                    maskInfo.AddError(
                        $"Too many synced fields in `{model.Source.Name}` " +
                        $"to fit in a dirty mask. Maximum supported is {maskInfo.Bits.ToString(CultureInfo.InvariantCulture)}" +
                        $", but {members.Count.ToString(CultureInfo.InvariantCulture)} were found.");
                }
                else
                {
                    maskInfo.AddError(
                        $"Too many synced members in `{model.Source.Name}` " +
                        $"to fit in the user-supplied _dirtyMask. Maximum supported is {maskInfo.Bits.ToString(CultureInfo.InvariantCulture)}" +
                        $", but {members.Count.ToString(CultureInfo.InvariantCulture)} were found.");
                }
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
        var moduleState = new CppModuleState();

        moduleState.AddIncludeList([
            ("Interop/Vector3.h", false),
            ("Interop/Vector4.h", false),
            ("Native/Container/NativeString.h", false),
            ("Native/Container/NativeStringHash.h", false),
            ("Native/Container/NativeDictionary.h", false),
            ("Native/Container/IntHash.h", false),
            ("Native/Container/NativeList.h", false),
            ("ECS/Values/RawEntity.h", false),
        ]);
        AddMemberIncludes(moduleState, members);

        var hasAssign = HasAssignComponent(sb, model, moduleState);
        var hasCreate = HasCreate(sb, model, moduleState);
        var hasDispose = HasDispose(sb, model, moduleState);

        sb.AppendLine($$"""

    struct {{model.Source.Name}};

    struct {{model.Source.Name}}GeneratedBase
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

        sb.AppendLine("""
    public:
""");

        foreach (var member in members)
        {
            EmitDirtyMethods(sb, member, model, moduleState);
            EmitAccessorMethods(sb, member, model, moduleState, true);
        }

        EmitDirtyMaskAccessMethods(sb, model);

        if (hasAssign)
        {
            EmitAssign(sb, model, moduleState);
        }

        if (hasCreate)
        {
            EmitCreate(sb, model, moduleState);
        }

        if (hasDispose)
        {
            EmitDispose(sb, model, moduleState);
        }

        sb.AppendLine("""
    protected:
""");

        EmitDirtyMask(sb, model);

        foreach (var member in members)
        {
            EmitBackingField(sb, member, model, moduleState);
        }

        sb.AppendLine("""
    private:
""");

        foreach (var member in members)
        {
            EmitAccessorMethods(sb, member, model, moduleState, false);
        }

        sb.AppendLine("""
    protected:
""");
        if (info.EmitBindDelete)
        {
            EmitNativeEntityDeleteImpl(sb, model);
        }

        sb.AppendLine($$"""

    }; // struct {{model.Source.Name}}GeneratedBase

""");

        return Header(model.Source.Symbol, moduleState, sb.ToString());
    }

    private void EmitDirtyMethods(
        StringBuilder sb,
        DeriveMemberModel member,
        DeriveTargetModel model,
        CppModuleState moduleState)
    {
        if (model.MaskInfo == null)
            return;

        var impl = GetEmitFieldSupportImpl(member, true);
        var context = CreateEmitContext(sb, member, model, moduleState);

        context.State.ResetIndent("        ");
        impl.EmitDirtyMethods(member.Source.Type, context);
    }

    private void EmitAccessorMethods(
        StringBuilder sb,
        DeriveMemberModel member,
        DeriveTargetModel model,
        CppModuleState moduleState,
        bool emitPublic)
    {
        var impl = GetEmitFieldSupportImpl(member, true);
        var context = CreateEmitContext(sb, member, model, moduleState);

        context.State.ResetIndent("        ");
        impl.EmitAccessorMethods(member.Source.Type, context, emitPublic);
    }

    private void EmitAssign(
        StringBuilder sb,
        DeriveTargetModel model,
        CppModuleState moduleState)
    {
        sb.AppendLine($$"""

        void Assign(const {{model.Source.Name}}GeneratedBase& value)
        {
""");

        foreach (var member in model.Members)
        {
            var impl = GetEmitFieldSupportImpl(member, true);
            var context = CreateEmitContext(sb, member, model, moduleState);

            context.State.ResetIndent("            ");
            impl.EmitAssignComponentBody(member.Source.Type, context);
        }

        sb.AppendLine("""
        }
""");
    }

    private bool HasAssignComponent(
        StringBuilder sb,
        DeriveTargetModel model,
        CppModuleState moduleState)
    {
        var result = true;
        foreach (var member in model.Members)
        {
            var impl = GetEmitFieldSupportImpl(member, true);
            var context = CreateEmitContext(sb, member, model, moduleState);

            result = result && impl.HasAssignComponent(member.Source.Type, context);
        }

        return result;
    }

    private bool HasCreate(
        StringBuilder sb,
        DeriveTargetModel model,
        CppModuleState moduleState)
    {
        var result = false;
        foreach (var member in model.Members)
        {
            var impl = GetEmitFieldSupportImpl(member, true);
            var context = CreateEmitContext(sb, member, model, moduleState);

            result = result || impl.HasCreate(member.Source.Type, context);
        }

        return result;
    }

    private void EmitCreate(
        StringBuilder sb,
        DeriveTargetModel model,
        CppModuleState moduleState)
    {
            sb.AppendLine("""
        void TryCreate(ReadyM::Native::LowLevel::AllocatorKind allocatorKind)
        {
""");

            foreach (var member in model.Members)
            {
                var impl = GetEmitFieldSupportImpl(member, true);
                var context = CreateEmitContext(sb, member, model, moduleState);

                context.State.ResetIndent("            ");
                impl.EmitTryCreateBody(member.Source.Type, context);
            }

            sb.AppendLine("""
        }

""");
    }

    private bool HasDispose(
        StringBuilder sb,
        DeriveTargetModel model,
        CppModuleState moduleState)
    {
        var result = false;
        foreach (var member in model.Members)
        {
            var impl = GetEmitFieldSupportImpl(member, true);
            var context = CreateEmitContext(sb, member, model, moduleState);

            result = result || impl.HasDispose(member.Source.Type, context);
        }

        return result;
    }

    private void EmitDispose(
        StringBuilder sb,
        DeriveTargetModel model,
        CppModuleState moduleState)
    {
            sb.AppendLine("""
        void Dispose()
        {
""");

            foreach (var member in model.Members)
            {
                var impl = GetEmitFieldSupportImpl(member, true);
                var context = CreateEmitContext(sb, member, model, moduleState);

                context.State.ResetIndent("            ");
                impl.EmitDisposeBody(member.Source.Type, context);
            }

            sb.AppendLine("""
        }

""");
    }

    private void EmitDirtyMaskAccessMethods(StringBuilder sb, DeriveTargetModel model)
    {
        if (model.MaskInfo == null)
            return;

        var maskType = CppTypeName(model.MaskInfo.Type);
        var allFields = model.Members.Aggregate(0UL, (mask, member) => mask | (1UL << member.MaskIndex));
        var allFieldsLiteral = "0x" + allFields.ToString("X", CultureInfo.InvariantCulture) + "ULL";

        sb.AppendLine($$"""
    public:
        void ClearDirty()
        {
            _dirtyMask = 0;
        }

        bool IsDirty()
        {
            return _dirtyMask != 0;
        }

    public:
        void ClearApiFlag()
        {
            _apiMask = 0;
        }

        void ClearApiFlag(int field)
        {
            _apiMask = static_cast<{{maskType}}>(_apiMask & ~(static_cast<{{maskType}}>(1) << field));
        }

        bool ChangedFromApi() const
        {
            return _apiMask != 0;
        }

        void MarkChangedFromApi()
        {
            _apiMask = _dirtyMask;
        }

        void MarkAllChangedFromApi()
        {
            _apiMask = static_cast<{{maskType}}>({{allFieldsLiteral}});
        }

""");
    }

    private void EmitDirtyMask(StringBuilder sb, DeriveTargetModel model)
    {
        var maskInfo = model.MaskInfo;
        if (maskInfo == null)
            return;

        if (model.Source.EmitDirtyMask)
        {
            sb.AppendLine($"""
        {CppTypeName(maskInfo.Type)} _dirtyMask = 0;
        {CppTypeName(maskInfo.Type)} _apiMask = 0;

""");
        }
        else
        {
            sb.AppendLine($"""
        {CppTypeName(maskInfo.Type)} _dirtyMask = 0; // NOTE: Respecting the user-defined dirty mask size.
        {CppTypeName(maskInfo.Type)} _apiMask = 0; // NOTE: Respecting the user-defined dirty mask size.

""");
        }
    }

    private void EmitNativeEntityDeleteImpl(StringBuilder sb, DeriveTargetModel model)
    {
        sb.AppendLine($$"""
        class NativeEntityDeleteImplGeneratedBase
        {
        public:
            struct NativeBinding
            {
                void* Target = nullptr;
                void (*OnEntityDeleteHandler)(
                    void* target,
                    Friflo::Engine::ECS::RawEntity entity,
                    {{model.Source.Name}}* comp) = nullptr;

                [[nodiscard]] bool IsValid() const
                {
                    return Target != nullptr && OnEntityDeleteHandler != nullptr;
                }
            };
            
            NativeEntityDeleteImplGeneratedBase() = default;
            NativeEntityDeleteImplGeneratedBase(const NativeEntityDeleteImplGeneratedBase&) = delete;
            NativeEntityDeleteImplGeneratedBase(NativeEntityDeleteImplGeneratedBase&&) = delete;
            NativeEntityDeleteImplGeneratedBase& operator=(const NativeEntityDeleteImplGeneratedBase&) = delete;
            NativeEntityDeleteImplGeneratedBase& operator=(NativeEntityDeleteImplGeneratedBase&&) = delete;
            virtual ~NativeEntityDeleteImplGeneratedBase() = default;
            
            NativeBinding GetNativeBinding()
            {
                return NativeBinding
                {
                    .Target = this,
                    .OnEntityDeleteHandler = [](
                        void* target,
                        Friflo::Engine::ECS::RawEntity entity,
                        {{model.Source.Name}}* comp)
                    {
                        static_cast<NativeEntityDeleteImplGeneratedBase*>(target)->HandleEntityDelete(entity, *comp);
                    }
                };
            }

        protected:
            virtual void HandleEntityDelete(Friflo::Engine::ECS::RawEntity entity, {{model.Source.Name}}& comp) = 0;
        };
""");
    }

    private static bool HasGetEmitFieldSupportImpl(DeriveMemberModel member, bool fallback)
        => CppFieldSupportRegistry.FieldTypeSupportVisitor.TryGetImpl(member, fallback, out _);

    private static ICppFieldTypeSupportImpl GetEmitFieldSupportImpl(DeriveMemberModel member, bool fallback)
        => CppFieldSupportRegistry.FieldTypeSupportVisitor.GetImpl(member, fallback);

    private static CppEmitFieldSupportContext CreateEmitContext(StringBuilder sb, DeriveMemberModel member, DeriveTargetModel model, CppModuleState moduleState)
        => CppFieldSupportRegistry.CreateEmitFieldSupportContext(sb, member, model, moduleState);
}
