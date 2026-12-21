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

            instance.Mod = Construct(instance.Context, entry, host, caller);
            if (Provide(instance, host, caller, error) is { } failed)
            {
                Release(handle, instance);
                return failed;
            }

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
            {
                var mod = (CsModInstance)GCHandle.FromIntPtr(instance).Target!;
                return mod.Exports.TryGetValue(call->Fn, out var export)
                    ? export(call)
                    : SdkCallSupport.Fail(call, RmStatus.UnknownFunction, $"Mod {mod.Id} exports no function {call->Fn:x16}");
            }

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
            // A copy of the shared ABI in the mod's folder would make its ILog a different type from the proxy's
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

    /// <summary>
    /// A mod with a mod-side SDK has its entry built by that SDK's factory, from a proxy for every contract in reach; a
    /// mod on the bare ABI gets its entry's widest public constructor, each parameter an exported interface's proxy.
    /// </summary>
    private static IAbiMod Construct(AssemblyLoadContext context, Type entry, RmHostApi* host, nint caller)
    {
        if (FindFactory(context) is { } factory)
            return factory.Create(entry, AllProxies(context, host, caller));

        var constructor = entry.GetConstructors().OrderByDescending(c => c.GetParameters().Length).FirstOrDefault()
                          ?? throw new InvalidOperationException($"{entry.FullName} has no public constructor");
        var args = constructor.GetParameters().Select(p =>
            SdkProxies.TryCreate(p.ParameterType, host, caller, out var proxy) || TryContractProxy(p.ParameterType, host, caller, out proxy)
                ? proxy!
                : throw new InvalidOperationException($"{entry.FullName} asks for {p.ParameterType.FullName}, which the host does not export")).ToArray();
        return (IAbiMod)constructor.Invoke(args);
    }

    /// <summary>
    /// The one IAbiModFactory among the assemblies the mod's own reference, each loaded into the mod's context. Only an
    /// assembly that references the ABI's server contracts can hold one, so nothing else is loaded to look.
    /// </summary>
    private static IAbiModFactory? FindFactory(AssemblyLoadContext context)
    {
        var factories = new List<Type>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var reference in context.Assemblies.ToList().SelectMany(a => a.GetReferencedAssemblies()))
        {
            if (reference.Name is null or "ReadyM.Abi" or "ReadyM.Abi.Server" || !seen.Add(reference.Name))
                continue;

            Assembly assembly;
            try
            {
                assembly = context.LoadFromAssemblyName(reference);
            }
            catch (FileNotFoundException)
            {
                continue;   // compiled against and never shipped: a mod it calls
            }

            if (assembly.GetReferencedAssemblies().All(r => r.Name != "ReadyM.Abi.Server"))
                continue;

            factories.AddRange(assembly.GetExportedTypes().Where(t => t is { IsClass: true, IsAbstract: false } && typeof(IAbiModFactory).IsAssignableFrom(t)));
        }

        return factories.Count switch
        {
            0 => null,
            1 => (IAbiModFactory)Activator.CreateInstance(factories[0])!,
            _ => throw new InvalidOperationException($"More than one {nameof(IAbiModFactory)} is in reach: {string.Join(", ", factories.Select(t => t.FullName))}"),
        };
    }

    /// <summary>A proxy for every contract the mod can reach: the host's, and those generated into the mod's own assemblies.</summary>
    private static Dictionary<Type, object> AllProxies(AssemblyLoadContext context, RmHostApi* host, nint caller)
    {
        var proxies = new Dictionary<Type, object>();
        foreach (var contract in SdkProxies.Contracts)
        {
            if (SdkProxies.TryCreate(contract, host, caller, out var proxy))
                proxies[contract] = proxy!;
        }

        foreach (var assembly in context.Assemblies.ToList())
        {
            if (assembly.GetType(GeneratedNamespace(assembly) + ".SdkProxies")?.GetProperty("Contracts")?.GetValue(null) is not Type[] contracts)
                continue;

            foreach (var contract in contracts)
            {
                if (TryContractProxy(contract, host, caller, out var proxy))
                    proxies[contract] = proxy!;
            }
        }

        return proxies;
    }

    // The namespace the generator writes into: the assembly's name, each part made an identifier
    private static string GeneratedNamespace(Assembly assembly) =>
        string.Join(".", assembly.GetName().Name!.Split('.').Select(part => System.Text.RegularExpressions.Regex.Replace(part, "[^A-Za-z0-9_]", "_")));

    /// <summary>
    /// A proxy from the generated SdkProxies of the assembly that declares the type, if it has one: the mod's own, where
    /// the generator copies the contracts of the mods it calls and of Lua files.
    /// </summary>
    private static bool TryContractProxy(Type contract, RmHostApi* host, nint caller, out object? proxy)
    {
        proxy = null;
        var tryCreate = contract.Assembly.GetType(GeneratedNamespace(contract.Assembly) + ".SdkProxies")?.GetMethod("TryCreate");
        if (tryCreate is null)
            return false;

        var args = new object?[] { contract, Pointer.Box(host, typeof(RmHostApi*)), caller, null };
        var found = (bool)tryCreate.Invoke(null, args)!;
        proxy = args[3];
        return found;
    }

    /// <summary>
    /// Announces to the host every [SdkExport] interface the entry implements, one Provide per declaring assembly (the
    /// mod's own) with its schema; null when all were taken, else the failure to return from create. The host's own
    /// contracts are never a mod's to provide.
    /// </summary>
    private static nint? Provide(CsModInstance instance, RmHostApi* host, nint caller, RmError* error)
    {
        var byAssembly = instance.Mod!.GetType().GetInterfaces()
            .Where(i => i.GetCustomAttribute<SdkExportAttribute>() is not null && i.Assembly != typeof(ILog).Assembly)
            .GroupBy(i => i.Assembly);

        foreach (var group in byAssembly)
        {
            var ns = GeneratedNamespace(group.Key);
            var exportsType = group.Key.GetType(ns + ".SdkExports")!;
            var ids = new List<ulong>();
            foreach (var contract in group)
            {
                var forMethod = exportsType.GetMethod("For", [contract])!;
                foreach (var (fn, dispatch) in (Dictionary<ulong, RmDispatch>)forMethod.Invoke(null, [instance.Mod])!)
                {
                    instance.Exports[fn] = dispatch;
                    ids.Add(fn);
                }
            }

            var schema = System.Text.Encoding.UTF8.GetBytes((string)group.Key.GetType(ns + ".SdkSchema")!.GetField("Lua")!.GetRawConstantValue()!);
            var idArray = ids.ToArray();
            fixed (ulong* idPtr = idArray)
            fixed (byte* schemaPtr = schema)
            {
                if (host->Provide(caller, idPtr, idArray.Length, schemaPtr, schema.Length, error) != RmStatus.Ok)
                    return 0;
            }
        }

        return null;
    }

    private static nint Fail(RmError* error, int code, string message)
    {
        error->Set(code, message);
        return 0;
    }

    private static string Describe(Exception e) => e is TargetInvocationException { InnerException: { } inner } ? Describe(inner) : $"{e.GetType().Name}: {e.Message}";

    /// <summary>
    /// A collectible context over one mod's server folder: nothing of one mod is shared with another, as calls between
    /// mods cross the host. The ABI assemblies resolve from the context this runtime runs in, so the mod's ILog and the
    /// proxy's ILog are one type.
    /// </summary>
    private sealed class ModLoadContext(string id, string root) : AssemblyLoadContext($"abi:{id}", isCollectible: true)
    {
        private static readonly AssemblyLoadContext Shared = GetLoadContext(typeof(CoreClrRuntime).Assembly) ?? Default;
        private static readonly string RuntimeFolder = Path.GetDirectoryName(Path.GetFullPath(typeof(CoreClrRuntime).Assembly.Location)) ?? AppContext.BaseDirectory;

        protected override Assembly? Load(AssemblyName name)
        {
            if (name.Name is "ReadyM.Abi" or "ReadyM.Abi.Server")
                return Shared.LoadFromAssemblyName(name);

            var local = Path.Combine(root, name.Name + ".dll");
            if (File.Exists(local))
                return LoadFromAssemblyPath(Path.GetFullPath(local));

            // A mod-side SDK ships with the relay, not with each mod, and is loaded here, per mod: its state is this mod's.
            // The framework's own assemblies stay the process's, wherever the relay keeps them.
            if (name.Name is null || name.Name.StartsWith("System.", StringComparison.Ordinal) || name.Name.StartsWith("Microsoft.", StringComparison.Ordinal)
                || name.Name is "netstandard" or "mscorlib")
                return null;

            var beside = Path.Combine(RuntimeFolder, name.Name + ".dll");
            return File.Exists(beside) ? LoadFromAssemblyPath(beside) : null;
        }
    }
}
