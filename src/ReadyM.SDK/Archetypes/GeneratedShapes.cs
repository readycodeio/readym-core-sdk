using System.ComponentModel;
using System.Linq;
using System.Reflection;
using ReadyM.Api.DI;

namespace ReadyM.SDK.Archetypes;

/// <summary>
/// Calls the registrations generated for the shapes an assembly declares. Found by their well-known names, since an
/// assembly has a concern's helper only when it declares shapes of that concern.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class GeneratedShapes
{
    /// <summary>The type a compilation gets when it declares shapes that need registering.</summary>
    private const string EntryPoint = "ReadyM.SDK.Generated.ShapeRegistrations";

    private const string Method = "RegisterAll";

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
    // FixMe(2026-10-19-twins-scan-sdk): the client collects each assembly's archetype registrations by walking its load
    // context. The client's scan registers them in its container, as the server's does.
    internal static bool RegisterArchetypesFixMe(IDependencyContainer services, Assembly assembly)
        => Invoke(ArchetypeHelperFixMe, services, assembly);

    /// <summary>Registers the assembly's [Service]s into the container.</summary>
    /// <returns>False when it declares none.</returns>
    // FixMe(2026-12-14-twins-mod-scan): the scan finds each assembly's generated helpers by well-known name. Each mod's
    // entry class scans for itself instead, its own assemblies by default and customizable by the mod.
    public static bool RegisterServicesFixMe(IDependencyContainer services, Assembly assembly)
        => Invoke(ServiceHelperFixMe, services, assembly);

    /// <summary>Registers only what the assembly's shapes replicate, for a client's networked registry.</summary>
    internal static bool RegisterReplication(IDependencyContainer services, Assembly assembly)
        => Invoke(ReplicationHelper, services, assembly);

    private static bool Invoke(string helper, IDependencyContainer services, Assembly assembly)
    {
        if (assembly.GetType(helper, throwOnError: false)?.GetMethod("Register", BindingFlags.Public | BindingFlags.Static) is not { } register)
            return false;

        register.Invoke(null, [services]);
        return true;
    }

    // FixMe(2026-10-19-twins-scan-sdk): ShapeRegistrations.RegisterAll fills the statics of the kinds not registered in
    // the container yet. It goes with the last of them.
    public static int ApplyAll(IEnumerable<Assembly> assemblies, Action<Assembly>? onApplied = null, Action<Assembly, Exception>? onFailed = null)
    {
        var applied = 0;

        foreach (var assembly in assemblies.Distinct())
        {
            try
            {
                if (!Apply(assembly))
                    continue;

                applied++;
                onApplied?.Invoke(assembly);
            }
            catch (Exception ex)
            {
                onFailed?.Invoke(assembly, ex);
            }
        }

        return applied;
    }

    // FixMe(2026-10-19-twins-scan-sdk): see ApplyAll; it goes with it.
    public static bool Apply(Assembly assembly)
    {
        var entry = assembly.GetType(EntryPoint, throwOnError: false);

        if (entry?.GetMethod(Method, BindingFlags.Public | BindingFlags.Static) is not { } register)
            return false;

        register.Invoke(null, null);
        return true;
    }
}
