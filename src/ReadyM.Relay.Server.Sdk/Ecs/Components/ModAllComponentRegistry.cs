using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Friflo.Engine.ECS;
using ReadyM.Api.ECS.Registry;
using ReadyM.Api.Interop;
using ReadyM.Api.Multiplayer.Interop;
using ReadyM.Native.Container;

namespace ReadyM.Relay.Server.Sdk.Ecs.Components;

/// <summary>
/// The managed mod side's twin of AllComponentRegistry: every component the mods declared, on
/// <see cref="ComponentRegistryBase{TRegistry,TComponent}"/> like it. Bound in step 1, it carries each component it holds
/// to the AOT side's ModAllComponentRegistration and owns the heaps their storage pointers allocate; bound in step 2b, its
/// id lookups carry to AllComponentRegistry's.
/// <para>
/// The AOT side calls AllocHeap each time a new archetype needs a heap. All allocated heaps are tracked here and
/// disposed in bulk on shutdown.
/// </para>
/// </summary>
internal sealed class ModAllComponentRegistry(IEnumerable<IAllComponentRegistration> registrations)
    : ComponentRegistryBase<IAllComponentRegistry, IComponent>(registrations), IAllComponentRegistry, IDisposable
{
    /// <summary>
    /// What it calls on the AOT side: step 1 fills ModAllComponentRegistration's two, step 2b AllComponentRegistry's
    /// lookup, which answers -1 for no such component.
    /// </summary>
    public struct NativeBinding
    {
        public IntPtr RegisterModComponent;   // RegisterModComponentDelegate
        public IntPtr Complete;               // CompleteModComponentRegistrationDelegate
        public IntPtr TryGetComponentId;      // GetComponentIdByNameDelegate
    }

    /// <summary>Builds each component's storage pointers and carries them to ModAllComponentRegistration.</summary>
    private sealed class CarryCallback(ModAllComponentRegistry owner, RegisterModComponentDelegate registerModComponent)
        : IAllComponentRegistryCallback
    {
        public void AcceptComponent<T>(IAllComponentRegistry registry, T defaultValue = default)
            where T : struct, IComponent
            => registerModComponent(owner.CreateModComponentInfo<T>(), new NativeString256(typeof(T).FullName, false));

        public void AcceptModComponent(IAllComponentRegistry registry, ModComponentInfo info, string typeFullName)
            => throw new NotSupportedException(
                $"The managed mod side registers typed components only, so {typeFullName} cannot arrive as a mod component here.");
    }

    // Keeps factory delegates alive - their IntPtrs live in AOT memory.
    private readonly PinnedDelegateStore _delegateStore = new();

    // All heaps ever allocated via any factory, for bulk disposal on shutdown; guarded by _heapsLock.
    private readonly List<IDisposable> _allHeaps = [];

    // AllocHeap adds from the AOT side's world thread while Dispose clears from the shutdown or finalizer thread.
    private readonly Lock _heapsLock = new();

    // Null until BindIds; set once on the init thread before any mod API call reads it
    private GetComponentIdByNameDelegate? _tryGetComponentId;

    // Each answer per type, since ids never change after AllComponentRegistry's seal; concurrent, as mod API calls
    // come from the world thread and from others
    private readonly ConcurrentDictionary<Type, int> _ids = new();

    public void RegisterComponent<T>() where T : struct, IComponent
        => RegisterComponentImpl(default(T));

    public void RegisterComponent(Type componentType)
        => RegisterComponentImpl(componentType);

    // FixMe(2026-10-18-twins-friflo-indexing): records T only, so the managed mod side has no index table for it. The
    // table is built at bind from this registration.
    public void RegisterIndexedComponent<T, TKey>()
        where T : struct, IIndexedComponent<TKey>
        where TKey : unmanaged
        => RegisterComponent<T>();

    public void RegisterModComponent(ModComponentInfo info, string typeFullName)
        => throw new NotSupportedException(
            $"A mod component with a ready-made info only exists on the AOT side; {typeFullName} is registered by its type here.");

    /// <summary>Carries every component it holds to ModAllComponentRegistration, in registration order, then completes it.</summary>
    public void Bind(NativeBinding binding)
    {
        Accept(new CarryCallback(this, Marshal.GetDelegateForFunctionPointer<RegisterModComponentDelegate>(binding.RegisterModComponent)));

        Marshal.GetDelegateForFunctionPointer<CompleteModComponentRegistrationDelegate>(binding.Complete)();
    }

    /// <summary>From here each id lookup carries to AllComponentRegistry's.</summary>
    public void BindIds(NativeBinding binding)
        => _tryGetComponentId = Marshal.GetDelegateForFunctionPointer<GetComponentIdByNameDelegate>(binding.TryGetComponentId);

    /// <summary>AllComponentRegistry's id for the name; throws before BindIds.</summary>
    public bool TryGetComponentId(string typeFullName, out int id)
    {
        var tryGetComponentId = _tryGetComponentId ?? throw new InvalidOperationException(
            $"ModAllComponentRegistry's id lookups are not bound yet, so {typeFullName} has no id here.");

        id = tryGetComponentId(new NativeString256(typeFullName, false));
        return id >= 0;
    }

    /// <summary>By the type's full name, each answer kept.</summary>
    public bool TryGetComponentId(Type type, out int id)
    {
        if (_ids.TryGetValue(type, out id))
            return true;

        if (!TryGetComponentId(type.FullName!, out id))
            return false;

        _ids.TryAdd(type, id);
        return true;
    }

    public int GetComponentId<T>() where T : struct
        => GetComponentId(typeof(T));

    public int GetComponentId(Type type)
        => TryGetComponentId(type, out var id) ? id : throw NotRegistered(type.FullName!);

    public int GetComponentId(string typeFullName)
        => TryGetComponentId(typeFullName, out var id) ? id : throw NotRegistered(typeFullName);

    private static KeyNotFoundException NotRegistered(string typeFullName)
        => new($"AllComponentRegistry has no component named '{typeFullName}'.");

    /// <summary>
    /// The storage pointers of T. The embedded AllocHeap delegate allocates a fresh TypedComponentHeap&lt;T&gt;
    /// each time an archetype needs one.
    /// </summary>
    private ModComponentInfo CreateModComponentInfo<T>() where T : struct
    {
        // Bind the factory to this T at registration time. Capturing via method group
        // means each call creates an independent delegate instance correctly specialized for that T.
        var factory = new AllocHeapDelegate(AllocHeapImpl<T>);

        return new ModComponentInfo
        {
            Stride = Unsafe.SizeOf<T>(),
            IsBlittable = IsBlittable<T>() ? (byte)1 : (byte)0,
            AllocHeap = _delegateStore.PinDelegate(factory),
        };
    }

    // -------------------------------------------------------------------------
    // Heap factory - called from AOT via function pointer
    // -------------------------------------------------------------------------

    private void AllocHeapImpl<T>(int capacity, IntPtr outPtr) where T : struct
    {
        var heap = new TypedComponentHeap<T>(capacity);

        lock (_heapsLock)
        {
            _allHeaps.Add(heap);
        }

        // outPtr is a caller-allocated AOTHeapPointers on the AOT stack.
        // Writing through the pointer is safe: the call is synchronous and the
        // AOT stack frame that owns the struct is alive for the duration.
        unsafe
        {
            *(AOTHeapPointers*)outPtr = heap.GetPointers();
        }
    }

    private static bool IsBlittable<T>() where T : struct
    {
        try
        {
            var h = GCHandle.Alloc(new T[1], GCHandleType.Pinned);
            h.Free();
            return true;
        }
        catch
        {
            return false;
        }
    }

    // -------------------------------------------------------------------------
    // Lifetime
    // -------------------------------------------------------------------------

    // Set by Dispose; the finalizer thread reads it only once nothing else references this
    private bool _disposed;

    public void Dispose()
    {
        GC.SuppressFinalize(this);
        _disposed = true;

        // Dispose delegates first - stops any in-flight AllocHeap calls from
        // writing into heaps we are about to tear down.
        _delegateStore.Dispose();

        lock (_heapsLock)
        {
            foreach (var heap in _allHeaps)
                heap.Dispose();
            _allHeaps.Clear();
        }
    }

    // Reports an owner that never disposed this; it frees nothing, since that is Dispose's job.
    ~ModAllComponentRegistry()
    {
        if (!_disposed)
            Console.Error.WriteLine("Error: ModAllComponentRegistry was not disposed.");
    }
}
