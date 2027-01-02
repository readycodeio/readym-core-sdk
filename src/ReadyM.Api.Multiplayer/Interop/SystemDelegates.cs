using Friflo.Engine.ECS;
using ReadyM.Api.Idents;

namespace ReadyM.Api.Multiplayer.Interop;

/// <exclude/>
public delegate void TickSystemsDelegate(float deltaTime, float totalTime);

internal delegate void DrainGameEventsDelegate();

/// <exclude/>
///<remarks>
/// Called by the host right after it creates an entity, to raise <c>EntityCreated</c> on the managed mod side; local is 0
/// for an entity replicated here.
/// </remarks>
public delegate void PostCreateEntityInitDelegate(RawEntity entity, byte local);

/// <exclude/>
///<remarks>
/// Called by the host just before it deletes an entity, so the mod can run what its shapes asked to
/// run as one goes. Unlike creation, this runs for every entity, replicated ones included.
/// </remarks>
public delegate void EntityDeletedDelegate(RawEntity entity);

/// <exclude/>
public delegate void SeedWorldDelegate(RawEntity world);

/// <exclude/>
public delegate void SeedDimensionDelegate(DimensionId dimension, RawEntity scope);

/// <exclude/>
public delegate void SeedAreaDelegate(AreaId area, RawEntity scope);

/// <exclude/>
public delegate void SeedCellDelegate(FullCellId cell, RawEntity scope);
