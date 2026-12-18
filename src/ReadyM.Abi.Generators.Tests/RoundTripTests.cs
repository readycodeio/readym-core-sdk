using System.Runtime.InteropServices;
using System.Text;
using ReadyM.Abi;

namespace ReadyM.Abi.Generators.Tests;

// The generated proxy and dispatch for this project's own contracts, called through a real unmanaged invoke: every
// value kind both ways, strings of any length, a throwing implementation, bad arguments and an unknown id.
public sealed unsafe class RoundTripTests : IDisposable
{
    // An [UnmanagedCallersOnly] invoke cannot capture, so the table is static; xunit runs one class's tests in sequence
    private static Dictionary<ulong, RmDispatch> s_table = [];

    private readonly RmHostApi* _host;
    private readonly FakeCalc _calc = new();
    private readonly FakeTextSink _text = new();
    private readonly FakeTicker _ticker = new();

    public RoundTripTests()
    {
        s_table = SdkExports.Build(_calc, _text, _ticker);
        SdkHostCallback.Sink = new DirectSink();
        _host = (RmHostApi*)NativeMemory.AllocZeroed((nuint)sizeof(RmHostApi));
        _host->AbiVersion = RmHostApi.CurrentVersion;
        _host->Size = (uint)sizeof(RmHostApi);
        _host->Invoke = &Invoke;
    }

    public void Dispose() => NativeMemory.Free(_host);

    [UnmanagedCallersOnly]
    private static int Invoke(RmCall* call) =>
        s_table.TryGetValue(call->Fn, out var dispatch)
            ? dispatch(call)
            : SdkCallSupport.Fail(call, RmStatus.UnknownFunction, $"No function {call->Fn:x16}");

    private ICalc Calc => (ICalc)Proxy(typeof(ICalc));
    private ITextSink Text => (ITextSink)Proxy(typeof(ITextSink));
    private ITicker Ticker => (ITicker)Proxy(typeof(ITicker));

    [Fact]
    public void A_function_crosses_to_the_host_as_a_real_delegate_that_calls_back_with_its_arguments()
    {
        var seen = new List<string>();
        Ticker.Every((n, flag) => seen.Add($"{n}:{flag}"));

        _ticker.Handler!(5, true);
        _ticker.Handler!(-1, false);

        Assert.Equal(["5:True", "-1:False"], seen);
    }

    [Fact]
    public void The_host_sees_whose_function_it_holds_and_once_released_it_is_never_called_again()
    {
        var calls = 0;
        Ticker.Once(() => calls++);

        Assert.True(SdkHostCallback.TryGet(_ticker.Callback!, out var callback));
        Assert.Equal(77, callback.Caller);
        _ticker.Callback!();
        callback.Release();
        _ticker.Callback!();

        Assert.Equal(1, calls);
    }

    private object Proxy(Type contract)
    {
        Assert.True(SdkProxies.TryCreate(contract, _host, caller: 77, out var proxy));
        return proxy!;
    }

    [Fact]
    public void Every_number_kind_and_bool_crosses_both_ways_unchanged()
    {
        Assert.Equal(-1_999_999_996, Calc.Add(int.MinValue + 1, 147_483_651));
        Assert.Equal(long.MaxValue - 1, Calc.Scale(long.MaxValue / 2, 2));
        Assert.Equal(0x0000_000Fu, Calc.Flip(0xFFFF_FFF0u));
        Assert.Equal(-0.75, Calc.Half(-1.5));
        Assert.True(Calc.Not(false));
        Assert.False(Calc.Not(true));

        Assert.Equal(
            ["Add(-2147483647, 147483651)", "Scale(4611686018427387903, 2)", "Flip(4294967280)", "Half(-1.5)", "Not(False)", "Not(True)"],
            _calc.Calls);
    }

    [Fact]
    public void Strings_cross_as_utf8_whatever_their_characters_and_emptiness()
    {
        Text.Note("zażółć gęślą jaźń 🦀", 3);
        Text.Pair("", "second");

        Assert.Equal(["Note(zażółć gęślą jaźń 🦀, 3)", "Pair(, second)"], _text.Calls);
    }

