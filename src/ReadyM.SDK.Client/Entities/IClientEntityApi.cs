using Friflo.Engine.ECS;
using ReadyM.Api.Mapping.Data;
using ReadyM.Api.Multiplayer.ECS.Components;
using ReadyM.SDK.Entities;

namespace ReadyM.SDK.Client.Entities;

/// <summary>What only the client can answer or do, on top of what both sides share.</summary>
internal interface IClientEntityApi : IEntityApi
{
    /// <summary>Whether a write of this kind would be applied to the component.</summary>
    bool Allows(RawEntity rawEntity, Type component, WriteKind kind);

    /// <summary>Does this component's data sync direction is from ECS to game?</summary>
    bool ShouldApplyToGame(RawEntity rawEntity, Type component);

    /// <summary>Writes a guess at a predictable value, inside a <c>.Predicting()</c> callback.</summary>
    /// <param name="rawEntity">The entity.</param>
    /// <param name="field">The field the member is stored in.</param>
    /// <param name="value">The guess.</param>
    /// <param name="member">The predictable member, as an exception names it.</param>
    new void Predict<TComponent, TValue>(RawEntity rawEntity, Field<TComponent, TValue> field, TValue value, string member)
        where TComponent : struct, INetworkedComponent;
}
