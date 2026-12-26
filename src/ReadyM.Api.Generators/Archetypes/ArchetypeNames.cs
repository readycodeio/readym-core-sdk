using Microsoft.CodeAnalysis;

namespace ReadyM.Api.Generators.Archetypes;

/// <summary>
/// The naming rules every archetype generator agrees on.
/// </summary>
/// <remarks>
/// Roslyn generators cannot see each other's output, and an archetype needs the component a mixin
/// declared elsewhere in the same compilation will get. Deriving the name from the declaration
/// rather than looking it up is what removes that dependency.
/// </remarks>
internal static class ArchetypeNames
{
    public const string Namespace = "ReadyM.SDK.Attributes";

    public const string ArchetypeAttribute = Namespace + ".ArchetypeAttribute";
    public const string MixinAttribute = Namespace + ".ArchetypeMixinAttribute";
    public const string IncludeAttribute = Namespace + ".IncludeAttribute";
    public const string IncludeArchetypeAttribute = Namespace + ".IncludeArchetypeAttribute";
    public const string ExplicitComponentAttribute = Namespace + ".ExplicitComponentAttribute";
    public const string ExplicitMemberAttribute = Namespace + ".ExplicitMemberAttribute";
    public const string ExplicitCollectionAttribute = Namespace + ".ExplicitCollectionAttribute";
    public const string ExtendsAttribute = Namespace + ".ExtendsAttribute";
    public const string IndexAttribute = Namespace + ".IndexAttribute";
    public const string PredictableAttribute = Namespace + ".PredictableAttribute";
    public const string TagAttribute = Namespace + ".TagAttribute";

    public const string EntityHandle = "global::ReadyM.SDK.Entities.EntityHandle";
    public const string ComponentSet = "global::ReadyM.SDK.Archetypes.ComponentSet";


    /// <summary>Keeps a generated type or member out of IntelliSense and the docs.</summary>
    /// <summary>
    /// A cref to a member of a shape, for a generated member to inherit its docs from. Null for a generic shape, whose
    /// type arguments a cref would have to spell out.
    /// </summary>
    public static string? DocSource(INamedTypeSymbol type, string member)
        => type.IsGenericType ? null : $"{type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)}.{member}";

    public const string Hidden = "[global::System.ComponentModel.EditorBrowsable(global::System.ComponentModel.EditorBrowsableState.Never)]";

    public const string Queryable = "global::ReadyM.SDK.Archetypes.IArchetypeQueryable";
    public const string Shape = "global::ReadyM.SDK.Archetypes.IEntityShape";
    public const string Archetype = "global::ReadyM.SDK.Archetypes.IArchetype";
    public const string Mixin = "global::ReadyM.SDK.Archetypes.IArchetypeMixin";
    public const string Component = "global::Friflo.Engine.ECS.IComponent";
    public const string ArchetypeRegistrationHelper = "global::ReadyM.SDK.Archetypes.ArchetypeRegistrationHelper";
    public const string Indexed = "global::ReadyM.SDK.Archetypes.IIndexed";
    
    /// <summary>Matched against a symbol's ToDisplayString, which carries no global:: prefix.</summary>
    public const string ScopeMarker = "ReadyM.SDK.Archetypes.IScope";
    public const string Scope = "global::ReadyM.SDK.Archetypes.Scope";
    public const string ComponentRegistrationHelper = "global::ReadyM.SDK.Archetypes.ComponentRegistrationHelper";
    public const string ReplicationRegistrationHelper = "global::ReadyM.SDK.Archetypes.ReplicationRegistrationHelper";
    public const string DependencyContainer = "global::ReadyM.Api.DI.IDependencyContainer";
    public const string Logger = "global::Microsoft.Extensions.Logging.ILogger";
    public const string EntityHandlerRegistrationHelper = "global::ReadyM.SDK.Archetypes.EntityHandlerRegistrationHelper";

    public const string WriteKind = "global::ReadyM.SDK.Entities.WriteKind";

    public const string Value = "global::ReadyM.SDK.Archetypes.Access.Value";

    public const string Collection = "global::ReadyM.SDK.Archetypes.Access.Collection";

    public const string Changes = "global::ReadyM.SDK.Attributes.Generated.ChangesAttribute";

    public const string CreateHandlerAttribute = Namespace + ".CreateHandlerAttribute";

    public const string DeleteHandlerAttribute = Namespace + ".DeleteHandlerAttribute";

    public const string ServiceAttribute = Namespace + ".ServiceAttribute";

    public const string UpdateOrderAttribute = Namespace + ".UpdateOrderAttribute";

    public const string ModEntryAttribute = Namespace + ".ModEntryAttribute";

    public const string ModConfigAttribute = Namespace + ".ModConfigAttribute";

    public const string RpcHandlersForAttribute = Namespace + ".RpcHandlersForAttribute";

    public const string NetworkedEventAttribute = Namespace + ".NetworkedEventAttribute";

    public const string EventHandlerAttribute = Namespace + ".EventHandlerAttribute";

    public const string NetworkedEventRegistrationHelper = "global::ReadyM.SDK.Events.NetworkedEventRegistrationHelper";

    public const string NetworkedEventHandlerRegistrationHelper = "global::ReadyM.SDK.Events.NetworkedEventHandlerRegistrationHelper";

    public const string Service = "global::ReadyM.SDK.Services.IService";

    public const string ServiceSwitch = "global::ReadyM.SDK.Services.ServiceSwitch";

    public const string UpdatingService = "global::ReadyM.SDK.Services.IUpdatingService";

    public const string StartedService = "global::ReadyM.SDK.Services.IStartedService";

