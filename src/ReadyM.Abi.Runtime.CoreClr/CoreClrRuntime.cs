using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using ReadyM.Abi.Server;

namespace ReadyM.Abi.Runtime.CoreClr;

/// <summary>
/// The C# language runtime: the three runtime entries over collectible load contexts, one per mod part. Loaded through
/// IRuntimeProxy, as the existing mods' entry points are: the managed GetRuntimeApi in JIT relays, its Unmanaged twin
/// in AOT relays.
/// </summary>
public static unsafe class CoreClrRuntime
{
    private static RmRuntimeApi* s_api;

    /// <summary>The runtime's function table, in native memory for the process's lifetime.</summary>
    public static IntPtr GetRuntimeApi()
    {
        if (s_api == null)
        {
            var api = (RmRuntimeApi*)NativeMemory.AllocZeroed((nuint)sizeof(RmRuntimeApi));
            api->AbiVersion = RmHostApi.CurrentVersion;
            api->Size = (uint)sizeof(RmRuntimeApi);
            api->Create = &Create;
            api->Phase = &Phase;
            api->Destroy = &Destroy;
            api->Call = &Call;
            api->Release = &Release;
            s_api = api;
        }

        return (IntPtr)s_api;
    }

    [UnmanagedCallersOnly]
    public static IntPtr GetRuntimeApiUnmanaged() => GetRuntimeApi();

    [UnmanagedCallersOnly]
    private static nint Create(RmHostApi* host, RmModInfo* info, RmError* error)
    {
        CsModInstance? instance = null;
        GCHandle handle = default;
        try
        {
            var id = Marshal.PtrToStringUTF8((nint)info->Id) ?? "";
            var root = Marshal.PtrToStringUTF8((nint)info->Root) ?? "";
            if (host->AbiVersion != RmHostApi.CurrentVersion)
                return Fail(error, RmStatus.Error, $"Mod {id}: the host speaks ABI version {host->AbiVersion}, this runtime {RmHostApi.CurrentVersion}");

            instance = new CsModInstance(new ModLoadContext(id, root), id);
            handle = GCHandle.Alloc(instance);
            var caller = GCHandle.ToIntPtr(handle);

            var entry = FindEntry(instance.Context, root);
            if (entry is null)
            {
                Release(handle, instance);
                return Fail(error, RmStatus.NoEntry, $"Mod {id}: no type in {root} implements {nameof(IAbiMod)}");
            }

            instance.Mod = Construct(entry, host, caller);
            return caller;
        }
        catch (Exception e)
        {
            if (handle.IsAllocated)
                Release(handle, instance!);
            return Fail(error, RmStatus.Error, Describe(e));
        }
    }

    [UnmanagedCallersOnly]
    private static int Phase(nint instance, RmPhase phase, RmError* error)
    {
        try
        {
            var mod = ((CsModInstance)GCHandle.FromIntPtr(instance).Target!).Mod!;
            switch (phase)
            {
                case RmPhase.Start:
                    mod.Start();
                    return RmStatus.Ok;
                case RmPhase.Update:
                    mod.Update();
                    return RmStatus.Ok;
                default:
                    error->Set(RmStatus.BadArgument, $"Unknown phase {(int)phase}");
                    return RmStatus.BadArgument;
            }
        }
        catch (Exception e)
        {
            error->Set(RmStatus.Error, Describe(e));
            return RmStatus.Error;
        }
    }

    [UnmanagedCallersOnly]
    private static int Call(nint instance, long reference, RmCall* call)
    {
        try
        {
            if (call->Fn != 0)
                return SdkCallSupport.Fail(call, RmStatus.UnknownFunction, $"This mod exports no function {call->Fn:x16}");

            return SdkCallbacks.TryInvoke(reference, call->Args, call->Argc)
                ? RmStatus.Ok
                : SdkCallSupport.Fail(call, RmStatus.BadArgument, $"No function {reference} is registered: it was released, or its mod destroyed");
        }
        catch (Exception e)
        {
            return SdkCallSupport.Fail(call, RmStatus.Error, Describe(e));
        }
    }