    [Fact]
    public void A_returned_string_crosses_back_whole_and_each_return_is_its_own()
    {
        var first = Text.Describe("zażółć", 2);
        var second = Text.Describe(new string('x', 5000), 1);

        Assert.Equal("zażółć × 2 ✓", first);
        Assert.Equal(new string('x', 5000) + " × 1 ✓", second);
    }

    [Fact]
    public void A_string_longer_than_any_stack_buffer_crosses_whole()
    {
        var text = string.Concat(Enumerable.Repeat("ą0123456789", 500));

        Text.Note(text, 1);

        Assert.Equal($"Note({text}, 1)", Assert.Single(_text.Calls));
    }

    [Fact]
    public void A_throwing_implementation_becomes_an_SdkException_with_its_type_and_message()
    {
        _calc.Throw = new InvalidOperationException("the calculator is broken");

        var e = Assert.Throws<SdkException>(() => Calc.Add(1, 2));

        Assert.Equal(RmStatus.Error, e.Code);
        Assert.Equal("InvalidOperationException: the calculator is broken", e.Message);
    }

    [Fact]
    public void A_null_string_is_refused_before_anything_crosses()
    {
        Assert.Throws<ArgumentNullException>(() => Text.Note(null!, 1));
        Assert.Empty(_text.Calls);
    }

    [Fact]
    public void A_call_with_other_argument_kinds_is_refused_with_the_expected_signature()
    {
        var args = stackalloc RmValue[2];
        args[0] = RmValue.I64(1);
        args[1] = RmValue.I32(2);
        var rets = stackalloc RmValue[1];
        RmError error = default;
        var call = new RmCall { Fn = SdkFn.ICalc_Add, Caller = 1, Argc = 2, Retc = 1, Args = args, Rets = rets, Error = &error };

        var status = s_table[SdkFn.ICalc_Add](&call);

        Assert.Equal(RmStatus.BadArgument, status);
        Assert.Equal(RmStatus.BadArgument, error.Code);
        Assert.Equal("ICalc.Add(i32, i32) returning i32 was called with other arguments", error.GetMessage());
        Assert.Empty(_calc.Calls);
    }

    [Fact]
    public void A_call_with_no_room_for_the_return_is_refused()
    {
        var args = stackalloc RmValue[1];
        args[0] = RmValue.U32(5);
        RmError error = default;
        var call = new RmCall { Fn = SdkFn.ICalc_Flip, Argc = 1, Retc = 0, Args = args, Rets = null, Error = &error };

        Assert.Equal(RmStatus.BadArgument, s_table[SdkFn.ICalc_Flip](&call));
        Assert.Empty(_calc.Calls);
    }

    [Fact]
    public void An_unknown_function_id_raises_the_hosts_message()
    {
        var host = _host;
        var e = Assert.Throws<SdkException>(() => InvokeUnknown(host));

        Assert.Equal(RmStatus.UnknownFunction, e.Code);
        Assert.Equal("No function 0000000000001234", e.Message);
    }

    [Fact]
    public void TryCreate_knows_exactly_the_exported_contracts()
    {
        Assert.IsType<ICalcProxy>(Proxy(typeof(ICalc)));
        Assert.IsType<ITextSinkProxy>(Proxy(typeof(ITextSink)));
        Assert.False(SdkProxies.TryCreate(typeof(IDisposable), _host, 0, out var none));
        Assert.Null(none);
    }

    [Fact]
    public void Function_ids_are_fnv1a_of_the_full_signature()
    {
        Assert.Equal(SdkFn.ICalc_Add, Fnv("ReadyM.Abi.Generators.Tests.ICalc.Add(System.Int32,System.Int32)"));
        Assert.Equal(SdkFn.ITextSink_Pair, Fnv("ReadyM.Abi.Generators.Tests.ITextSink.Pair(System.String,System.String)"));
        // pinned: a change to the hash or the signature format would silently break every mod built before it
        Assert.Equal(0x7bafe50fbb9caf78UL, Fnv("ReadyM.Abi.Server.ILog.Info(System.String)"));
    }

