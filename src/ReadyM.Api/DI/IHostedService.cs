using System;

namespace ReadyM.Api.DI;

/// <summary>
/// Services that implement this interface will have their <see cref="OnScopeStart"/> method called when the DI container is initialized (on game start).
/// This allows them to perform any necessary setup at the appropriate time, such as registering event handlers.
/// The service will be disposed when the game shuts down, allowing for any necessary cleanup.
/// </summary>
/// <remarks>
/// The mod side's start hook: mods, the SDK modules and the server's mod runtime, started by
/// <see cref="DependencyContainerBase.StartHostedServices"/>. The core, the relay's and the game client's own, uses
/// Microsoft's IHostedService instead, started by its host or by <see cref="DependencyContainerBase.StartCoreHostedServices"/>.
/// </remarks>
public interface IHostedService : IDisposable
{
    /// <summary>
    /// Called when the DI container is initialized (on game/server start).
    /// This allows the service to perform any necessary setup at the appropriate time, such as registering event handlers.
    /// </summary>
    void OnScopeStart();
}