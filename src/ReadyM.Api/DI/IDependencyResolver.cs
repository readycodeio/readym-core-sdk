using System.Collections.Generic;

namespace ReadyM.Api.DI;

/// <summary>The resolving half of a container: an entry's Init gets only this.</summary>
public interface IDependencyResolver
{
    T Resolve<T>();
    IEnumerable<T> ResolveAll<T>();
}
