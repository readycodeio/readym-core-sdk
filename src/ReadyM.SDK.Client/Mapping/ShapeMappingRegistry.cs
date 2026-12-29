using Microsoft.Extensions.Logging;
using ReadyM.SDK.Archetypes;
using ReadyM.SDK.Archetypes.Access;

namespace ReadyM.SDK.Client.Mapping;

internal sealed class ShapeMappingRegistry : IShapeMappingRegistry
{
    private readonly Dictionary<(Type Component, Type Context, int Field), object> _mappings = [];

    private readonly Dictionary<(Type Component, Type Context, int Field, Way Way), object> _collections = [];

    private bool _sealed;

    public ShapeMappingRegistry(IEnumerable<IShapeMappingRegistration> registrations, ILogger logger)
    {
        foreach (var registration in registrations)
        {
            try
            {
                registration.Register(this);
            }
            catch (Exception ex)
            {
                logger.LogError(ex,
                    "Mapping registration {Handler}.Register of mod '{Mod}' threw, the mappings it had left are missing",
                    registration.GetType().FullName, registration.GetType().Assembly.GetName().Name);
            }
        }

        _sealed = true;
    }

    public IShapeMappingScope<TShape, TContext> For<TShape, TContext>()
        where TShape : struct, IArchetypeQueryable
    {
        ThrowIfSealed(typeof(TShape).Name);
        return new Scope<TShape, TContext>(this);
    }

    private void ThrowIfSealed(string what)
    {
        if (_sealed)
            throw new InvalidOperationException(
                $"{nameof(ShapeMappingRegistry)} finished construction, so {what} cannot be mapped any more.");
    }

    private void ThrowIfNotSealed(string what)
    {
        if (!_sealed)
            throw new InvalidOperationException(
                $"{nameof(ShapeMappingRegistry)} is still being constructed, so {what} cannot be read yet.");
    }

    internal Collected<TAccess, TContext>? FindPull<TAccess, TContext>(ValueAccess access)
#if NET
        where TAccess : allows ref struct
#endif
        => Collected<TAccess, TContext>(access, Way.Pull);

    internal Collected<TAccess, TContext>? FindPush<TAccess, TContext>(ValueAccess access)
#if NET
        where TAccess : allows ref struct
#endif
        => Collected<TAccess, TContext>(access, Way.Push);

    /// <summary>
    /// A handler over a collection cannot be held beside the others: on a runtime carrying ref
    /// structs it is a delegate whose parameter is one, so the pair is kept apart instead.
    /// </summary>
    private Collected<TAccess, TContext>? Collected<TAccess, TContext>(ValueAccess access, Way way)
#if NET
        where TAccess : allows ref struct
#endif
    {
        ThrowIfNotSealed("a collection mapping");
        return _collections.TryGetValue((access.Component, typeof(TContext), access.Field, way), out var found)
            ? (Collected<TAccess, TContext>)found
            : null;
    }

    private void Add<TAccess, TContext>(
        ValueAccess access,
        Collected<TAccess, TContext> pull,
        Collected<TAccess, TContext>? push)
#if NET
        where TAccess : allows ref struct
#endif
    {
        ThrowIfSealed("a collection");
        _collections[(access.Component, typeof(TContext), access.Field, Way.Pull)] = pull;

        if (push is not null)
            _collections[(access.Component, typeof(TContext), access.Field, Way.Push)] = push;
    }

    private enum Way
    {
        Pull,
        Push
    }

    internal Mapping<TValue, TContext>? Find<TValue, TContext>(ValueAccess<TValue> access)
    {
        ThrowIfNotSealed("a value mapping");
        return _mappings.TryGetValue((access.Component, typeof(TContext), access.Field), out var found)
            ? (Mapping<TValue, TContext>)found
            : null;
    }

    private void Add<TValue, TContext>(ValueAccess<TValue> access, Mapping<TValue, TContext> mapping)
    {
        ThrowIfSealed(typeof(TValue).Name);
        _mappings[(access.Component, typeof(TContext), access.Field)] = mapping;
    }

    /// <summary>A shape-wide mapping sits under the same key with no field, which nothing else can take.</summary>
    private const int WholeShape = -1;

    internal Mapping<TShape, TContext>? FindShape<TShape, TContext>(ShapeAccess access)
    {
        ThrowIfNotSealed("a shape mapping");
        return _mappings.TryGetValue((access.Component, typeof(TContext), WholeShape), out var found)
            ? (Mapping<TShape, TContext>)found
            : null;
    }

    private void Add<TShape, TContext>(ShapeAccess access, Mapping<TShape, TContext> mapping)
    {
        ThrowIfSealed(typeof(TShape).Name);
        _mappings[(access.Component, typeof(TContext), WholeShape)] = mapping;
    }

    internal sealed class Mapping<TValue, TContext>(Action<TValue, TContext>? push, Pull<TValue, TContext> pull)
    {
        /// <summary>Null for a value the game owns and will not be told.</summary>
        public Action<TValue, TContext>? Push { get; } = push;

        public Pull<TValue, TContext> Pull { get; } = pull;
    }

    private sealed class Scope<TShape, TContext>(ShapeMappingRegistry registry) : IShapeMappingScope<TShape, TContext>
        where TShape : struct, IArchetypeQueryable
    {
        public IShapeMappingScope<TShape, TContext> Map<TValue>(
            Value<TShape, TValue> value,
            Pull<TValue, TContext> pull,
            Action<TValue, TContext>? push = null)
        {
            registry.Add(value.Access, new Mapping<TValue, TContext>(push, pull));
            return this;
        }

        public IShapeMappingScope<TShape, TContext> Map<TAccess>(
            Collection<TShape, TAccess> collection,
            Collected<TAccess, TContext> pull,
            Collected<TAccess, TContext>? push = null)
#if NET
            where TAccess : allows ref struct
#endif
        {
            registry.Add(collection.Value, pull, push);
            return this;
        }

        public IShapeMappingScope<TShape, TContext> Map(
            Shape<TShape> shape,
            Action<TShape, TContext> pull,
            Action<TShape, TContext>? push = null)
        {
            registry.Add(
                shape.Access,
                new Mapping<TShape, TContext>(push, (ref TShape s, TContext ctx) => pull(s, ctx)));

            return this;
        }
    }
}
