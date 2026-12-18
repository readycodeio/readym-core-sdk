using System.ComponentModel;
using Microsoft.Extensions.Logging;
using ReadyM.Api.DI;
using ReadyM.Api.Loader;

namespace ReadyM.SDK.Mods;

/// <summary>Puts a mod's config, read from its folder, in the container; stateless, called by generated code in the scan.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class ModConfigRegistry
{
    /// <summary>Reads <typeparamref name="TConfig"/> from the mod's folder and registers it as a plain settings instance.</summary>
    public static void Register<TConfig>(IDependencyContainer services, string modDirectory, string fileName, ILogger logger)
        where TConfig : class, new()
        => services.RegisterSingleton(ModConfigReader.Read<TConfig>(modDirectory, fileName, logger));
}
