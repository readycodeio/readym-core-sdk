using System.ComponentModel;
using LiteNetLib.Utils;
using ReadyM.Api.Idents;
using ReadyM.Api.Multiplayer.Protocol.Enums;
using ReadyM.Api.Multiplayer.Serialization;
using ReadyM.SDK.Attributes;
using ReadyM.SDK.Entities;

namespace ReadyM.SDK.Events;

/// <summary>Which event a contract is for, and where its code is.</summary>
/// <exclude />
[EditorBrowsable(EditorBrowsableState.Never)]
public interface INetworkedEventContract
{
    Type EventType { get; }

    /// <summary>The Id of the contract set the event is numbered in.</summary>
    string ContractSet { get; }

    /// <summary>The event's code within its set. On the wire it is moved by the offset the host gave the set.</summary>
    RelayMessageCode CodeInSet { get; }
}

/// <summary>What the Common project generates beside an event struct.</summary>
/// <exclude />
[EditorBrowsable(EditorBrowsableState.Never)]
public interface INetworkedEventContract<T> : INetworkedEventContract where T : struct, INetworkedEvent
{
    /// <summary>Who receives it once it is accepted.</summary>
    EventScope Scope { get; }

    /// <summary>Who may raise it.</summary>
    Policy Policy { get; }

    /// <summary>The entity it is about, which the owner policy checks and a scoped audience falls back on.</summary>
    EntityHandle? Subject(in T networkEvent);

    /// <summary>The area it names with <c>[Area]</c>, if any.</summary>
    bool TryArea(in T networkEvent, out FullAreaId area);

    /// <summary>The cell it names with <c>[Cell]</c>, if any.</summary>
    bool TryCell(in T networkEvent, out FullCellId cell);

    /// <summary>The one player a <see cref="Attributes.EventScope.Single"/> event goes to.</summary>
    PlayerId Target(in T networkEvent);

    /// <summary>Reads the event. False, with the reason logged, when it is broken or names an entity this end does not have.</summary>
    bool TryRead(INetworkedEventEntityReader entities, NetDataReader reader, in NetworkSerializationContext context, out T networkEvent);

    /// <summary>Writes a refusal's reason, of the type the declaration named, or its absence.</summary>
    void WriteReason(NetDataWriter writer, in NetworkSerializationContext context, object? reason);

    /// <summary>Reads that reason back, or null where the refusal carried none, or, logged, a broken one.</summary>
    object? ReadReason(NetDataReader reader, in NetworkSerializationContext context);
}
