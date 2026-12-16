using System.Diagnostics;
using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using Microsoft.Extensions.Logging;
using ReadyM.Api.ECS.Worlds;
using ReadyM.Api.Multiplayer.Interning;
using ReadyM.Api.Multiplayer.Protocol;

namespace ReadyM.SDK.Client.Relay;

/// <summary>
/// This class is responsible for scheduling ECS operations on the client side. The current implementation assumes
/// that the update loop tick will be called externally from the game code, on the appropriate thread.
/// </summary>
internal class ClientEcsUpdateLoop(ArchetypeRegistry archetypes, ILogger logger)
{
    public event Action? OnStarted;
    public event Action? OnStopped;

    /// <summary>
    /// A frame's update ran: when it started and how long it took, in <see cref="Stopwatch"/> ticks. Not raised
    /// for the updates <see cref="Wait(Task)"/> runs while it blocks, which are no frames of the game.
    /// </summary>
    internal event Action<long, long>? Updated;

    public bool IsRunning { get; private set; }
    private float _applicationTime;

    public ClientInternedStringIndex InternedStringIndex { get; } = new(logger);

    public void Start()
    {
        if (IsRunning)
        {
            logger.LogError("ECS update loop is already running");
            return;
        }

        IsRunning = true;

        logger.LogInformation("Starting ECS update loop");

        OnStarted?.Invoke();

        logger.LogInformation("ECS update loop started successfully");
    }

    public void Tick(float deltaTime)
    {
        var started = Stopwatch.GetTimestamp();
        if (Update(deltaTime))
            Updated?.Invoke(started, Stopwatch.GetTimestamp() - started);
    }

    private bool Update(float deltaTime)
    {
        if (!IsRunning)
        {
            logger.LogError("ECS update loop is not running. Call `Start()` first.");
            return false;
        }

        _applicationTime += deltaTime;

        using var internedStrings = InternedStrings.Enter(InternedStringIndex);
        archetypes.SystemRoot.Update(new UpdateTick(deltaTime, _applicationTime));
        return true;
    }

    public void Wait(Task task)
    {
        var stopwatch = Stopwatch.StartNew();
        while (true)
        {
            if (task.IsCompleted || task.IsFaulted || task.IsCanceled)
                break;

            Update(stopwatch.ElapsedMilliseconds);
            stopwatch.Restart();

            // FIXME: This is very ugly
            Thread.Sleep(Constants.ClientEcsUpdateRateMs);
        }
    }
    
    public T? Wait<T>(Task<T> task)
    {
        var stopwatch = Stopwatch.StartNew();
        while (true)
        {
            if (task.IsCompleted)
            {
                return task.Result;
            }
            
            if (task.IsFaulted || task.IsCanceled)
                break;

            Update(stopwatch.ElapsedMilliseconds);
            stopwatch.Restart();

            // FIXME: This is very ugly
            Thread.Sleep(Constants.ClientEcsUpdateRateMs);
        }

        return default;
    }

    public void Stop()
    {
        if (!IsRunning)
        {
            logger.LogError("ECS update loop is not running. Cannot stop.");
            return;
        }

        IsRunning = false;

        OnStopped?.Invoke();

        logger.LogInformation("ECS update loop stopped.");
    }

    public void AddSystem(BaseSystem system)
    {
        archetypes.SystemRoot.Add(system);
    }

    public void AddSystem<T>()
        where T : BaseSystem, new()
    {
        archetypes.SystemRoot.Add(new T());
    }

    public void RemoveSystem(BaseSystem system)
    {
        archetypes.SystemRoot.Remove(system);
    }
}