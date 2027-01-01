using System.ComponentModel;
using Microsoft.Extensions.Logging;

namespace ReadyM.SDK.Services;

/// <summary>
/// Puts services in the order their updates run.
/// </summary>
/// <remarks>
/// Kahn's algorithm with the ready set kept sorted: Before and After decide which services are
/// available at each step, and the priority only chooses among those, so a constraint always wins
/// over a priority. Equal priorities keep the order of the input list, so with no priorities and no constraints the
/// result is exactly the input order, and the same input always gives the same output.
/// </remarks>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class ServiceOrdering
{
    /// <summary>The <c>onUnknown</c> every updater passes: a warning that the constraint is ignored.</summary>
    public static Action<Type, Type> WarnUnknown(ILogger? logger)
        => (named, by) => logger?.LogWarning(
            "{Service} orders its update against {Named}, which updates nothing here, so the "
            + "constraint is ignored. The mod declaring it is probably not installed.",
            by.Name, named.Name);

    /// <param name="onUnknown">
    /// Ran for a Before or After naming a service that is not updating here, which is a mod that
    /// was not installed. The constraint is dropped.
    /// </param>
    /// <exception cref="ServiceOrderException">The constraints contain a cycle.</exception>
    public static List<T> Sort<T>(
        IReadOnlyList<T> services,
        Func<T, Type> typeOf,
        Func<T, ServiceOrder> orderOf,
        Action<Type, Type>? onUnknown = null)
        => Sort(services, typeOf, service =>
        {
            var order = orderOf(service);
            return (order.Priority, order.Before, order.After);
        }, type => type.Name, onUnknown);

    internal static List<T> Sort<T, TKey>(IReadOnlyList<T> services, Func<T, TKey> typeOf,
        Func<T, (int Priority, TKey[] Before, TKey[] After)> orderOf, Func<TKey, string> name,
        Action<TKey, TKey>? onUnknown = null) where TKey : notnull
    {
        var byType = new Dictionary<TKey, T>();
        var position = new Dictionary<TKey, int>();

        for (var i = 0; i < services.Count; i++)
        {
            byType[typeOf(services[i])] = services[i];
            position[typeOf(services[i])] = i;
        }

        var after = new Dictionary<TKey, List<TKey>>();
        var blocking = new Dictionary<TKey, int>();

        foreach (var service in services)
        {
            after[typeOf(service)] = [];
            blocking[typeOf(service)] = 0;
        }

        foreach (var service in services)
        {
            var self = typeOf(service);
            var order = orderOf(service);

            foreach (var target in order.Before)
                Edge(self, target, named: target, by: self);

            foreach (var target in order.After)
                Edge(target, self, named: target, by: self);
        }

        // Everything nothing is waiting on, which is where the walk starts.
        var ready = new List<TKey>();

        foreach (var pair in blocking)
            if (pair.Value == 0)
                ready.Add(pair.Key);

        var sorted = new List<T>(services.Count);

        while (ready.Count > 0)
        {
            ready.Sort(Compare);

            var next = ready[0];

            ready.RemoveAt(0);
            sorted.Add(byType[next]);

            foreach (var waiting in after[next])
                if (--blocking[waiting] == 0)
                    ready.Add(waiting);
        }

        if (sorted.Count != services.Count)
            throw new ServiceOrderException(Cycle(sorted));

        return sorted;

        void Edge(TKey earlier, TKey later, TKey named, TKey by)
        {
            // A service that is not updating here cannot be ordered against. The one that named it
            // is told so it can carry on, because a mod naming another mod's service is ordinary.
            if (!byType.ContainsKey(named))
            {
                onUnknown?.Invoke(named, by);
                return;
            }

            after[earlier].Add(later);
            blocking[later]++;
        }

        int Compare(TKey left, TKey right)
        {
            var byPriority = orderOf(byType[left]).Priority.CompareTo(orderOf(byType[right]).Priority);

            return byPriority != 0
                ? byPriority
                : position[left].CompareTo(position[right]);
        }

        string Cycle(List<T> emitted)
        {
            var left = new HashSet<TKey>();

            foreach (var service in services)
                left.Add(typeOf(service));

            foreach (var service in emitted)
                left.Remove(typeOf(service));

            // Walking backwards from anything left over has to come back on itself, since every one
            // of them is still waiting on another one of them.
            var walk = new List<TKey>();
            var seen = new HashSet<TKey>();
            var at = left.First();

            while (seen.Add(at))
            {
                walk.Add(at);
                at = left.First(previous => after[previous].Contains(at));
            }

            var from = walk.IndexOf(at);
            var loop = walk.GetRange(from, walk.Count - from).AsEnumerable().Reverse().Select(name);

            return name(at) + " -> " + string.Join(" -> ", loop);
        }
    }
}

/// <summary>What services asked for cannot be done, because the order would have to come back on itself.</summary>
public sealed class ServiceOrderException(string cycle)
    : InvalidOperationException(
        $"Services order their updates in a cycle, so there is no order that satisfies them: {cycle}. "
        + "Remove one of the [UpdateOrder] constraints in that loop.")
{
    /// <summary>The loop, as the services in it.</summary>
    public string Cycle { get; } = cycle;
}