    [Fact]
    public void The_schema_lists_every_module_and_function_with_its_id_and_kinds()
    {
        var expected = $$"""
            return {
              calc = {
                add = { fn = 0x{{SdkFn.ICalc_Add:x16}}, params = { "i32", "i32" }, ret = "i32" },
                scale = { fn = 0x{{SdkFn.ICalc_Scale:x16}}, params = { "i64", "i32" }, ret = "i64" },
                flip = { fn = 0x{{SdkFn.ICalc_Flip:x16}}, params = { "u32" }, ret = "u32" },
                half = { fn = 0x{{SdkFn.ICalc_Half:x16}}, params = { "f64" }, ret = "f64" },
                not_ = { fn = 0x{{SdkFn.ICalc_Not:x16}}, params = { "bool" }, ret = "bool" },
              },
              text_sink = {
                note = { fn = 0x{{SdkFn.ITextSink_Note:x16}}, params = { "str", "i32" }, ret = "void" },
                pair = { fn = 0x{{SdkFn.ITextSink_Pair:x16}}, params = { "str", "str" }, ret = "void" },
                describe = { fn = 0x{{SdkFn.ITextSink_Describe:x16}}, params = { "str", "i32" }, ret = "str" },
              },
              ticker = {
                every = { fn = 0x{{SdkFn.ITicker_Every:x16}}, params = { "fn(i32,bool)" }, ret = "void" },
                once = { fn = 0x{{SdkFn.ITicker_Once:x16}}, params = { "fn()" }, ret = "void" },
              },
            }
            """;

        Assert.Equal(expected.Replace("\r\n", "\n"), SdkSchema.Lua.Replace("\r\n", "\n"));
    }

    private static void InvokeUnknown(RmHostApi* host)
    {
        var call = new RmCall { Fn = 0x1234, Argc = 0 };
        SdkCallSupport.Invoke(host, &call);
    }

    private static ulong Fnv(string text)
    {
        var hash = 0xcbf29ce484222325UL;
        foreach (var b in Encoding.UTF8.GetBytes(text))
            hash = (hash ^ b) * 0x100000001b3UL;
        return hash;
    }

    private sealed class FakeCalc : ICalc
    {
        public List<string> Calls { get; } = [];
        public Exception? Throw { get; set; }

        private T Record<T>(string call, T result)
        {
            if (Throw is not null) throw Throw;
            Calls.Add(call);
            return result;
        }

        public int Add(int a, int b) => Record(FormattableString.Invariant($"Add({a}, {b})"), unchecked(a + b));
        public long Scale(long value, int by) => Record(FormattableString.Invariant($"Scale({value}, {by})"), value * by);
        public uint Flip(uint value) => Record(FormattableString.Invariant($"Flip({value})"), ~value);
        public double Half(double value) => Record(FormattableString.Invariant($"Half({value})"), value / 2);
        public bool Not(bool value) => Record(FormattableString.Invariant($"Not({value})"), !value);
    }

    private sealed class FakeTicker : ITicker
    {
        public Action<int, bool>? Handler { get; private set; }
        public Action? Callback { get; private set; }
        public void Every(Action<int, bool> handler) => Handler = handler;
        public void Once(Action callback) => Callback = callback;
    }

    // As the C# runtime's Call does: straight to the registered function; an unknown id is a function released
    private sealed class DirectSink : IRmCallbackSink
    {
        public void Call(nint caller, long reference, RmValue* args, int argc) => SdkCallbacks.TryInvoke(reference, args, argc);
        public bool IsAlive(nint caller) => true;
        public void Release(nint caller, long reference) => SdkCallbacks.Release(reference);
    }

    private sealed class FakeTextSink : ITextSink
    {
        public List<string> Calls { get; } = [];
        public void Note(string text, int count) => Calls.Add($"Note({text}, {count})");
        public void Pair(string first, string second) => Calls.Add($"Pair({first}, {second})");
        public string Describe(string name, int count) => $"{name} × {count} ✓";
    }
}
