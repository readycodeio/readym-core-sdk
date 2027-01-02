using ReadyM.SDK.Attributes;

namespace ReadyM.SDK.Events;

/// <summary>Runtime registrations can change their owning mod's ordering constraints after binding.</summary>
internal interface IChangingEventOrder
{
    event Action? OrderChanged;
}

/// <summary>Runs every mod's handlers for one event, one stage at a time.</summary>
internal abstract class GameEventCoordinatorBase<T> : IGameEventCoordinator
    where T : struct, IGameEvent
{
    private IReadOnlyList<IGameEventHandlers<T>> _handlers;

    public Type EventType => typeof(T);

    protected GameEventCoordinatorBase(IEnumerable<IGameEventHandlers<T>> handlers)
    {
        var registered = handlers.ToList();
        _handlers = SortByAfter(registered);
        foreach (var changing in registered.OfType<IChangingEventOrder>())
            changing.OrderChanged += () => _handlers = SortByAfter(registered);
    }

    protected bool AcceptOnServer(ref T gameEvent, EventContext context)
    {
        RunStage(Stage.Validate, ref gameEvent, context);
        RunStage(Stage.Filter, ref gameEvent, context);
        return !context.IsCancelled;
    }

    protected void ApplyAndObserve(ref T gameEvent, EventContext context)
    {
        RunStage(Stage.Apply, ref gameEvent, context);
        RunStage(Stage.Observe, ref gameEvent, context);
    }

    /// <summary>
    /// Runs one stage across every mod. Validate and Filter stop at the first cancellation, and do not start at
    /// all on an event that is already cancelled.
    /// </summary>
    protected void RunStage(Stage stage, ref T networkEvent, EventContext context)
    {
        var cancellable = CanCancel(stage);

        if (cancellable && context.IsCancelled)
            return;

        context.Cancellation.SetCurrentStage(stage);

        try
        {
            foreach (var mod in _handlers)
            {
                context.Cancellation.SetCurrentMod(mod.Mod);
                mod.Run(stage, ref networkEvent, context);

                if (cancellable && context.IsCancelled)
                    return;
            }
        }
        finally
        {
            context.Cancellation.SetCurrentStage(null);
        }
    }

    private static bool CanCancel(Stage stage) => stage switch
    {
        Stage.Validate => true,
        Stage.Filter => true,
        Stage.Apply => false,
        Stage.Observe => false,
        Stage.Rejected => false,
        _ => throw new ArgumentOutOfRangeException(nameof(stage), stage, "Unhandled game event stage."),
    };

    /// <summary>
    /// Orders the mods by name, then moves each one behind the mods it names in <c>After</c>. The order must be
    /// the same on the server and every client, which the order the mods loaded in is not.
    /// </summary>
    /// <exception cref="InvalidOperationException">The mods name each other in a cycle.</exception>
    internal static List<IGameEventHandlers<T>> SortByAfter(List<IGameEventHandlers<T>> mods)
    {
        var byName = mods.ToDictionary(mod => mod.Mod);
        var sorted = new List<IGameEventHandlers<T>>(mods.Count);
        var visited = new HashSet<string>();
        var visiting = new HashSet<string>();

        foreach (var name in byName.Keys.OrderBy(name => name, StringComparer.Ordinal))
            Visit(name);

        return sorted;

        void Visit(string name)
        {
            if (visited.Contains(name))
                return;

            if (!visiting.Add(name))
                throw new InvalidOperationException(
                    $"Mods {string.Join(", ", visiting.OrderBy(mod => mod, StringComparer.Ordinal))} name each other "
                    + "in After, so their handlers have no order to run in.");

            // A mod that is not loaded has nothing to run behind
            foreach (var earlier in byName[name].After.Where(byName.ContainsKey))
                Visit(earlier);

            visiting.Remove(name);
            visited.Add(name);
            sorted.Add(byName[name]);
        }
    }
}
