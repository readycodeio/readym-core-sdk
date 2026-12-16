using System.ComponentModel;
using ReadyM.Api.DI;

namespace ReadyM.SDK.Mods;

/// <summary>Implemented by the generated half of a [ModEntry] class.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public interface IModEntry
{
    void SetModDirectory(string directory);

    /// <summary>Adds the mod's services in the scan, after every mod's declarations and before anything resolves.</summary>
    void Register(IDependencyRegistrar services);

    /// <summary>Starts the mod after every registration and before any service starts, resolving what it uses.</summary>
    void Init(IDependencyResolver services);
}