    public const string ServiceRegistrationHelper = "global::ReadyM.SDK.Services.ServiceRegistrationHelper";

    public const string WorldSeeder = "global::ReadyM.SDK.Server.Seeding.IWorldSeeder";

    public const string DimensionSeeder = "global::ReadyM.SDK.Server.Seeding.IDimensionSeeder";

    public const string AreaSeeder = "global::ReadyM.SDK.Server.Seeding.IAreaSeeder";

    public const string CellSeeder = "global::ReadyM.SDK.Server.Seeding.ICellSeeder";

    public const string Time = "global::ReadyM.SDK.Services.UpdateTime";

    public const string HostedService = "global::ReadyM.Api.DI.IHostedService";

    public const string Disposable = "global::System.IDisposable";

    public const string ModEntry = "global::ReadyM.SDK.Mods.IModEntry";

    public const string DependencyRegistrar = "global::ReadyM.Api.DI.IDependencyRegistrar";

    public const string DependencyResolver = "global::ReadyM.Api.DI.IDependencyResolver";

    public const string ModConfigRegistry = "global::ReadyM.SDK.Mods.ModConfigRegistry";

    public const string CreateHandlerRegistration = "global::ReadyM.SDK.Archetypes.CreateHandlerRegistration";

    public const string DeleteHandlerRegistration = "global::ReadyM.SDK.Archetypes.DeleteHandlerRegistration";

    public const string EntityHandlerRegistrationMetadata = "ReadyM.SDK.Archetypes.EntityHandlerRegistration";

    public const string ShapeToken = "global::ReadyM.SDK.Archetypes.Access.Shape";
    public const string Delivery = "global::" + Namespace + ".Delivery";
    public const string IndexedComponent = "global::Friflo.Engine.ECS.IIndexedComponent";
    public const string NativeInit = "global::ReadyM.Api.ECS.Components.INativeInit";
    public const string AllocatorKind = "global::ReadyM.Native.LowLevel.AllocatorKind";
    public const string NetworkedComponent = "global::ReadyM.Api.Multiplayer.ECS.Components.INetworkedComponent";

    public const string RawEntity = "global::Friflo.Engine.ECS.RawEntity";

    public const string Entity = "global::Friflo.Engine.ECS.Entity";

    /// <summary>The class holding the GetEnumerator that puts a shape on the chunk path.</summary>
    public static string ChunkQueryOf(INamedTypeSymbol declaration) => declaration.Name + "ChunkQuery";

    /// <summary>The chunk-backed twin of a declaration.</summary>
    public static string ViewOf(INamedTypeSymbol declaration) => declaration.Name + "View";

    public static string QualifiedViewOf(INamedTypeSymbol declaration)
    {
        var ns = NamespaceOf(declaration);
        var name = ViewOf(declaration);
        return ns.Length == 0 ? "global::" + name : $"global::{ns}.{name}";
    }

    /// <summary>
    /// The component that says an entity was created as this archetype, or as one including it.
    /// </summary>
    /// <remarks>
    /// A component rather than a tag because the server has no tags yet. It is generated and
    /// internal, so swapping it for one later is invisible to a mod.
    /// </remarks>
    public static string MarkerOf(INamedTypeSymbol declaration) => declaration.Name + "ArchetypeMarker";

    public static string QualifiedMarkerOf(INamedTypeSymbol declaration)
    {
        var ns = NamespaceOf(declaration);
        var name = MarkerOf(declaration);
        return ns.Length == 0 ? "global::" + name : $"global::{ns}.{name}";
    }

    /// <summary>The component holding the values of a mixin, or an archetype's own accessors.</summary>
    public static string ComponentOf(INamedTypeSymbol declaration) => declaration.Name + "Component";

    /// <summary>The same component, named so it resolves from any namespace.</summary>
    public static string QualifiedComponentOf(INamedTypeSymbol declaration)
    {
        var ns = NamespaceOf(declaration);
        return ns.Length == 0 ? "global::" + ComponentOf(declaration) : $"global::{ns}.{ComponentOf(declaration)}";
    }

    /// <summary>The accessor class a consumer in any assembly goes through.</summary>
    public static string QualifiedAccessorsOf(INamedTypeSymbol declaration)
    {
        var ns = NamespaceOf(declaration);
        var name = declaration.Name + "Accessors";
        return ns.Length == 0 ? "global::" + name : $"global::{ns}.{name}";
    }

    public static string NamespaceOf(INamedTypeSymbol symbol)
        => symbol.ContainingNamespace.IsGlobalNamespace ? string.Empty : symbol.ContainingNamespace.ToDisplayString();

    /// <summary>
    /// A hint name has to be unique across everything one generator emits, and two declarations in
    /// different namespaces may share a simple name, so the namespace is part of it.
    /// </summary>
    public static string HintOf(INamedTypeSymbol symbol, string kind)
    {
        var ns = NamespaceOf(symbol);
        return ns.Length == 0 ? $"{symbol.Name}.{kind}.g.cs" : $"{ns}.{symbol.Name}.{kind}.g.cs";
    }

    /// <summary>
    /// The field a value is held in, which is its name with a lower first letter. Lowering it can
    /// land on a keyword, and a value called Sealed, Class or Event is an ordinary thing for a mod
    /// to want, so the name is escaped where it has to be rather than refused.
    /// </summary>
    public static string FieldOf(string accessorName)
    {
        var field = accessorName.ToLowerFirst();

        return Microsoft.CodeAnalysis.CSharp.SyntaxFacts.GetKeywordKind(field)
               == Microsoft.CodeAnalysis.CSharp.SyntaxKind.None
            ? field
            : "@" + field;
    }



}
