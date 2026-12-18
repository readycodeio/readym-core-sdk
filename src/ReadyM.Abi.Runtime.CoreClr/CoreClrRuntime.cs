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

            // A mod's contracts load once, into the shared context, so its provider and every consumer see one type
            LoadContracts(root);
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
            // A copy of the shared contracts in the mod's folder would make its ILog a different type from the proxy's
            if (Path.GetFileNameWithoutExtension(path) is "ReadyM.Abi" or "ReadyM.Abi.Server" || IsContracts(path))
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
            SdkProxies.TryCreate(p.ParameterType, host, caller, out var proxy) || TryContractProxy(p.ParameterType, host, caller, out proxy)
                ? proxy!
                : throw new InvalidOperationException($"{entry.FullName} asks for {p.ParameterType.FullName}, which the host does not export")).ToArray();
        return (IAbiMod)constructor.Invoke(args);
    }

    // Contracts assemblies by simple name, loaded once into the shared context
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Assembly> Contracts = new();
    private static readonly AssemblyLoadContext SharedContext = AssemblyLoadContext.GetLoadContext(typeof(CoreClrRuntime).Assembly) ?? AssemblyLoadContext.Default;

    private static bool IsContracts(string path) => Path.GetFileNameWithoutExtension(path).EndsWith(".Contracts", StringComparison.Ordinal);

    private static void LoadContracts(string root)
    {
        foreach (var path in Directory.EnumerateFiles(root, "*.Contracts.dll"))
            Contracts.GetOrAdd(Path.GetFileNameWithoutExtension(path), _ => SharedContext.LoadFromAssemblyPath(Path.GetFullPath(path)));
    }

    // The namespace the generator writes into: the assembly's name, each part made an identifier
    private static string GeneratedNamespace(Assembly assembly) =>
        string.Join(".", assembly.GetName().Name!.Split('.').Select(part => System.Text.RegularExpressions.Regex.Replace(part, "[^A-Za-z0-9_]", "_")));

    /// <summary>
    /// A proxy from the generated SdkProxies of the assembly that declares the type, if it has one: a contracts assembly,
    /// or the mod's own, for a contract a Lua file declares.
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
    /// Announces to the host every contract interface the entry implements, one Provide per contracts assembly with its
    /// schema; null when all were taken, else the failure to return from create.
    /// </summary>
    private static nint? Provide(CsModInstance instance, RmHostApi* host, nint caller, RmError* error)
    {
        var byAssembly = instance.Mod!.GetType().GetInterfaces()
            .Where(i => i.GetCustomAttribute<SdkExportAttribute>() is not null && Contracts.Values.Contains(i.Assembly))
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
            if (name.Name is not null && Contracts.TryGetValue(name.Name, out var contracts))
                return contracts;

            var local = Path.Combine(root, name.Name + ".dll");
            return File.Exists(local) ? LoadFromAssemblyPath(Path.GetFullPath(local)) : null;
        }
    }
}
