using System.Runtime.InteropServices;
using Friflo.Engine.ECS;
using LiteNetLib;
using LiteNetLib.Utils;
using Microsoft.Extensions.Logging;
using ReadyM.Api.Idents;
using ReadyM.Api.Multiplayer.ECS.Registry;
using ReadyM.Api.Multiplayer.ECS.Values;
using ReadyM.Api.Multiplayer.Interop;
using ReadyM.Relay.Server.Sdk.Ecs;
using ReadyM.Relay.Server.Sdk.Ecs.Components;
using ReadyM.SDK.TestHarness;
using ReadyM.SDK.Tests.Client.Fixtures;

namespace ReadyM.SDK.Tests.Server;

/// <summary>A mod's component that stores an entity, through the pointers the relay writes and reads it with.</summary>
public sealed unsafe class ModStoredEntityTests : IDisposable
{
    private static readonly NetworkId Id = new(new PlayerId(7), 3);
    private static readonly RawEntity Entity = RawEntities.From(12, 2);

    private readonly FakeNetworkedEntities _entities = new();
    private readonly RegistryLog _log = new();
    private readonly ModNetworkedComponentRegistry _registry;
    private readonly TypedComponentHeap<StoredEntityComponent> _heap = new(1, new FailOnErrorLogger());
    private ModNetworkedComponentInfo _component;

    public ModStoredEntityTests()
    {
        _registry = new ModNetworkedComponentRegistry(
            [new Registration()], _log, new StubChangeTracking(), new StubInternedStrings(), _entities);

        RegisterModNetworkedComponentDelegate register = (info, _, _) => _component = info;
        CompleteModComponentRegistrationDelegate complete = () => { };
        _registry.Bind(new ModNetworkedComponentRegistry.NativeBinding
        {
            RegisterModComponent = Marshal.GetFunctionPointerForDelegate(register),
            Complete = Marshal.GetFunctionPointerForDelegate(complete),
        });
        GC.KeepAlive(register);
        GC.KeepAlive(complete);
    }

    public void Dispose()
    {
        _heap.Dispose();
        _registry.Dispose();
    }

    private IntPtr Heap => _heap.GetPointers().Self;

    private RawEntity Stored => _heap.GetRef(0).Target;

    private byte[] Write(bool delta)
    {
        var buffer = new byte[4096];
        fixed (byte* bytes = buffer)
        {
            var length = delta
                ? Marshal.GetDelegateForFunctionPointer<WriteDeltaDelegate>(_component.WriteDelta)(Heap, 0, bytes, buffer.Length)
                : Marshal.GetDelegateForFunctionPointer<WriteSnapshotDelegate>(_component.WriteSnapshot)(Heap, 0, bytes, buffer.Length);
            return buffer[..length];
        }
    }

    private void Read(bool delta, byte[] message, bool apply)
        => Assert.Equal(message.Length, ReadBytes(delta, message, apply));

    private int ReadBytes(bool delta, byte[] message, bool apply)
    {
        var heap = apply ? Heap : IntPtr.Zero;
        // An empty array has no address to take
        fixed (byte* bytes = message.Length == 0 ? new byte[1] : message)
        {
            return delta
                ? Marshal.GetDelegateForFunctionPointer<ReadDeltaDelegate>(_component.ReadDelta)(heap, 0, bytes, message.Length, 0, 1, 0, 0, 0)
                : Marshal.GetDelegateForFunctionPointer<ReadSnapshotDelegate>(_component.ReadSnapshot)(heap, 0, bytes, message.Length);
        }
    }

    private static byte[] Naming(bool delta, NetworkId id)
    {
        var writer = new NetDataWriter();
        if (delta)
            writer.Put((byte)1);

        writer.Put(id);
        return writer.CopyData();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_stored_entity_is_written_as_its_network_id_and_read_back(bool delta)
    {
        _entities.Add(Id, Entity);
        _heap.GetRef(0).Target = Entity;

        var message = Write(delta);
        Assert.Equal(Naming(delta, Id), message);

        _heap.GetRef(0) = default;
        Read(delta, message, apply: true);
        Assert.Equal(Entity, Stored);
        Assert.Empty(_log.Inner.Errors);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_missing_entity_is_one_error_and_none_is_stored(bool delta)
    {
        _heap.GetRef(0).Target = Entity;

        Read(delta, Naming(delta, Id), apply: true);

        Assert.Equal(default, Stored);
        var error = Assert.Single(_log.Inner.Errors);
        Assert.Contains(nameof(StoredEntityComponent), error);
        Assert.Contains(Id.ToString(), error);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Reading_past_the_component_looks_nothing_up_and_logs_nothing(bool delta)
    {
        Read(delta, Naming(delta, Id), apply: false);

        Assert.Equal(0, _entities.Lookups);
        Assert.Empty(_log.Inner.Errors);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_message_cut_anywhere_answers_minus_one_and_leaves_the_component_as_it_was(bool delta)
    {
        // The whole message first: what is missing from a short one must not come from it
        _entities.Add(Id, Entity);
        var message = Naming(delta, Id);
        Read(delta, message, apply: true);
        var before = RawEntities.From(99, 1);
        _heap.GetRef(0).Target = before;

        for (var length = 0; length < message.Length; length++)
        {
            Assert.Equal(-1, ReadBytes(delta, message[..length], apply: true));
            Assert.Equal(-1, ReadBytes(delta, message[..length], apply: false));
            Assert.Equal(before, Stored);
        }

        Assert.Empty(_log.Inner.Errors);
    }

    private sealed class Registration : INetworkedComponentRegistration
    {
        public void Register(INetworkedComponentRegistry registry)
            => registry.RegisterComponent<StoredEntityComponent>(DeliveryMethod.ReliableOrdered);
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
