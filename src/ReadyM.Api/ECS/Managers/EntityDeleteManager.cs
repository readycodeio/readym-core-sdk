using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using Friflo.Engine.ECS;
using ReadyM.Api.DI;

namespace ReadyM.Api.ECS.Managers;

internal class EntityDeleteManager : IHostedService
{
    private readonly EntityStore _entities;
    private readonly List<IEntityDeleteImpl> _impls = [];

    public EntityDeleteManager(EntityStore entities, IReadOnlyList<IEntityDeleteImpl> impls)
    {
        _entities = entities;
        _impls.AddRange(impls);
    }

    public void OnScopeStart()
    {
        _entities.OnEntityDelete += OnEntityDeleteHandler;
    }

    public void Dispose()
    {
        _entities.OnEntityDelete -= OnEntityDeleteHandler;
    }

    public bool TryGetImpl<TImpl>([NotNullWhen(true)] out TImpl? impl)
        where TImpl : class, IEntityDeleteImpl
    {
        impl = _impls.FirstOrDefault(impl => impl is TImpl) as TImpl;
        return impl != null;
    }

    private void OnEntityDeleteHandler(EntityDelete ev)
    {
        var entity = ev.Entity;

        foreach (var impl in _impls)
        {
            impl.HandleDelete(entity);
        }
    }
}