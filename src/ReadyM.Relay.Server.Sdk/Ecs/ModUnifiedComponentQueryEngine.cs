﻿using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Friflo.Engine.ECS;
using ReadyM.Api.Idents;
using ReadyM.Api.Multiplayer.Interop;
using ReadyM.Relay.Server.Sdk.Ecs.Components;

namespace ReadyM.Relay.Server.Sdk.Ecs;

/// <summary>
/// The managed mod side's twin of UnifiedComponentQueryEngine: queries the world and reads and writes a component of an
/// entity by id, whether the server or a mod owns its type.
/// </summary>
internal sealed class ModUnifiedComponentQueryEngine
{
    public struct NativeBinding
    {
        public required IntPtr Query;              // QueryDelegate
        public required IntPtr GetComponentSlot;   // GetComponentSlotDelegate
        public required IntPtr SetComponent;       // SetComponentDelegate
        public required IntPtr FindByIndex;        // FindByIndexDelegate
        public required IntPtr QueryInScope;       // QueryInScopeDelegate
        public required IntPtr QueryInDimension;   // QueryInDimensionDelegate
        public required IntPtr IsEntityAlive;      // IsEntityAliveDelegate
    }

    private QueryDelegate? _query;
    private GetComponentSlotDelegate? _getComponentSlot;
    private SetComponentDelegate? _setComponent;
    private FindByIndexDelegate? _findByIndex;
    private QueryInScopeDelegate? _queryInScope;
    private QueryInDimensionDelegate? _queryInDimension;
    private IsEntityAliveDelegate? _isEntityAlive;
    private readonly ModAllComponentRegistry _components;

    public ModUnifiedComponentQueryEngine(ModAllComponentRegistry components)
    {
        _components = components;
    }

    public void Bind(NativeBinding binding)
    {
        _query = Marshal.GetDelegateForFunctionPointer<QueryDelegate>(binding.Query);
        _getComponentSlot = Marshal.GetDelegateForFunctionPointer<GetComponentSlotDelegate>(binding.GetComponentSlot);
        _setComponent = Marshal.GetDelegateForFunctionPointer<SetComponentDelegate>(binding.SetComponent);
        _findByIndex = Marshal.GetDelegateForFunctionPointer<FindByIndexDelegate>(binding.FindByIndex);
        _queryInScope = Marshal.GetDelegateForFunctionPointer<QueryInScopeDelegate>(binding.QueryInScope);
        _queryInDimension = Marshal.GetDelegateForFunctionPointer<QueryInDimensionDelegate>(binding.QueryInDimension);
        _isEntityAlive = Marshal.GetDelegateForFunctionPointer<IsEntityAliveDelegate>(binding.IsEntityAlive);
    }

    private static T Bound<T>(T? member) where T : Delegate
        => member ?? throw new InvalidOperationException(
            "ModUnifiedComponentQueryEngine is bound in BindModUnifiedComponentQueryEngine, and was called before it.");

    public unsafe void Query(int* componentIds, int n, ChunkCallback callback)
        => Bound(_query)(componentIds, n, callback);

    public unsafe void GetComponentSlot(RawEntity entity, byte matchRevision, int componentType, ComponentSlot* slot)
        => Bound(_getComponentSlot)(entity, matchRevision, componentType, slot);

    public unsafe byte SetComponent(RawEntity entity, byte matchRevision, int componentType, void* data, int size)
        => Bound(_setComponent)(entity, matchRevision, componentType, data, size);

    public unsafe byte FindByIndex(int componentType, void* value, int size, RawEntity* found)
        => Bound(_findByIndex)(componentType, value, size, found);

    public unsafe void QueryInScope(int* componentIds, int n, RawEntity scope, EntityListCallback callback)
        => Bound(_queryInScope)(componentIds, n, scope, callback);

    public unsafe void QueryInDimension(int* componentIds, int n, DimensionId dimension, EntityListCallback callback)
        => Bound(_queryInDimension)(componentIds, n, dimension, callback);

    public byte IsEntityAlive(RawEntity entity, byte matchRevision)
        => Bound(_isEntityAlive)(entity, matchRevision);

    public bool HasComponent<T>(int entityId) where T : struct => Locate<T>(entityId).Found();

    public ref T GetComponentRef<T>(int entityId) where T : struct => ref SlotRef<T>(Locate<T>(entityId));

    private unsafe ComponentSlot Locate<T>(int entityId) where T : struct
    {
        var getComponentSlot = Bound(_getComponentSlot);

        ComponentSlot slot;
        getComponentSlot(RawEntities.FromId(entityId), 0, _components.GetComponentId<T>(), &slot);
        return slot;
    }

    /// <summary>
    /// A mod-owned component is reached through a tracked ref into the mod's own array, which may move, an AOT-owned
    /// one through its pinned address.
    /// </summary>
    private static unsafe ref T SlotRef<T>(scoped in ComponentSlot slot)
        where T : struct
    {
        if (slot.HeapSelf != IntPtr.Zero)
        {
            var heap = (TypedComponentHeap<T>)GCHandle.FromIntPtr(slot.HeapSelf).Target!;
            return ref heap.GetRef(slot.Index);
        }

        return ref Unsafe.AsRef<T>((void*)slot.Data);
    }
}
