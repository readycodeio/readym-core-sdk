namespace ReadyM.Api.DI;

/// <summary>
/// Dependency injection container interface for registering and resolving services.
/// </summary>
public interface IDependencyContainer : IDependencyRegistrar, IDependencyResolver
{
}
