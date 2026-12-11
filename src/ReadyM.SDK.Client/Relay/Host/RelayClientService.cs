using Microsoft.Extensions.Logging;
using Nito.AsyncEx;
using ReadyM.Api.Multiplayer.Client;

namespace ReadyM.SDK.Client.Relay.Host;

internal sealed class RelayClientService(IRelayClient relayClient, ILogger logger) : IDisposable
{
    private AsyncContextThread? _isolatedNoParallelismAsyncContextThread;
    private Task? _task;
    private CancellationTokenSource? _source;

    public bool IsRunning { get; private set; }

    public void Dispose()
    {
        if (IsRunning)
            Stop();

        _isolatedNoParallelismAsyncContextThread?.Dispose();
        _task?.Dispose();
        _source?.Dispose();
    }

    public void Start()
    {
        if (IsRunning)
            return;
        IsRunning = true;

        logger.LogInformation("Starting RelayClientService...");

        _source = new CancellationTokenSource();
        var stoppingToken = _source.Token;

        var startedEvent = new ManualResetEventSlim();

        _isolatedNoParallelismAsyncContextThread = new AsyncContextThread();

        _task = _isolatedNoParallelismAsyncContextThread.Factory.Run(async () =>
        {
            try
            {
                relayClient.Start();
            }
            finally
            {
                startedEvent.Set();
            }

            await relayClient.RunAsync(stoppingToken);
        });

        startedEvent.Wait(stoppingToken);

        logger.LogInformation("Started RelayClientService.");
    }

    public void Stop()
    {
        if (!IsRunning)
            return;

        logger.LogInformation("Stopping RelayClientService...");

        _source?.Cancel();

        // The loop must end before the thread is joined: a joined context thread exits once its queue is empty and
        // then drops what the loop's waits post to it, so the loop would never end.
        try
        {
            _task?.GetAwaiter().GetResult();
        }
        finally
        {
            _isolatedNoParallelismAsyncContextThread?.Join();
        }

        IsRunning = false;
        relayClient.Stop();

        logger.LogInformation("Stopped RelayClientService.");
    }
}