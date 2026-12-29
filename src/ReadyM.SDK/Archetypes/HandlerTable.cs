using Microsoft.Extensions.Logging;
using ReadyM.SDK.Entities;

namespace ReadyM.SDK.Archetypes;

/// <summary>One event's entity handlers, grouped by the shape they react to.</summary>
internal sealed class HandlerTable
{
    private readonly List<Declaration> _declarations = [];

    /// <exception cref="InvalidOperationException">Two handlers declared by one shape for the event.</exception>
    public HandlerTable(IEnumerable<EntityHandlerRegistration> handlers, ILogger logger)
    {
        var byShape = new Dictionary<ComponentSet, Declaration>();

        foreach (var handler in handlers)
        {
            if (!byShape.TryGetValue(handler.Shape, out var declaration))
            {
                declaration = new Declaration(handler.Shape, logger);
                byShape.Add(handler.Shape, declaration);
                _declarations.Add(declaration);
            }

            declaration.Add(handler);
        }
    }

    /// <param name="shapeFirst">
    /// The shape's own handler runs first on creation (true), last on deletion (false).
    /// </param>
    public void Run(in EntityHandle handle, bool shapeFirst)
    {
        // Both passes are over the whole entity rather than over one shape, so the order holds
        // between shapes as well as within one.
        Pass(handle, shapeFirst);
        Pass(handle, !shapeFirst);
    }

    private void Pass(in EntityHandle handle, bool own)
    {
        foreach (var declaration in _declarations)
        {
            if (!declaration.Matches(handle))
                continue;

            if (own)
                declaration.RunOwn(handle);
            else
                declaration.RunWatching(handle);
        }
    }

    private sealed class Declaration(ComponentSet shape, ILogger logger)
    {
        private readonly List<EntityHandlerRegistration> _watching = [];

        private EntityHandlerRegistration? _own;

        public bool Matches(in EntityHandle handle)
            => handle.Has(shape.Head) && (shape.Rest is null || handle.Has(shape.Rest));

        public void Add(EntityHandlerRegistration handler)
        {
            if (!handler.DeclaredByShape)
            {
                _watching.Add(handler);
                return;
            }

            if (_own is not null)
                throw new InvalidOperationException(
                    $"The shape of {shape} declares two handlers for one event: {_own.GetType().FullName} and "
                    + $"{handler.GetType().FullName}.");

            _own = handler;
        }

        public void RunOwn(in EntityHandle handle)
        {
            try
            {
                _own?.Run(handle);
            }
            catch (Exception ex)
            {
                LogThrown(ex, _own!, in handle);
            }
        }

        public void RunWatching(in EntityHandle handle)
        {
            foreach (var handler in _watching)
            {
                try
                {
                    handler.Run(handle);
                }
                catch (Exception ex)
                {
                    LogThrown(ex, handler, in handle);
                }
            }
        }

        private void LogThrown(Exception ex, EntityHandlerRegistration handler, in EntityHandle handle)
        {
            // The registration is nested in the author's type, and its name starts with the author's method
            var type = handler.GetType();
            logger.LogError(ex,
                "{Kind} handler {Type}.{Registration} of mod '{Mod}' threw for entity {Entity}, it is skipped and the other handlers run",
                handler is CreateHandlerRegistration ? "Create" : "Delete", type.DeclaringType?.FullName, type.Name,
                type.Assembly.GetName().Name, handle.Id);
        }
    }
}
