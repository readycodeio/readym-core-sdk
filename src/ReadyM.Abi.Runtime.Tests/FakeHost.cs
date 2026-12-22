using System.Runtime.InteropServices;
using System.Text;
using ReadyM.Abi;
using ReadyM.Abi.Server;

namespace ReadyM.Abi.Runtime.Tests;

/// <summary>
/// A host for runtime tests: the generated dispatch over a recording log and a settable clock, behind a real unmanaged
/// invoke, and create, phase and destroy through a runtime's function table. One per test; tests using it run in sequence.
/// </summary>
internal sealed unsafe class FakeHost : IDisposable, IRmCallbackSink
{
    // An [UnmanagedCallersOnly] invoke cannot capture
    private static Dictionary<ulong, RmDispatch> s_table = [];

    private readonly RmHostApi* _api;
    private readonly List<nint> _callers = [];

    public RecordingLog Log { get; } = new();
    public FakeClock Clock { get; } = new();
    public FakePlayers Players { get; } = new();
    public FakeTimers Timers { get; } = new();
    public FakeEcs Ecs { get; } = new();

    /// <summary>Errors from mod functions the host called back, as the relay would log them.</summary>
    public List<string> CallbackErrors { get; } = [];

    private readonly Dictionary<nint, nint> _runtimes = [];   // instance -> its RmRuntimeApi*

    // What mods provided through Provide: function id -> providing instance, and each instance's schema chunks
    public Dictionary<ulong, nint> Routes { get; } = [];
    public Dictionary<nint, List<string>> ProvidedSchemas { get; } = [];
    private static FakeHost? s_current;
    public RmHostApi* Api => _api;

    /// <summary>Every caller id an invoke arrived with, in order.</summary>
    public static List<nint> Callers { get; } = [];

    private readonly string _schema;

    /// <summary>A host exporting the server contracts, or another table and schema.</summary>
    public FakeHost(Func<FakeHost, Dictionary<ulong, RmDispatch>>? table = null, string? schema = null)
    {
        s_table = table?.Invoke(this) ?? global::ReadyM.Abi.Server.SdkExports.Build(Log, Clock, Players, Timers);
        if (table is null)
        {
            foreach (var (fn, dispatch) in global::ReadyM.Abi.Server.SdkExports.For(Ecs))
                s_table[fn] = dispatch;
        }
        SdkHostCallback.Sink = this;
        _schema = schema ?? global::ReadyM.Abi.Server.SdkSchema.Lua;
        Callers.Clear();
        _api = (RmHostApi*)NativeMemory.AllocZeroed((nuint)sizeof(RmHostApi));
        _api->AbiVersion = RmHostApi.CurrentVersion;
        _api->Size = (uint)sizeof(RmHostApi);
        _api->Invoke = &Invoke;
        _api->Provide = &Provide;
        s_current = this;
    }

    public void Dispose()
    {
        Ecs.Dispose();
        NativeMemory.Free(_api);
    }

    [UnmanagedCallersOnly]
    private static int Invoke(RmCall* call)
    {
        Callers.Add(call->Caller);
        if (s_table.TryGetValue(call->Fn, out var dispatch))
            return dispatch(call);

        // Another mod's export: through its runtime's call, as the relay routes it
        var host = s_current!;
        return host.Routes.TryGetValue(call->Fn, out var provider) && host._runtimes.TryGetValue(provider, out var runtime)
            ? ((RmRuntimeApi*)runtime)->Call(provider, 0, call)
            : SdkCallSupport.Fail(call, RmStatus.UnknownFunction, $"No function {call->Fn:x16}");
    }

    [UnmanagedCallersOnly]
    private static int Provide(nint caller, ulong* fns, int count, byte* schema, int schemaLength, RmError* error)
    {
        var host = s_current!;
        for (var i = 0; i < count; i++)
            host.Routes[fns[i]] = caller;
        var chunks = host.ProvidedSchemas.TryGetValue(caller, out var list) ? list : host.ProvidedSchemas[caller] = [];
        chunks.Add(Encoding.UTF8.GetString(schema, schemaLength));
        return RmStatus.Ok;
    }

    /// <summary>The SDK's schema composed with what the given instances provided, as the relay builds a Lua part's.</summary>
    public string SchemaWith(params nint[] providers) =>
        SdkSchemaComposer.Compose([_schema, .. providers.SelectMany(p => ProvidedSchemas.GetValueOrDefault(p) ?? [])]);

