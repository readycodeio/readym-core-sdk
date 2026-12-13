using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Friflo.Engine.ECS;
using LiteNetLib;
using Microsoft.Extensions.Logging;
using ReadyM.Api.ECS.Registry;
using ReadyM.Api.Multiplayer.ECS.Components;
using ReadyM.Api.Multiplayer.Interning;
using ReadyM.Api.Multiplayer.Interop;

namespace ReadyM.Api.Multiplayer.ECS.Registry;

internal sealed class NetworkedComponentRegistry(IEnumerable<INetworkedComponentRegistration> registrations, ILogger logger)
    : IdComponentRegistryBase<INetworkedComponentRegistry, INetworkedComponent>(registrations), INetworkedComponentRegistry
{
    private readonly ILogger _logger = logger;
    private readonly Dictionary<string, (NetworkedComponentId Id, DeliveryMethod DeliveryMethod)> _componentIds = new();
    private readonly Dictionary<NetworkedComponentId, Type> _netComponentTypes = new();
    private readonly Dictionary<string, NetworkedModComponentEntry> _modComponentEntries = new();

    public INetworkedComponentRegistry RegisterComponent(Type componentType, DeliveryMethod deliveryMethod = DeliveryMethod.ReliableOrdered)
    {
        if (!typeof(INetworkedComponent).IsAssignableFrom(componentType))
            throw new ArgumentException($"Type {componentType.FullName} does not implement INetworkedComponent", nameof(componentType));

        RequireDeltaSafe(deliveryMethod, componentType.FullName!);
        RequireInternedSafe(componentType, deliveryMethod);

        var id = new NetworkedComponentId(GetNextComponentId());
        _componentIds.Add(componentType.FullName!, (id, deliveryMethod));
        _netComponentTypes.Add(id, componentType);

        _logger.LogDebug("Registered networked component {Id}: {ComponentType} ({ComponentFullName}) delivery {DeliveryMethod}", id, componentType.Name, componentType.FullName, deliveryMethod);
        return base.RegisterComponentImpl(componentType);
    }

    public INetworkedComponentRegistry RegisterComponent<T>(DeliveryMethod deliveryMethod = DeliveryMethod.ReliableOrdered)
        where T : struct, INetworkedComponent
    {
        RequireDeltaSafe(deliveryMethod, typeof(T).FullName!);
        RequireInternedSafe(typeof(T), deliveryMethod);

        var id = new NetworkedComponentId(GetNextComponentId());
        _componentIds.Add(typeof(T).FullName!, (id, deliveryMethod));
        _netComponentTypes.Add(id, typeof(T));

        _logger.LogDebug("Registered networked component {Id}: {ComponentType} ({ComponentFullName}) delivery {DeliveryMethod}", id, typeof(T).Name, typeof(T).FullName, deliveryMethod);
        return RegisterComponentImpl(default(T));
    }

    /// <summary>
    /// A component defined by a mod. It has no managed type here, so its full type name is its key, and it
    /// reaches acceptors through <c>AcceptModComponent</c>.
    /// </summary>
    public INetworkedComponentRegistry RegisterModComponent(
        ModNetworkedComponentInfo info,
        string typeFullName,
        DeliveryMethod deliveryMethod = DeliveryMethod.ReliableOrdered)
    {
        RequireDeltaSafe(deliveryMethod, typeFullName);

        var id = new NetworkedComponentId(GetNextComponentId());
        _componentIds.Add(typeFullName, (id, deliveryMethod));
        _modComponentEntries.Add(typeFullName, new NetworkedModComponentEntry
        {
            WriteSnapshot = ToDelegate<WriteSnapshotDelegate>(info.WriteSnapshot),
            ReadSnapshot = ToDelegate<ReadSnapshotDelegate>(info.ReadSnapshot),
            WriteDelta = ToDelegate<WriteDeltaDelegate>(info.WriteDelta),
            ReadDelta = ToDelegate<ReadDeltaDelegate>(info.ReadDelta),
            ChangedFromApi = ToDelegate<ChangedFromApiDelegate>(info.ChangedFromApi)
        });

        _logger.LogInformation("Registered networked mod component {Id}: {ComponentFullName} delivery {DeliveryMethod}", id, typeFullName, deliveryMethod);

        // No networked acceptor reads the storage struct; the networked delegates are read through GetModComponentEntry
        return RegisterModComponentImpl(default, typeFullName);
    }

    public NetworkedModComponentEntry GetModComponentEntry(string typeFullName)
    {
        ThrowIfNotSealed(typeFullName);
        return _modComponentEntries[typeFullName];
    }

    // Null for a zero pointer, which GetDelegateForFunctionPointer would refuse
    private static TDelegate? ToDelegate<TDelegate>(IntPtr pointer) where TDelegate : Delegate
        => pointer == IntPtr.Zero ? null : Marshal.GetDelegateForFunctionPointer<TDelegate>(pointer);

    public NetworkedComponentId GetNetworkedComponentId(Type type)
        => GetIdAndDeliveryMethod(type.FullName!).Id;

    public NetworkedComponentId GetNetworkedComponentId<T>()
        => GetIdAndDeliveryMethod(typeof(T).FullName!).Id;

    public NetworkedComponentId GetNetworkedComponentId(string typeFullName)
        => GetIdAndDeliveryMethod(typeFullName).Id;

    public Type GetComponentType(NetworkedComponentId componentId)
    {
        ThrowIfNotSealed($"the type of {componentId}");
        return _netComponentTypes[componentId];
    }

    public DeliveryMethod GetNetworkedComponentDeliveryMethod<T>()
        => GetIdAndDeliveryMethod(typeof(T).FullName!).DeliveryMethod;

    public DeliveryMethod GetNetworkedComponentDeliveryMethod(string typeFullName)
        => GetIdAndDeliveryMethod(typeFullName).DeliveryMethod;

    private (NetworkedComponentId Id, DeliveryMethod DeliveryMethod) GetIdAndDeliveryMethod(string typeFullName)
    {
        ThrowIfNotSealed(typeFullName);
        return _componentIds[typeFullName];
    }

    // A delta carries only the entities and fields that changed since the previous one, all of it on one channel,
    // and nothing sends it again. Sequenced drops every message but the newest and unordered can apply an older
    // value over a newer one, either of which leaves the state wrong until that field changes again
    internal static void RequireDeltaSafe(DeliveryMethod deliveryMethod, string component)
    {
        if (deliveryMethod is DeliveryMethod.Unreliable or DeliveryMethod.ReliableOrdered)
            return;

        throw new ArgumentException(
            $"{component} is registered with {deliveryMethod}. A networked component takes Unreliable, for a value that is " +
            "sent again whenever it changes, or ReliableOrdered for anything else.",
            nameof(deliveryMethod));
    }

    // An id is only readable after the reliable-ordered message carrying its string, and an unreliable delta can
    // overtake that message
    internal static void RequireInternedSafe(Type componentType, DeliveryMethod deliveryMethod)
    {
        if (deliveryMethod == DeliveryMethod.ReliableOrdered || !typeof(IInternedComponent).IsAssignableFrom(componentType))
            return;

        throw new ArgumentException(
            $"{componentType.FullName} is registered with {deliveryMethod}, but has a field marked [Interned], which " +
            "needs ReliableOrdered.",
            nameof(deliveryMethod));
    }
}