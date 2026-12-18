using System.Runtime.InteropServices;
using System.Text;
using ReadyM.Abi;
using ReadyM.Abi.Server;

namespace ReadyM.Abi.Runtime.Tests;

/// <summary>
/// A host for runtime tests: the generated dispatch over a recording log and a settable clock, behind a real unmanaged
/// invoke, and create, phase and destroy through a runtime's function table. One per test; tests using it run in sequence.
/// </summary>
internal sealed unsafe class FakeHost : IDisposable
{
    // An [UnmanagedCallersOnly] invoke cannot capture
    private static Dictionary<ulong, RmDispatch> s_table = [];

    private readonly RmHostApi* _api;
    private readonly List<nint> _callers = [];

    public RecordingLog Log { get; } = new();
    public FakeClock Clock { get; } = new();
    public RmHostApi* Api => _api;

    /// <summary>Every caller id an invoke arrived with, in order.</summary>
    public static List<nint> Callers { get; } = [];

    public FakeHost()
    {
        s_table = SdkExports.Build(Log, Clock);
        Callers.Clear();
        _api = (RmHostApi*)NativeMemory.AllocZeroed((nuint)sizeof(RmHostApi));
        _api->AbiVersion = RmHostApi.CurrentVersion;
        _api->Size = (uint)sizeof(RmHostApi);
        _api->Invoke = &Invoke;
    }

    public void Dispose() => NativeMemory.Free(_api);

    [UnmanagedCallersOnly]
    private static int Invoke(RmCall* call)
    {
        Callers.Add(call->Caller);
        return s_table.TryGetValue(call->Fn, out var dispatch)
            ? dispatch(call)
            : SdkCallSupport.Fail(call, RmStatus.UnknownFunction, $"No function {call->Fn:x16}");
    }

    /// <summary>create, with the mod info as UTF-8 borrowed for the call, as the relay passes it.</summary>
    public (nint Instance, int Code, string Message) Create(RmRuntimeApi* runtime, string id, string root, string? entry)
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
            var schema = Encoding.UTF8.GetBytes(SdkSchema.Lua);
            fixed (byte* schemaPtr = schema)
            {
                var info = new RmModInfo { Id = Utf8(id), Root = Utf8(root), Entry = Utf8(entry), Schema = schemaPtr, SchemaLen = schema.Length };
                RmError error = default;
                var instance = runtime->Create(_api, &info, &error);
                return (instance, error.Code, error.GetMessage());
            }
        }
        finally
        {
            strings.ForEach(Marshal.FreeCoTaskMem);
        }
    }

    public (int Status, string Message) Phase(RmRuntimeApi* runtime, nint instance, RmPhase phase)
    {
        RmError error = default;
        var status = runtime->Phase(instance, phase, &error);
        return (status, error.GetMessage());
    }

    public sealed class RecordingLog : ILog
    {
        public List<string> Lines { get; } = [];
        public void Info(string message) => Lines.Add(message);
    }

    public sealed class FakeClock : INetworkTime
    {
        public uint Now { get; set; }
        public uint GetCurrentTime() => Now;
    }
}
