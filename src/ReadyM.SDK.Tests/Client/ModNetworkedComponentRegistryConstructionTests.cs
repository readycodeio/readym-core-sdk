using System.Runtime.CompilerServices;
using Microsoft.Extensions.Logging;
using ReadyM.Api.Multiplayer.ECS.Registry;
using ReadyM.Relay.Server.Sdk.Ecs.Components;
using ReadyM.SDK.TestHarness;

namespace ReadyM.SDK.Tests.Client;

/// <summary>A registration that throws makes the registry's constructor throw and leaves no undisposed delegate store.</summary>
public class ModNetworkedComponentRegistryConstructionTests
{
    // Records what is logged and never throws, since the entry that matters arrives on the finalizer thread
    private sealed class RecordingLogger : ILogger<ModNetworkedComponentRegistry>
    {
        private readonly List<string> _errors = [];

        public IReadOnlyList<string> Errors
        {
            get
            {
                lock (_errors)
                    return [.. _errors];
            }
        }

        public IDisposable BeginScope<TState>(TState state) where TState : notnull => new NoScope();

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (logLevel < LogLevel.Error)
                return;

            lock (_errors)
                _errors.Add(formatter(state, exception));
        }

        private sealed class NoScope : IDisposable
        {
            public void Dispose() { }
        }
    }

    private sealed class ThrowingRegistration : INetworkedComponentRegistration
    {
        public void Register(INetworkedComponentRegistry registry) => throw new InvalidOperationException("registration failed");
    }

    // Outside the test method, so nothing of the failed construction is still referenced when the GC runs
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ConstructWithThrowingRegistration(ILogger<ModNetworkedComponentRegistry> logger)
        => Assert.Throws<InvalidOperationException>(() => new ModNetworkedComponentRegistry(
            [new ThrowingRegistration()], logger, new StubChangeTracking(), new StubInternedStrings(), new FakeNetworkedEntities()));

    [Fact]
    public void A_throwing_registration_leaves_no_undisposed_delegate_store()
    {
        var logger = new RecordingLogger();

        ConstructWithThrowingRegistration(logger);
        GC.Collect();
        GC.WaitForPendingFinalizers();

        Assert.Empty(logger.Errors);
    }
}
