namespace ReadyM.Abi;

/// <summary>Where the host's side sends a mod's function back: the host implements it over its runtimes.</summary>
public unsafe interface IRmCallbackSink
{
    /// <summary>Runs the caller's function through its runtime's Call; a failure is the sink's to report.</summary>
    void Call(nint caller, long reference, RmValue* args, int argc);

    /// <summary>Whether the caller's instance still exists.</summary>
    bool IsAlive(nint caller);

    void Release(nint caller, long reference);
}

/// <summary>
/// A mod's function as the host's side holds it, made by the generated dispatch for an Action parameter. Calling it
/// after its mod is gone does nothing.
/// </summary>
public sealed unsafe class SdkHostCallback(nint caller, long reference)
{
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Delegate, SdkHostCallback> ByDelegate = new();

    /// <summary>Set by the host once, before any mod runs.</summary>
    public static IRmCallbackSink? Sink { get; set; }

    /// <summary>Ties the delegate the generated dispatch built to the callback it calls, for TryGet.</summary>
    public static void Remember(Delegate handler, SdkHostCallback callback) => ByDelegate.AddOrUpdate(handler, callback);

    /// <summary>The mod function behind a delegate the host received, so the host can see its owner or release it.</summary>
    public static bool TryGet(Delegate handler, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out SdkHostCallback? callback)
        => ByDelegate.TryGetValue(handler, out callback);

    public nint Caller { get; } = caller;
    public long Reference { get; } = reference;
    public bool IsAlive => Sink?.IsAlive(Caller) == true;

    public void Invoke(RmValue* args, int argc)
    {
        if (Sink is { } sink && sink.IsAlive(Caller))
            sink.Call(Caller, Reference, args, argc);
    }

    /// <summary>The host is done with it: a one-shot timer that fired, a handler removed.</summary>
    public void Release()
    {
        if (Sink is { } sink && sink.IsAlive(Caller))
            sink.Release(Caller, Reference);
    }
}
