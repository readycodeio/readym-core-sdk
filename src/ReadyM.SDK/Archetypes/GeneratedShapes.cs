using System.ComponentModel;
using System.Reflection;
using Microsoft.Extensions.Logging;
using ReadyM.Api.DI;

namespace ReadyM.SDK.Archetypes;

/// <summary>
/// Calls the registrations generated for the shapes an assembly declares. Found by their well-known names, since an
/// assembly has a concern's helper only when it declares shapes of that concern.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class GeneratedShapes
{
    private const string ComponentHelper = "ReadyM.SDK.Generated.GeneratedComponentRegistrationHelper";

    private const string ReplicationHelper = "ReadyM.SDK.Generated.GeneratedReplicationRegistrationHelper";

    // Found by its well-known name, as the components' and replication's helpers are: an assembly has it only when it
    // declares a [Service]
    // FixMe(2026-12-14-twins-mod-scan): the scan finds each assembly's generated helpers by well-known name. Each mod's
    // entry class scans for itself instead, its own assemblies by default and customizable by the mod.
    private const string ServiceHelperFixMe = "ReadyM.SDK.Generated.GeneratedServiceRegistrationHelper";

    // Found by its well-known name, as the components' and replication's helpers are: an assembly has it only when it
    // declares a shape
    // FixMe(2026-12-14-twins-mod-scan): the scan finds each assembly's generated helpers by well-known name. Each mod's
    // entry class scans for itself instead, its own assemblies by default and customizable by the mod.
    private const string ArchetypeHelperFixMe = "ReadyM.SDK.Generated.GeneratedArchetypeRegistrationHelper";

    // Found by its well-known name: an assembly has it only when it declares an entity handler or a native init
    // FixMe(2026-12-14-twins-mod-scan): the scan finds each assembly's generated helpers by well-known name. Each mod's
    // entry class scans for itself instead, its own assemblies by default and customizable by the mod.
    private const string EntityHandlerHelperFixMe = "ReadyM.SDK.Generated.GeneratedEntityHandlerRegistrationHelper";

    // Found by its well-known name: an assembly has it only when it declares a [ModConfig]
    // FixMe(2026-12-14-twins-mod-scan): the scan finds each assembly's generated helpers by well-known name. Each mod's
    // entry class scans for itself instead, its own assemblies by default and customizable by the mod.
    private const string ModConfigHelperFixMe = "ReadyM.SDK.Generated.GeneratedModConfigRegistrationHelper";

    // Found by its well-known name: an assembly has it only when it declares [RpcHandlersFor] classes
    // FixMe(2026-12-14-twins-mod-scan): the scan finds each assembly's generated helpers by well-known name. Each mod's
    // entry class scans for itself instead, its own assemblies by default and customizable by the mod.
    private const string RpcHandlerHelperFixMe = "ReadyM.SDK.Generated.GeneratedRpcHandlerRegistrationHelper";

    // Found by their well-known names: an assembly has the one when it declares [RpcContracts], the other when it declares a
    // [NetworkedEvent]
    // FixMe(2026-12-14-twins-mod-scan): the scan finds each assembly's generated helpers by well-known name. Each mod's
    // entry class scans for itself instead, its own assemblies by default and customizable by the mod.
    private const string RpcContractHelperFixMe = "ReadyM.SDK.Generated.GeneratedRpcContractRegistrationHelper";
    private const string NetworkedEventContractHelperFixMe = "ReadyM.SDK.Generated.GeneratedNetworkedEventContractRegistrationHelper";

    /// <summary>
    /// Registers what the assembly's shapes bring, each concern's helper it has, into the container.
    /// </summary>
    /// <returns>False when it has none.</returns>
    public static bool Register(IDependencyContainer services, Assembly assembly)
    {
        var components = Invoke(ComponentHelper, services, assembly);
        var replication = Invoke(ReplicationHelper, services, assembly);
        var archetypes = Invoke(ArchetypeHelperFixMe, services, assembly);

        return components || replication || archetypes;
    }

    /// <summary>Registers only the archetypes of the assembly's shapes, for a client's ArchetypeRegistry.</summary>
    public static bool RegisterArchetypes(IDependencyContainer services, Assembly assembly)
        => Invoke(ArchetypeHelperFixMe, services, assembly);

    /// <summary>Registers the assembly's [Service]s into the container.</summary>
    /// <returns>False when it declares none.</returns>
    // FixMe(2026-12-14-twins-mod-scan): the scan finds each assembly's generated helpers by well-known name. Each mod's
    // entry class scans for itself instead, its own assemblies by default and customizable by the mod.
    public static bool RegisterServicesFixMe(IDependencyContainer services, Assembly assembly)
        => Invoke(ServiceHelperFixMe, services, assembly);

    /// <summary>Registers the assembly's entity handlers and native inits into the container.</summary>
    /// <returns>False when it declares none.</returns>
    // FixMe(2026-12-14-twins-mod-scan): the scan finds each assembly's generated helpers by well-known name. Each mod's
    // entry class scans for itself instead, its own assemblies by default and customizable by the mod.
    public static bool RegisterEntityHandlersFixMe(IDependencyContainer services, Assembly assembly)
        => Invoke(EntityHandlerHelperFixMe, services, assembly);

    /// <summary>Reads the assembly's [ModConfig]s from the mod's folder into the container.</summary>
    /// <returns>False when it declares none.</returns>
    // FixMe(2026-12-14-twins-mod-scan): the scan finds each assembly's generated helpers by well-known name. Each mod's
    // entry class scans for itself instead, its own assemblies by default and customizable by the mod.
    public static bool RegisterModConfigsFixMe(IDependencyContainer services, Assembly assembly, string modDirectory, ILogger logger)
        => Invoke(ModConfigHelperFixMe, assembly, [services, modDirectory, logger]);

    /// <summary>Registers the assembly's [RpcHandlersFor] classes into the container.</summary>
    /// <returns>False when it declares none.</returns>
    // FixMe(2026-12-14-twins-mod-scan): the scan finds each assembly's generated helpers by well-known name. Each mod's
    // entry class scans for itself instead, its own assemblies by default and customizable by the mod.
    public static bool RegisterRpcHandlersFixMe(IDependencyContainer services, Assembly assembly)
        => Invoke(RpcHandlerHelperFixMe, services, assembly);

    /// <summary>Registers the assembly's RPC and networked event contract sets, for the contract registry.</summary>
    /// <returns>False when it declares none.</returns>
    // FixMe(2026-12-14-twins-mod-scan): the scan finds each assembly's generated helpers by well-known name. Each mod's
    // entry class scans for itself instead, its own assemblies by default and customizable by the mod.
    public static bool RegisterRpcContractsFixMe(IDependencyContainer services, Assembly assembly)
    {
        var rpcs = Invoke(RpcContractHelperFixMe, services, assembly);
        var networkedEvents = Invoke(NetworkedEventContractHelperFixMe, services, assembly);

        return rpcs || networkedEvents;
    }

    /// <summary>Registers only what the assembly's shapes replicate, for a client's networked registry.</summary>
    public static bool RegisterReplication(IDependencyContainer services, Assembly assembly)
        => Invoke(ReplicationHelper, services, assembly);

    private static bool Invoke(string helper, IDependencyContainer services, Assembly assembly)
        => Invoke(helper, assembly, [services]);

    private static bool Invoke(string helper, Assembly assembly, object[] arguments)
    {
        if (assembly.GetType(helper, throwOnError: false)?.GetMethod("Register", BindingFlags.Public | BindingFlags.Static) is not { } register)
            return false;

        register.Invoke(null, arguments);
        return true;
    }
}
