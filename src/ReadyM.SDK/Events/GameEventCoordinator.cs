using ReadyM.Api.Multiplayer.RPC;
using ReadyM.SDK.Attributes;

namespace ReadyM.SDK.Events;

/// <summary>One stage at a time across every mod, on the host's ECS thread.</summary>
internal sealed class GameEventCoordinator(
    GameEventQueue queue, IEnumerable<IGameEventHandlerSet> handlers, IEnumerable<IGameEventTransport> transports)
{
    private readonly Dictionary<Type, IGameEventHandlerSet> _handlers = handlers.ToDictionary(set => set.EventType);
    private readonly IGameEventTransport? _transport = transports.SingleOrDefault();

    public void Drain() => queue.Drain(this);

    internal void Dispatch<T>(GameEventAccess<T> access, T gameEvent, EventContext? delivery) where T : struct, IGameEvent
    {
        if (delivery is not { } context)
        {
            access.Publish(_transport, gameEvent, null);
            return;
        }

        var handlers = (GameEventHandlerSet<T>)_handlers[typeof(T)];
        if (queue.Side == RpcSide.Server)
        {
            RunStage(handlers, Stage.Validate, ref gameEvent, context);
            RunStage(handlers, Stage.Filter, ref gameEvent, context);
        }

        if (context.IsCancelled)
        {
            // Send a refusal or roll back the client's prediction before notifying the mods.
            access.Publish(_transport, gameEvent, context);
            RunStage(handlers, Stage.Rejected, ref gameEvent, context);
            return;
        }

        RunStage(handlers, Stage.Apply, ref gameEvent, context);
        RunStage(handlers, Stage.Observe, ref gameEvent, context);
        if (queue.Side == RpcSide.Server)
            access.Publish(_transport, gameEvent, context);
    }

    /// <summary>
    /// Runs one stage across every mod. Validate and Filter stop at the first cancellation, and do not start at
    /// all on an event that is already cancelled.
    /// </summary>
    private static void RunStage<T>(GameEventHandlerSet<T> handlers, Stage stage, ref T gameEvent, EventContext context)
        where T : struct, IGameEvent
    {
        var cancellable = CanCancel(stage);

        if (cancellable && context.IsCancelled)
            return;

        context.Cancellation.SetCurrentStage(stage);

        try
        {
            foreach (var mod in handlers.Ordered)
            {
                context.Cancellation.SetCurrentMod(mod.Mod);
                mod.Run(stage, ref gameEvent, context);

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
}

internal interface IChangingEventOrder
{
    event Action? OrderChanged;
}

internal interface IGameEventHandlerSet
{
    Type EventType { get; }
}

internal sealed class GameEventHandlerSet<T> : IGameEventHandlerSet where T : struct, IGameEvent
{
    public Type EventType => typeof(T);
    public IReadOnlyList<IGameEventHandlers<T>> Ordered { get; private set; }

    public GameEventHandlerSet(IEnumerable<IGameEventHandlers<T>> handlers)
    {
        var registered = handlers.ToList();
        Ordered = SortByAfter(registered);
        foreach (var changing in registered.OfType<IChangingEventOrder>())
            changing.OrderChanged += () => Ordered = SortByAfter(registered);
    }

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
