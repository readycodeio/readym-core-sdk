using ReadyM.Abi;

namespace ReadyM.Abi.Server;

/// <summary>
/// The ECS as the mod-side SDKs reach it. Internal: no mod sees it, and it may change with any update. Pointers cross
/// as 64-bit integers, and an entity as its identity's bits: id and revision.
/// </summary>
[SdkExport]
internal interface IEcs
{
    /// <summary>The host's id for the component of that full type name; -1 when it knows none.</summary>
    int ComponentId(string typeFullName);

    /// <summary>
    /// Every entity carrying all <paramref name="count"/> components whose ids <paramref name="componentIds"/> points at,
    /// one call of <paramref name="chunk"/> per archetype: a pointer to the entities' identities, how many, and a pointer
    /// to one column description per requested component. The identities are valid only during the call; a column's
    /// address until the world next changes shape.
    /// </summary>
    void Query(long componentIds, int count, Action<long, int, long> chunk);

    /// <summary>The address of the entity's component; 0 when it has none, the entity is gone, or a mod owns the component.</summary>
    long Locate(long entity, int componentId);

    /// <summary>Whether the identity still names the entity it named when it was handed out.</summary>
    bool IsAlive(long entity);
}
