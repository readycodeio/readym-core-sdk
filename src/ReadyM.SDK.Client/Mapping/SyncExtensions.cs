using ReadyM.Api.Mapping.Data;
using ReadyM.SDK.Archetypes;
using ReadyM.SDK.Archetypes.Access;
using ReadyM.SDK.Client.Entities;
using ReadyM.SDK.Entities;

namespace ReadyM.SDK.Client.Mapping;

/// <summary>
/// Extensions for moving one value between the ECS and the game at a sync point, usually a patch or system.
/// </summary>
public static class SyncExtensions
{
    private static ShapeMappingRegistry.Mapping<TValue, TContext>? Mapping<TOwner, TValue, TContext>(
        in EntityHandle handle, Value<TOwner, TValue> value)
        where TOwner : struct, IArchetypeQueryable
        => Api(handle).ShapeMappings.Find<TValue, TContext>(value.Access);

    private static bool Allows(in EntityHandle handle, Type component, WriteKind kind)
        => Api(handle).Allows(handle.RawEntity, component, kind);

    private static bool ShouldApplyToGame(in EntityHandle handle, Type component)
        => Api(handle).ShouldApplyToGame(handle.RawEntity, component);

    private static ClientEntityApi Api(in EntityHandle handle)
        => handle.Api switch
        {
            ClientEntityApi api => api,

            // A handle with no api has nothing to ask.
            null => throw new NullReferenceException($"{handle} holds no entity api"),

            _ => throw new InvalidOperationException($"{handle} does not belong to a client world")
        };

    extension<TShape>(TShape shape) where TShape : struct, IArchetypeQueryable
    {
        /// <summary>Whether this value should be applied from the ECS to the game.</summary>
        public bool CanPush<TOwner, TValue>(Value<TOwner, TValue> value) where TOwner : struct, IArchetypeQueryable
        {
            var handle = EntityHandle.Of(shape);

            return ShouldApplyToGame(handle, value.Access.Component) || value.Access.WasSetFromApi(handle);
        }

        /// <summary>Whether this collection should be applied from the ECS to the game.</summary>
        public bool CanPush<TAccess>(Collection<TShape, TAccess> collection)
#if NET
            where TAccess : allows ref struct
#endif
        {
            var handle = EntityHandle.Of(shape);

            return ShouldApplyToGame(handle, collection.Value.Component) || collection.Value.WasSetFromApi(handle);
        }

        /// <summary>Whether this collection should be loaded from the game into the ECS.</summary>
        public bool CanPull<TAccess>(Collection<TShape, TAccess> collection)
#if NET
            where TAccess : allows ref struct
#endif
        {
            var handle = EntityHandle.Of(shape);

            return !collection.Value.WasSetFromApi(handle)
                   && Allows(handle, collection.Value.Component, WriteKind.Mirror);
        }

        /// <summary>
        /// Shows the game what the collection holds. The handler is handed it to read, and the
        /// members that would change it answer no while it is being shown.
        /// </summary>
        public bool Push<TAccess, TContext>(Collection<TShape, TAccess> collection, TContext context)
#if NET
            where TAccess : allows ref struct
#endif
        {
            var handle = EntityHandle.Of(shape);

            if (!shape.CanPush(collection) || Api(handle).ShapeMappings.FindPush<TAccess, TContext>(collection.Value) is not { } push)
                return false;

            push(collection.Open(in handle), context);
            collection.Value.ClearApiFlag(handle);

            return true;
        }

        /// <summary>Reads the collection back out of the game, through the members the component exposes.</summary>
        public bool Pull<TAccess, TContext>(Collection<TShape, TAccess> collection, TContext context)
#if NET
            where TAccess : allows ref struct
#endif
        {
            var handle = EntityHandle.Of(shape);

            if (!shape.CanPull(collection) || Api(handle).ShapeMappings.FindPull<TAccess, TContext>(collection.Value) is not { } pull)
                return false;

            pull(collection.Open(in handle), context);

            return true;
        }

        /// <summary>Whether this shape should be applied from the ECS to the game.</summary>
        public bool CanPush(Shape<TShape> whole)
        {
            var handle = EntityHandle.Of(shape);

            return ShouldApplyToGame(handle, whole.Access.Component) || whole.Access.WasOverridden(handle);
        }

        /// <summary>Whether this value should be loaded from the game into the ECS.</summary>
        public bool CanPull<TOwner, TValue>(Value<TOwner, TValue> value) where TOwner : struct, IArchetypeQueryable
        {
            var handle = EntityHandle.Of(shape);

            return !value.Access.WasSetFromApi(handle)
                   && Allows(handle, value.Access.Component, WriteKind.Mirror);
        }

        /// <summary>Whether this shape should be loaded from the game into the ECS.</summary>
        public bool CanPull(Shape<TShape> whole)
        {
            var handle = EntityHandle.Of(shape);

            return !whole.Access.WasOverridden(handle) && Allows(handle, whole.Access.Component, WriteKind.Mirror);
        }

        /// <summary>Applies value the ECS holds to the game.</summary>
        /// <returns><c>false</c> when the application is not allowed, or nothing maps the field in this context.</returns>
        public bool Push<TOwner, TValue, TContext>(Value<TOwner, TValue> value,
            TContext context) where TOwner : struct, IArchetypeQueryable
        {
            var handle = EntityHandle.Of(shape);

            // A mapping with no push is one the game owns: there is nothing to show it.
            if (!shape.CanPush(value) || Mapping<TOwner, TValue, TContext>(handle, value)?.Push is not { } push)
                return false;

            push(value.Access.Read(handle), context);
            value.Access.ClearApiFlag(handle);

            return true;
        }

        /// <summary>Reads the value back out of the game into the ECS.</summary>
        public bool Pull<TOwner, TValue, TContext>(Value<TOwner, TValue> value,
            TContext context) where TOwner : struct, IArchetypeQueryable
        {
            var handle = EntityHandle.Of(shape);

            if (!shape.CanPull(value) || Mapping<TOwner, TValue, TContext>(handle, value) is not { } mapping)
                return false;

            var current = value.Access.Read(handle);

            mapping.Pull(ref current, context);
            value.Access.Set(handle, current);

            return true;
        }

        /// <summary>Applies the entire shape the ECS holds to the game.</summary>
        public bool Push<TContext>(Shape<TShape> whole, TContext context)
        {
            if (!shape.CanPush(whole) || Api(EntityHandle.Of(shape)).ShapeMappings.FindShape<TShape, TContext>(whole.Access)?.Push is not { } push)
                return false;

            push(shape, context);
            whole.Access.Applied(EntityHandle.Of(shape));

            return true;
        }

        /// <summary>Reads the entire shape back out of the game, into the ECS.</summary>
        public bool Pull<TContext>(Shape<TShape> whole, TContext context)
        {
            if (!shape.CanPull(whole) || Api(EntityHandle.Of(shape)).ShapeMappings.FindShape<TShape, TContext>(whole.Access) is not { } mapping)
                return false;

            var copy = shape;

            mapping.Pull(ref copy, context);

            return true;
        }
    }
}