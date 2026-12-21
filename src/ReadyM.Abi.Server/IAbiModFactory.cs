namespace ReadyM.Abi.Server;

/// <summary>
/// How a mod-side SDK builds a mod's entry its own way, with the C# runtime knowing nothing of that SDK. When one of the
/// assemblies a mod loads has a public class implementing this, the runtime hands it the entry type and a proxy for
/// every contract in the mod's reach; otherwise the entry gets proxies in its constructor.
/// </summary>
public interface IAbiModFactory
{
    /// <param name="entry">The mod's one class implementing <see cref="IAbiMod"/>.</param>
    /// <param name="proxies">A proxy by contract interface: the host's, other mods' and Lua files' alike.</param>
    IAbiMod Create(Type entry, IReadOnlyDictionary<Type, object> proxies);
}
