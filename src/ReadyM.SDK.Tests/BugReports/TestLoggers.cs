using Microsoft.Extensions.Logging;

using ReadyM.SDK.Client.BugReports;

namespace ReadyM.SDK.Tests.BugReports;

/// <summary>Fails the test on anything logged at Error or above.</summary>
internal sealed class FailOnErrorLogger : ILogger
{
    public IDisposable BeginScope<TState>(TState state) where TState : notnull => NullScope.Instance;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
        Func<TState, Exception?, string> formatter)
    {
        if (logLevel >= LogLevel.Error)
            throw new InvalidOperationException(
                $"Unexpected {logLevel} log: {formatter(state, exception)}" +
                (exception is null ? string.Empty : $" | {exception}"));
    }
}

/// <summary>Records every entry, and still fails the test on an Error.</summary>
internal sealed class CapturingLogger : ILogger
{
    public readonly List<(LogLevel Level, string Message)> Entries = new();

    public IDisposable BeginScope<TState>(TState state) where TState : notnull => NullScope.Instance;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
        Func<TState, Exception?, string> formatter)
    {
        var message = formatter(state, exception);
        if (logLevel >= LogLevel.Error)
            throw new InvalidOperationException($"Unexpected {logLevel} log: {message}");

        Entries.Add((logLevel, message));
    }
}

internal sealed class NullScope : IDisposable
{
    public static readonly NullScope Instance = new();
    public void Dispose() { }
}
