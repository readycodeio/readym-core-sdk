namespace ReadyM.SDK.Exceptions;

/// <summary>
/// Something that would change the shape of the world was asked for while a walk by view (a plain foreach over a
/// query) was running.
/// </summary>
public class StructuralChangeInQueryException(string what)
    : Exception($"{what} cannot run inside a walk by view (a plain foreach over a query). Collect what you need and do "
        + "it after the loop, or walk the query by entity with .Entities().");
