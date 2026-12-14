namespace ReadyM.Relay.Server.Sdk.Interop;

/// <exclude/>
// FixMe(2026-10-20-twins-bindings): every callback crosses in this one struct. Each callback gets its own
// binding instead.
public struct ModPointersFixMe
{
    public IntPtr TickSystems;

    /// <summary>Invoked by the host after it creates an entity, so mod components can run their native init.</summary>
    public IntPtr PostCreateEntityInit;

    /// <summary>Invoked by the host before it deletes an entity, so mod shapes can run their delete handlers.</summary>
    public IntPtr EntityDeleted;

    /// <summary>
    /// <c>SeederDescriptor[SeederCount]</c>, in the order the server registers them. ModSeederRegistry's memory, freed
    /// when the mods' container is disposed.
    /// </summary>
    public IntPtr Seeders;

    public int SeederCount;

    /// <summary><c>SeedScopeDelegate</c> over the indexes of <see cref="Seeders"/>; zero when there are none.</summary>
    public IntPtr SeedScope;

    /// <summary><see cref="ReadRuntimeCountersDelegate"/> for the runtime the mods run in. Callable from any thread.</summary>
    public IntPtr ReadRuntimeCounters;

    /// <summary>A <see cref="ReadModTimingsDelegate"/>: what the mods' services cost in their last window.</summary>
    public IntPtr ReadModTimings;
}