using System.ComponentModel;
using System.Reflection;
using System.Runtime.ExceptionServices;
using ReadyM.SDK.Attributes;

namespace ReadyM.SDK.Mods;

/// <summary>Creates the [ModEntry] class an assembly declares; stateless.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class ModEntryRegistry
{
    /// <summary>Creates the assembly's entry with its constructor, which takes nothing, and tells it its folder.</summary>
    /// <returns>Null when the assembly declares none.</returns>
    public static IModEntry? Create(Assembly assembly, string modDirectory)
    {
        var type = TypesOf(assembly).SingleOrDefault(type => type.IsDefined(typeof(ModEntryAttribute), inherit: false));

        if (type is null)
            return null;

        var entry = Create(type);
        entry.SetModDirectory(modDirectory);
        return entry;
    }

    private static IModEntry Create(Type type)
    {
        try
        {
            return (IModEntry)Activator.CreateInstance(type, nonPublic: true)!;
        }
        catch (TargetInvocationException ex) when (ex.InnerException is { } thrown)
        {
            ExceptionDispatchInfo.Capture(thrown).Throw();
            throw;
        }
    }

    /// <summary>The assembly's types, those that load when some do not.</summary>
    private static IEnumerable<Type> TypesOf(Assembly assembly)
    {
        try
        {
            return assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException ex)
        {
            return ex.Types.Where(type => type is not null)!;
        }
    }
}
