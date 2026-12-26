namespace ReadyM.SDK.Client.Mapping;

/// <summary>
/// Registers a client mod's game-state mappings, and is itself registered in the mod's Register. It cannot take IEntities,
/// nor anything that itself takes IEntities, since the client builds the registrations with the entity api.
/// </summary>
public interface IShapeMappingRegistration
{
    /// <summary>Registers the mappings on <paramref name="registry"/>.</summary>
    void Register(IShapeMappingRegistry registry);
}