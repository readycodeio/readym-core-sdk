using System;
using Microsoft.Extensions.Logging;

namespace ReadyM.Native.Tests;

/// <summary>Throws on anything logged at Error or above, so a test that unexpectedly logs an error fails.</summary>
internal class FailOnErrorLogger : ILogger
{
    public IDisposable BeginScope<TState>(TState state) where TState : notnull => NoScope.Instance;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
        Func<TState, Exception?, string> formatter)
    {
        if (logLevel >= LogLevel.Error)
            throw new InvalidOperationException(
                $"Unexpected {logLevel} log: {formatter(state, exception)}" +
                (exception is null ? string.Empty : $" | {exception}"));
    }

    private sealed class NoScope : IDisposable
    {
        public static readonly NoScope Instance = new();

        public void Dispose() { }
    }
}
