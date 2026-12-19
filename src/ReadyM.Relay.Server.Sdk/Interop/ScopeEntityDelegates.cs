using Friflo.Engine.ECS;
using ReadyM.Api.Idents;

namespace ReadyM.Relay.Server.Sdk.Interop;

/// <summary>1 and the scope holding the entity written to <paramref name="scope"/> if it is in one, else 0.</summary>
/// <remarks>
/// One step up. Recursive search is done by the caller if neccessary.
/// </remarks>
internal unsafe delegate byte TryGetEntityScopeDelegate(RawEntity entity, RawEntity* scope);

/// <summary>1 if the entity is a resident now, 0 if it is not in a cell.</summary>
internal delegate byte MakeResidentDelegate(RawEntity entity);

/// <summary>1 if the entity is a resident standing in <paramref name="cellId"/> now, 0 if it is in a scope or is a resident already.</summary>
internal delegate byte MakeResidentOfCellDelegate(RawEntity entity, FullCellId cellId);

/// <summary>1 if the entity is no longer a resident, 0 if it is not a resident standing in a cell.</summary>
internal delegate byte EndResidencyDelegate(RawEntity entity);

/// <summary>1 if the entity is a resident, else 0.</summary>
internal delegate byte IsResidentDelegate(RawEntity entity);
