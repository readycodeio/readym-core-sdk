using System.ComponentModel;
using LiteNetLib;
using ReadyM.Api.ECS.Registry;
using ReadyM.Api.Multiplayer.ECS.Components;
using ReadyM.Api.Multiplayer.ECS.Registry;
using ReadyM.SDK.Archetypes;
using ReadyM.SDK.Attributes;

// Public client API that games register by this name, so it keeps the ReadyM.SDK.Client namespace in this assembly.
namespace ReadyM.SDK.Client;

/// <summary>
/// Registers the components the mods' shapes replicate, with their delivery methods, on a networked registry: the
/// client's, and the managed mod side's networked twin. A game registers this after its own components, so the ids
/// line up with the server, which numbers everything a mod declared after everything it registered itself.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class ReplicatedShapeRegistration : INetworkedComponentRegistration
{
    // Explicit, because the registry type is internal to the multiplayer API and a public method
    // cannot name it. A game registers this type; only the host ever calls it.
    void IComponentRegistrationBase<INetworkedComponentRegistry, INetworkedComponent>.Register(
        INetworkedComponentRegistry registry)
    {
        foreach (var replicated in ReplicationRegistry.InWireOrder())
            registry.RegisterComponent(replicated.Component, Wire(replicated.Delivery));
    }

    // Reliable means ordered as well, the same reading the relay gives it.
    private static DeliveryMethod Wire(Delivery delivery) => delivery switch
    {
        Delivery.Unreliable => DeliveryMethod.Unreliable,
        _ => DeliveryMethod.ReliableOrdered
    };
}
