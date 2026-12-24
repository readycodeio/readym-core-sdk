using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Friflo.Engine.ECS;
using Microsoft.Extensions.Hosting;

namespace ReadyM.Api.ECS.Managers;

/// <summary>Runs the delete impls as each entity of the world is deleted. Core, so the core's hosted-service loop starts it.</summary>
internal class EntityDeleteManager : IHostedService, IDisposable
{
    private readonly EntityStore _world;
    private readonly List<IEntityDeleteImpl> _impls = [];

    public EntityDeleteManager(EntityStore world, IReadOnlyList<IEntityDeleteImpl> impls)
    {
        _world = world;
        _impls.AddRange(impls);
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        _world.OnEntityDelete += OnEntityDeleteHandler;
        return Task.CompletedTask;
    }

    // The container disposes the manager, which unsubscribes it
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public void Dispose()
    {
        _world.OnEntityDelete -= OnEntityDeleteHandler;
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