    /// <summary>create, with the mod info as UTF-8 borrowed for the call, as the relay passes it.</summary>
    public (nint Instance, int Code, string Message) Create(RmRuntimeApi* runtime, string id, string root, string? entry, string? schemaOverride = null)
    {
        var strings = new List<nint>();
        byte* Utf8(string? s)
        {
            if (s is null) return null;
            var p = Marshal.StringToCoTaskMemUTF8(s);
            strings.Add(p);
            return (byte*)p;
        }

        try
        {
            var schema = Encoding.UTF8.GetBytes(schemaOverride ?? _schema);
            fixed (byte* schemaPtr = schema)
            {
                var info = new RmModInfo { Id = Utf8(id), Root = Utf8(root), Entry = Utf8(entry), Schema = schemaPtr, SchemaLen = schema.Length };
                RmError error = default;
                var instance = runtime->Create(_api, &info, &error);
                if (instance != 0)
                    _runtimes[instance] = (nint)runtime;
                return (instance, error.Code, error.GetMessage());
            }
        }
        finally
        {
            strings.ForEach(Marshal.FreeCoTaskMem);
        }
    }

    public void Destroy(RmRuntimeApi* runtime, nint instance)
    {
        _runtimes.Remove(instance);
        runtime->Destroy(instance);
    }

    public void Call(nint caller, long reference, RmValue* args, int argc)
    {
        RmError error = default;
        var call = new RmCall { Fn = 0, Caller = caller, Argc = argc, Args = args, Error = &error };
        if (((RmRuntimeApi*)_runtimes[caller])->Call(caller, reference, &call) != RmStatus.Ok)
            CallbackErrors.Add(error.GetMessage());
    }

    public bool IsAlive(nint caller) => _runtimes.ContainsKey(caller);

    /// <summary>Every release the host's side made, as caller/ref.</summary>
    public List<string> Released { get; } = [];

    public void Release(nint caller, long reference)
    {
        Released.Add($"{caller}/{reference}");
        ((RmRuntimeApi*)_runtimes[caller])->Release(caller, reference);
    }

    public (int Status, string Message) Phase(RmRuntimeApi* runtime, nint instance, RmPhase phase)
    {
        RmError error = default;
        var status = runtime->Phase(instance, phase, &error);
        Ecs.TellCreated();   // as the relay: creates are told when the mod returns to the host
        return (status, error.GetMessage());
    }

    public sealed class RecordingLog : ILog
    {
        public List<string> Lines { get; } = [];
        public void Info(string message) => Lines.Add(message);
        public void Warn(string message) => Lines.Add("WARN " + message);
        public void Error(string message) => Lines.Add("ERROR " + message);
    }

    public sealed class FakePlayers : IPlayers
    {
        private readonly SortedDictionary<int, (bool Joined, Action<uint> Handler)> _subscriptions = [];
        private int _next;

        public List<uint> Kicked { get; } = [];
        public int Count() => 3;
        public void Kick(uint player) => Kicked.Add(player);
        public string GetReadyMId(uint player) => player == 7 ? "4f2c-readym-id" : "";
        public int OnJoined(Action<uint> handler) => Add(true, handler);
        public int OnLeft(Action<uint> handler) => Add(false, handler);

        public void Off(int subscription)
        {
            var handler = _subscriptions[subscription].Handler;
            _subscriptions.Remove(subscription);
            if (SdkHostCallback.TryGet(handler, out var callback))
                callback.Release();
        }

        public int Subscriptions => _subscriptions.Count;
        public void Join(uint player) => Raise(true, player);
        public void Leave(uint player) => Raise(false, player);

        private int Add(bool joined, Action<uint> handler)
        {
            _subscriptions[++_next] = (joined, handler);
            return _next;
        }

        private void Raise(bool joined, uint player)
        {
            foreach (var handler in _subscriptions.Values.Where(s => s.Joined == joined).Select(s => s.Handler).ToList())
                handler(player);
        }
    }

    public sealed class FakeTimers : ITimers
    {
        public List<(double Seconds, Action Callback)> Pending { get; } = [];
        public void After(double seconds, Action callback) => Pending.Add((seconds, callback));

        /// <summary>Fires every pending callback once and releases it, as the relay does.</summary>
        public void FireAll()
        {
            var due = Pending.ToList();
            Pending.Clear();
            foreach (var (_, callback) in due)
            {
                callback();
                if (SdkHostCallback.TryGet(callback, out var handle))
                    handle.Release();
            }
        }
    }

    public sealed class FakeClock : INetworkTime
    {
        public uint Now { get; set; }
        public uint GetCurrentTime() => Now;
    }
}
