using System.Runtime.InteropServices;
using Friflo.Engine.ECS;
using LiteNetLib;
using LiteNetLib.Utils;
using Microsoft.Extensions.Logging;
using ReadyM.Api.ECS.Registry;
using ReadyM.Api.Interop;
using ReadyM.Api.Multiplayer;
using ReadyM.Api.Multiplayer.ConflictResolution;
using ReadyM.Api.Multiplayer.ECS.Components;
using ReadyM.Api.Multiplayer.ECS.Managers;
using ReadyM.Api.Multiplayer.ECS.Registry;
using ReadyM.Api.Multiplayer.Interning;
using ReadyM.Api.Multiplayer.Interop;
using ReadyM.Api.Multiplayer.Serialization;
using ReadyM.Native.Container;

namespace ReadyM.Relay.Server.Sdk.Ecs.Components;

/// <summary>
/// The managed mod side's twin of NetworkedComponentRegistry: every networked component the mods declared, with each
/// one's delivery method. Bound in step 1, it carries each component, with its delivery method and its five networked
/// pointers, to the AOT side's ModNetworkedComponentRegistration, and owns the serializers those pointers call.
/// </summary>
internal sealed class ModNetworkedComponentRegistry
    : ComponentRegistryBase<INetworkedComponentRegistry, INetworkedComponent, DeliveryMethod>,
        INetworkedComponentRegistry, IDisposable
{
    /// <summary>What it calls on the AOT side: ModNetworkedComponentRegistration's methods.</summary>
    public struct NativeBinding
    {
        public required IntPtr RegisterModComponent;   // RegisterModNetworkedComponentDelegate
        public required IntPtr Complete;               // CompleteModComponentRegistrationDelegate
    }

    /// <summary>Builds each component's networked pointers and carries them to ModNetworkedComponentRegistration.</summary>
    private sealed class CarryCallback(ModNetworkedComponentRegistry owner, RegisterModNetworkedComponentDelegate registerModComponent)
        : INetworkedComponentRegistryCallback
    {
        public void AcceptComponent<T>(INetworkedComponentRegistry registry, T defaultValue = default)
            where T : struct, INetworkedComponent
            => registerModComponent(
                owner.CreateModNetworkedComponentInfo<T>(),
                new NativeString256(typeof(T).FullName, false),
                registry.GetNetworkedComponentDeliveryMethod<T>());

        public void AcceptModComponent(INetworkedComponentRegistry registry, ModComponentInfo info, string typeFullName)
            => throw new NotSupportedException(
                $"The managed mod side registers typed components only, so {typeFullName} cannot arrive as a mod component here.");
    }

    // As large as the buffers the AOT side has a component written to
    internal const int MaxComponentBytes = 1024 * 1024;

    // Keeps the serialization delegates alive - their IntPtrs live in AOT memory.
    private readonly PinnedDelegateStore _delegateStore;

    private readonly IChangeTrackingStore _changeTracking;
    private readonly IInternedStringIndex _internedStrings;
    private readonly INetworkedEntityManager _entities;
    private readonly ILogger _logger;

    public ModNetworkedComponentRegistry(
        IEnumerable<INetworkedComponentRegistration> registrations, ILogger<ModNetworkedComponentRegistry> logger,
        IChangeTrackingStore changeTracking, IInternedStringIndex internedStrings, INetworkedEntityManager entities)
        : base(registrations)
    {
        _changeTracking = changeTracking;
        _internedStrings = internedStrings;
        _entities = entities;
        _logger = logger;

        // After the registrations, so a constructor that throws leaves nothing to dispose
        _delegateStore = new PinnedDelegateStore(logger);
    }

    public INetworkedComponentRegistry RegisterComponent<T>(DeliveryMethod deliveryMethod = DeliveryMethod.ReliableOrdered)
        where T : struct, INetworkedComponent
        => RegisterComponentImpl(deliveryMethod, default(T));

    public INetworkedComponentRegistry RegisterComponent(Type componentType, DeliveryMethod deliveryMethod = DeliveryMethod.ReliableOrdered)
        => RegisterComponentImpl(componentType, deliveryMethod);

    /// <summary>Both overloads land here: refuses a delivery method T's deltas cannot survive, then records it.</summary>
    protected override INetworkedComponentRegistry RegisterComponentImpl<T>(DeliveryMethod deliveryMethod, T defaultValue = default)
    {
        NetworkedComponentRegistry.RequireDeltaSafe(deliveryMethod, typeof(T).FullName!);
        NetworkedComponentRegistry.RequireInternedSafe(typeof(T), deliveryMethod);

        return base.RegisterComponentImpl(deliveryMethod, defaultValue);
    }

    public DeliveryMethod GetNetworkedComponentDeliveryMethod<T>()
        => GetNetworkedComponentDeliveryMethod(typeof(T).FullName!);

    public DeliveryMethod GetNetworkedComponentDeliveryMethod(string typeFullName)
        => GetContext(typeFullName);

    public INetworkedComponentRegistry RegisterModComponent(ModNetworkedComponentInfo info, string typeFullName, DeliveryMethod deliveryMethod = DeliveryMethod.ReliableOrdered)
        => throw OnlyOnTheAotSide(typeFullName);

    public NetworkedModComponentEntry GetModComponentEntry(string typeFullName)
        => throw OnlyOnTheAotSide(typeFullName);

    public NetworkedComponentId GetNetworkedComponentId(Type type)
        => throw NoIdsYet(type.FullName!);

    public NetworkedComponentId GetNetworkedComponentId<T>()
        => throw NoIdsYet(typeof(T).FullName!);

    public NetworkedComponentId GetNetworkedComponentId(string typeFullName)
        => throw NoIdsYet(typeFullName);

    public Type GetComponentType(NetworkedComponentId componentId)
        => throw NoIdsYet(componentId.ToString());

    /// <summary>
    /// Carries every component, its networked pointers and its delivery method to ModNetworkedComponentRegistration, in
    /// registration order, then completes it.
    /// </summary>
    public void Bind(NativeBinding binding)
    {
        Accept(new CarryCallback(this, Marshal.GetDelegateForFunctionPointer<RegisterModNetworkedComponentDelegate>(binding.RegisterModComponent)));

        Marshal.GetDelegateForFunctionPointer<CompleteModComponentRegistrationDelegate>(binding.Complete)();
    }

    /// <summary>The five networked pointers of T. The interned check runs at registration.</summary>
    private unsafe ModNetworkedComponentInfo CreateModNetworkedComponentInfo<T>()
        where T : struct, INetworkedComponent
    {
        var writer = new NetDataWriter();
        var readBuffer = new byte[MaxComponentBytes];
        var reader = new NetDataReader();
        var applying = new NetworkSerializationContext(_internedStrings, _entities, _logger, typeof(T).Name);
        var skipping = applying with { Entities = null };

        // Stands in for the component when the AOT side has no entity to apply to and only needs
        // the byte count.
        var scratch = new T[1];

        // The array is the mod runtime's own, so a ref into it is GC-tracked and stays valid.
        // Nothing here ever hands an address back across the boundary.
        ref T Slot(IntPtr heapSelf, int index)
        {
            if (heapSelf == IntPtr.Zero)
                return ref scratch[0];

            var heap = (TypedComponentHeap<T>)GCHandle.FromIntPtr(heapSelf).Target!;
            return ref heap.GetRef(index);
        }

        // The size is everything left in the message, of which the component is only the start
        void StartReading(byte* message, int size)
        {
            // TODO: Replace with a span
            var length = Math.Min(size, readBuffer.Length);
            Marshal.Copy((IntPtr)message, readBuffer, 0, length);
            reader.SetSource(readBuffer, 0, length);
        }

        // Nothing may throw across the boundary: the AOT side takes -1 and drops the rest of the message
        int NotRead(int size)
        {
            if (size > readBuffer.Length)
                _logger.LogError("Dropped a {Component}: it is broken or larger than {Limit} bytes, the most one component may take", typeof(T).FullName, readBuffer.Length);

            return -1;
        }

        var writeSnapshotDelegate = new WriteSnapshotDelegate((heapSelf, index, buffer, bufferSize) =>
        {
            writer.Reset();
            var data = Slot(heapSelf, index);
            data.WriteNetwork(writer, in applying);
            var bytes = writer.Data;

            if (bytes.Length > bufferSize)
                throw new InvalidOperationException($"Buffer too small for snapshot of {typeof(T).Name}: need {bytes.Length} bytes, have {bufferSize} bytes");

            Marshal.Copy(bytes, 0, (IntPtr)buffer, bytes.Length);
            return writer.Length;
        });

        var readSnapshotDelegate = new ReadSnapshotDelegate((heapSelf, index, buffer, bufferSize) =>
        {
            StartReading(buffer, bufferSize);
            var context = heapSelf == IntPtr.Zero ? skipping : applying;
            var data = default(T);
            if (!data.TryReadNetwork(reader, in context))
                return NotRead(bufferSize);

            Slot(heapSelf, index) = data;
            return reader.Position;
        });

        var writeDeltaDelegate = new WriteDeltaDelegate((heapSelf, index, buffer, bufferSize) =>
        {
            ref var data = ref Slot(heapSelf, index);

            if (!data.IsDirty)
                return 0;

            writer.Reset();
            data.WriteDelta(writer, in applying);
            data.ClearDirty();

            var bytes = writer.Data;

            if (writer.Length > bufferSize)
                throw new InvalidOperationException($"Buffer too small for snapshot of {typeof(T).Name}: need {bytes.Length} bytes, have {bufferSize} bytes");

            Marshal.Copy(bytes, 0, (IntPtr)buffer, writer.Length);
            return writer.Length;
        });

        var readDeltaDelegate = new ReadDeltaDelegate((heapSelf, index, buffer, bufferSize, clearDirty, entityId, currentTime, lastObservedTime, resolveConflicts) =>
        {
            StartReading(buffer, bufferSize);
            ref var data = ref Slot(heapSelf, index);
            var context = heapSelf == IntPtr.Zero ? skipping : applying;

            bool ok;
            if (resolveConflicts != 0 && heapSelf != IntPtr.Zero)
            {
                using (ComponentWriteContext.EnterServerApplyDelta(currentTime, lastObservedTime, _changeTracking))
                    ok = data.TryReadDeltaTracking(reader, in context, entityId);
            }
            else
            {
                ok = data.TryReadDelta(reader, in context);
            }

            if (!ok)
                return NotRead(bufferSize);

            if (clearDirty == 1)
            {
                data.ClearDirty();
            }

            return reader.Position;
        });

        var changedFromApiDelegate = new ChangedFromApiDelegate((heapSelf, index) =>
        {
            ref var data = ref Slot(heapSelf, index);
            return data.ChangedFromApi ? (byte)1 : (byte)0;
        });

        return new ModNetworkedComponentInfo
        {
            WriteSnapshot = _delegateStore.PinDelegate(writeSnapshotDelegate),
            ReadSnapshot = _delegateStore.PinDelegate(readSnapshotDelegate),
            WriteDelta = _delegateStore.PinDelegate(writeDeltaDelegate),
            ReadDelta = _delegateStore.PinDelegate(readDeltaDelegate),
            ChangedFromApi = _delegateStore.PinDelegate(changedFromApiDelegate),
        };
    }

    public void Dispose()
    {
        _delegateStore.Dispose();
    }

    private static NotSupportedException OnlyOnTheAotSide(string typeFullName)
        => new($"Mod components with ready-made pointers only exist on the AOT side; {typeFullName} is registered by its type here.");

    private static NotSupportedException NoIdsYet(string what)
        => new($"Networked component ids are handed out on the AOT side; the managed mod side does not answer id lookups ({what}).");
}
