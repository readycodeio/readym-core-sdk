using ReadyM.Api.Multiplayer.RPC;
using ReadyM.Relay.Server.Sdk.Rpc;
using ReadyM.SDK.Attributes;
using ReadyM.SDK.Client.Entities;
using ReadyM.SDK.Events;
using ReadyM.SDK.Tests.ExternalMod;

namespace ReadyM.SDK.Tests.Mods;

/// <summary>What a throwing method of these fixtures throws, so a test knows it from any other error.</summary>
public sealed class ModBugException(string method) : Exception(method);

/// <summary>Throws from each of its own methods once armed: it is in every client test's container.</summary>
[Service]
public sealed partial class Faulty
{
    public bool Armed { get; set; }

    private void Start() => Throw(nameof(Start));

    private void OnEnabled() => Throw(nameof(OnEnabled));

    private void OnDisabled() => Throw(nameof(OnDisabled));

    [UpdateOrder(-1000)]
    private void Update() => Throw(nameof(Update));

    private void Throw(string method)
    {
        if (Armed)
            throw new ModBugException(method);
    }
}

/// <summary>Declares a create and a delete handler that throw.</summary>
[Archetype(Networked = false)]
public readonly partial struct Brittle
{
    public partial int Cracks { get; set; }

    [CreateHandler]
    private void OnCreated() => throw new ModBugException(nameof(OnCreated));

    [DeleteHandler]
    private void OnDeleted() => throw new ModBugException(nameof(OnDeleted));
}

/// <summary>Watches a brittle entity come and go, and throws each time.</summary>
[Service]
public sealed partial class BrittleBreaker
{
    [CreateHandler(typeof(Brittle))]
    private void Came(Brittle brittle) => throw new ModBugException(nameof(Came));

    [DeleteHandler(typeof(Brittle))]
    private void Went(Brittle brittle) => throw new ModBugException(nameof(Went));
}

/// <summary>Watches the same, registered after the one that throws.</summary>
[Service]
public sealed partial class BrittleCounter
{
    public int Came { get; private set; }

    public int Went { get; private set; }

    [CreateHandler(typeof(Brittle))]
    private void Count(Brittle brittle) => Came++;

    [DeleteHandler(typeof(Brittle))]
    private void Discount(Brittle brittle) => Went++;
}

/// <summary>Throws at the stage the event names.</summary>
public sealed class ShoutBreaker
{
    /// <summary>Has the Apply that skips the raising client throw, rather than the plain one.</summary>
    public const int InSkippingApply = 100;

    [EventHandler(Stage.Validate)]
    public void Check(in ShoutEvent e) => ThrowAt(Stage.Validate, in e, nameof(Check));

    [EventHandler(Stage.Filter)]
    public void Soften(ref ShoutEvent e) => ThrowAt(Stage.Filter, in e, nameof(Soften));

    [EventHandler(Stage.Apply)]
    public void Shake(in ShoutEvent e) => ThrowAt(Stage.Apply, in e, nameof(Shake));

    [EventHandler(Stage.Observe)]
    public void Note(in ShoutEvent e) => ThrowAt(Stage.Observe, in e, nameof(Note));

    [EventHandler(Stage.Apply, SkipOnRaisingClient = true)]
    public void Echo(in ShoutEvent e) => ThrowAt((Stage)InSkippingApply, in e, nameof(Echo));

    [EventHandler(Stage.Rejected)]
    public void Sulk(in ShoutEvent e, ShoutReject reason) => ThrowAt(Stage.Rejected, in e, nameof(Sulk));

    private static void ThrowAt(Stage stage, in ShoutEvent e, string method)
    {
        if (e.ThrowsAt == (int)stage)
            throw new ModBugException(method);
    }
}

public sealed class ShoutListener
{
    public List<Stage> Ran { get; } = [];

    [EventHandler(Stage.Validate)]
    public void Check(in ShoutEvent e, EventContext context)
    {
        Ran.Add(Stage.Validate);

        if (e.ThrowsAt == (int)Stage.Rejected)
            context.Cancel(ShoutReject.TooLoud);
    }

    [EventHandler(Stage.Apply)]
    public void Apply(in ShoutEvent e) => Ran.Add(Stage.Apply);

    [EventHandler(Stage.Observe)]
    public void Observe(in ShoutEvent e) => Ran.Add(Stage.Observe);

    [EventHandler(Stage.Rejected)]
    public void Refused(in ShoutEvent e, ShoutReject reason) => Ran.Add(Stage.Rejected);
}

[RpcHandlersFor(typeof(BellRpcContracts))]
public sealed partial class ClientBell : RpcBase
{
    public int Rung { get; private set; }

    partial void OnRing(int times) => Rung = times > 0 ? times : throw new ModBugException(nameof(OnRing));
}

[RpcHandlersFor(typeof(BellRpcContracts))]
public sealed partial class ServerBell : ServerRpcHandlersBase
{
    public int Rung { get; private set; }

    partial void OnRing(RpcContext context, int times)
        => Rung = times > 0 ? times : throw new ModBugException(nameof(OnRing));
}