    [UnmanagedCallersOnly]
    private static void Release(nint instance, long reference) => SdkCallbacks.Release(reference);

    [UnmanagedCallersOnly]
    private static void Destroy(nint instance)
    {
        SdkCallbacks.DropCaller(instance);
        var handle = GCHandle.FromIntPtr(instance);
        var mod = (CsModInstance)handle.Target!;
        try
        {
            (mod.Mod as IDisposable)?.Dispose();
        }
        catch (Exception e)
        {
            // Nothing may unwind into the host; the mod is unloaded whatever its Dispose did
            Console.Error.WriteLine($"Mod {mod.Id}: Dispose threw {Describe(e)}");
        }
        finally
        {
            Release(handle, mod);
        }
    }

    private static void Release(GCHandle handle, CsModInstance instance)
    {
        instance.Mod = null;
        handle.Free();
        instance.Context.Unload();
    }

    /// <summary>The one type in the mod's assemblies that implements IAbiMod; more than one is an error.</summary>
    private static Type? FindEntry(AssemblyLoadContext context, string root)
    {
        var entries = new List<Type>();
        foreach (var path in Directory.EnumerateFiles(root, "*.dll").Order(StringComparer.Ordinal))
        {
            // A copy of the shared contracts in the mod's folder would make its ILog a different type from the proxy's
            if (Path.GetFileNameWithoutExtension(path) is "ReadyM.Abi" or "ReadyM.Abi.Server")
                continue;

            var assembly = context.LoadFromAssemblyPath(Path.GetFullPath(path));
            entries.AddRange(assembly.GetTypes().Where(t => t is { IsClass: true, IsAbstract: false } && typeof(IAbiMod).IsAssignableFrom(t)));
        }

        return entries.Count switch
        {
            0 => null,
            1 => entries[0],
            _ => throw new InvalidOperationException($"More than one type implements {nameof(IAbiMod)}: {string.Join(", ", entries.Select(t => t.FullName))}"),
        };
    }

    /// <summary>The entry's widest public constructor, each parameter an exported interface's proxy.</summary>
    private static IAbiMod Construct(Type entry, RmHostApi* host, nint caller)
    {
        var constructor = entry.GetConstructors().OrderByDescending(c => c.GetParameters().Length).FirstOrDefault()
                          ?? throw new InvalidOperationException($"{entry.FullName} has no public constructor");
        var args = constructor.GetParameters().Select(p =>
            SdkProxies.TryCreate(p.ParameterType, host, caller, out var proxy)
                ? proxy!
                : throw new InvalidOperationException($"{entry.FullName} asks for {p.ParameterType.FullName}, which the host does not export")).ToArray();
        return (IAbiMod)constructor.Invoke(args);
    }

    private static nint Fail(RmError* error, int code, string message)
    {
        error->Set(code, message);
        return 0;
    }

    private static string Describe(Exception e) => e is TargetInvocationException { InnerException: { } inner } ? Describe(inner) : $"{e.GetType().Name}: {e.Message}";

    /// <summary>
    /// A collectible context over one mod's server folder. The ABI assemblies resolve from the context this runtime runs
    /// in, so the mod's ILog and the proxy's ILog are one type.
    /// </summary>
    private sealed class ModLoadContext(string id, string root) : AssemblyLoadContext($"abi:{id}", isCollectible: true)
    {
        private static readonly AssemblyLoadContext Shared = GetLoadContext(typeof(CoreClrRuntime).Assembly) ?? Default;

        protected override Assembly? Load(AssemblyName name)
        {
            if (name.Name is "ReadyM.Abi" or "ReadyM.Abi.Server")
                return Shared.LoadFromAssemblyName(name);

            var local = Path.Combine(root, name.Name + ".dll");
            return File.Exists(local) ? LoadFromAssemblyPath(Path.GetFullPath(local)) : null;
        }
    }
}
