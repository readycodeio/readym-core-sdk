using System.Runtime.InteropServices;

namespace ReadyM.Relay.Server.Sdk.Interop;

/// <exclude/>
[StructLayout(LayoutKind.Sequential)]
public struct EcsApiPointers
{
    /// <summary>Arity-agnostic query. Supersedes Query1..Query6.</summary>
    public required IntPtr Query;

    public required IntPtr CreateNetworkedEntity;
    public required IntPtr CreateNetworkedPlayerEntity;
    public required IntPtr CreateNetworkedAreaEntity;
    public required IntPtr CreateNetworkedCellEntity;
    public required IntPtr CreateLocalEntity;
    public required IntPtr DeleteNetworkedEntity;
    public required IntPtr DeleteEntityTree;
    public required IntPtr SetParent;
    public required IntPtr GetParent;
    public required IntPtr GetChildren;
    public required IntPtr GetComponentSlot;

    /// <summary>Writes a whole component, keeping the index the owning side holds for it current.</summary>
    public required IntPtr SetComponent;

    /// <summary>Finds the entity whose indexed component holds a value.</summary>
    public required IntPtr FindByIndex;

    /// <summary>The entities a scope holds that carry a component set.</summary>
    public required IntPtr QueryInScope;

    /// <summary>The entities of a dimension that carry a component set.</summary>
    public required IntPtr QueryInDimension;

    /// <summary>Every entity whose indexed component holds a value.</summary>
    public required IntPtr QueryByIndex;

    /// <summary>Creates an entity held by a scope.</summary>
    public required IntPtr CreateLocalEntityInScope;
    public required IntPtr CreateNetworkedEntityInScope;
    public required IntPtr IsEntityAlive;
    public required IntPtr TryGetAreaScopeEntity;
    public required IntPtr CreateAreaScopeEntity;
    public required IntPtr TryGetCellScopeEntity;
    public required IntPtr CreateCellScopeEntity;
    public required IntPtr TryGetEntityCell;

    /// <summary>The scope an entity sits in, one step up.</summary>
    public required IntPtr TryGetEntityScope;

    /// <summary>Whether the caller is on the world's thread, which raising an event requires.</summary>
    public required IntPtr IsOnWorldThread;

    /// <summary>Makes an entity in a cell a resident. Zero, as the two below, on a host that keeps no residents.</summary>
    public required IntPtr MakeResident;

    /// <summary>Makes a resident standing in a cell that cell's content again.</summary>
    public required IntPtr EndResidency;

    /// <summary>Whether an entity is a resident.</summary>
    public required IntPtr IsResident;

    /// <summary>The cell a resident stands in. Zero on a host that keeps no residents.</summary>
    public required IntPtr TryGetResidentCell;

    /// <summary>Stands an entity in a cell as a resident, which need not be in memory. Zero on a host that keeps no residents.</summary>
    public required IntPtr PlaceEntityInCell;

    /// <summary>Takes an entity out of every player's sight as a resident. Zero on a host that keeps no residents.</summary>
    public required IntPtr HideEntity;

    /// <summary>Gives an entity another owner.</summary>
    public required IntPtr SetEntityOwner;

    /// <summary>Makes an entity keep its owner when the owner leaves its scope, or stop keeping it.</summary>
    public required IntPtr SetEntityKeepsOwner;
}