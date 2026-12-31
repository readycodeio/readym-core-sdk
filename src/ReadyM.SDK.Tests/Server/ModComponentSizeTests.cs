using System.Runtime.InteropServices;
using LiteNetLib;
using LiteNetLib.Utils;
using Microsoft.Extensions.Logging;
using ReadyM.Api.Multiplayer.ECS.Registry;
using ReadyM.Api.Multiplayer.Interop;
using ReadyM.Api.Multiplayer.Serialization;
using ReadyM.Native.Container;
using ReadyM.Native.LowLevel;
using ReadyM.Relay.Server.Sdk.Ecs;
using ReadyM.Relay.Server.Sdk.Ecs.Components;
using ReadyM.SDK.TestHarness;
using ReadyM.SDK.Tests.Client.Fixtures;

namespace ReadyM.SDK.Tests.Server;

/// <summary>
/// The relay hands a mod's component everything left in the message. The limit is on the component, not on what follows it.
/// </summary>
public sealed unsafe class ModComponentSizeTests : IDisposable
{
    private const int Limit = ModNetworkedComponentRegistry.MaxComponentBytes;

    private readonly RegistryLog _log = new();
    private readonly ModNetworkedComponentRegistry _registry;
    private readonly TypedComponentHeap<CollectionsComponent> _heap = new(1, new FailOnErrorLogger());
    private ModNetworkedComponentInfo _component;

    public ModComponentSizeTests()
    {
        _registry = new ModNetworkedComponentRegistry(
            [new Registration()], _log, new StubChangeTracking(), new StubInternedStrings(), new FakeNetworkedEntities());

        RegisterModNetworkedComponentDelegate register = (info, _, _) => _component = info;
        CompleteModComponentRegistrationDelegate complete = () => { };
        _registry.Bind(new ModNetworkedComponentRegistry.NativeBinding
        {
            RegisterModComponent = Marshal.GetFunctionPointerForDelegate(register),
            Complete = Marshal.GetFunctionPointerForDelegate(complete),
        });
        GC.KeepAlive(register);
        GC.KeepAlive(complete);

        Assert.True(Read(delta: false, Written(delta: false, 5, 6), apply: true) > 0);
    }

    public void Dispose()
    {
        Stored.Dispose();
        _heap.Dispose();
        _registry.Dispose();
    }

    private ref CollectionsComponent Stored => ref _heap.GetRef(0);

    private int[] StoredHits => [.. Enumerable.Range(0, Stored.HitsCount).Select(i => Stored.GetHits(i))];

    private int Read(bool delta, byte[] message, bool apply)
    {
        var heap = apply ? _heap.GetPointers().Self : IntPtr.Zero;
        fixed (byte* bytes = message)
        {
            return delta
                ? Marshal.GetDelegateForFunctionPointer<ReadDeltaDelegate>(_component.ReadDelta)(heap, 0, bytes, message.Length, 0, 1, 0, 0, 0)
                : Marshal.GetDelegateForFunctionPointer<ReadSnapshotDelegate>(_component.ReadSnapshot)(heap, 0, bytes, message.Length);
        }
    }

    private static byte[] Written(bool delta, params int[] hits)
    {
        var context = new NetworkSerializationContext(new StubInternedStrings(), new FakeNetworkedEntities(), new FailOnErrorLogger(), "sender");
        var list = new NativeList<int>(hits.Length, AllocatorKind.Default);
        foreach (var hit in hits)
            list.Add(hit);
        var component = new CollectionsComponent();
        component.SetHits(list);
        list.Dispose();
        var scores = new NativeDictionary<int, float, IntHash>(1, AllocatorKind.Default);
        component.SetScores(scores);
        scores.Dispose();

        var writer = new NetDataWriter();
        if (delta)
            component.WriteDelta(writer, in context);
        else
            component.WriteNetwork(writer, in context);
        component.Dispose();
        return writer.CopyData();
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(true, false)]
    public void A_small_component_in_front_of_more_than_the_limit_is_read(bool delta, bool apply)
    {
        var component = Written(delta, 7, 8, 9);

        var read = Read(delta, [.. component, .. new byte[Limit + 1]], apply);

        Assert.Equal(component.Length, read);
        Assert.Equal(apply ? [7, 8, 9] : [5, 6], StoredHits);
        Assert.Empty(_log.Inner.Errors);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(true, false)]
    public void A_component_over_the_limit_is_dropped_with_an_error_and_the_old_value_stays(bool delta, bool apply)
    {
        var tooLarge = Written(delta, new int[Limit / sizeof(int)]);
        Assert.True(tooLarge.Length > Limit);

        Assert.Equal(-1, Read(delta, tooLarge, apply));

        Assert.Equal([5, 6], StoredHits);
        var error = Assert.Single(_log.Inner.Errors);
        Assert.Contains(typeof(CollectionsComponent).FullName!, error);
        Assert.Contains($"larger than {Limit} bytes", error);

        // The next message is read as if nothing happened
        var next = Written(delta, 7, 8, 9);
        Assert.Equal(next.Length, Read(delta, next, apply: true));
        Assert.Equal([7, 8, 9], StoredHits);
    }

    private sealed class Registration : INetworkedComponentRegistration
    {
        public void Register(INetworkedComponentRegistry registry)
            => registry.RegisterComponent<CollectionsComponent>(DeliveryMethod.ReliableOrdered);
    }

    private sealed class RegistryLog : ILogger<ModNetworkedComponentRegistry>
    {
        public ErrorRecordingLogger Inner { get; } = new();

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => Inner.Log(logLevel, eventId, state, exception, formatter);
    }
}
