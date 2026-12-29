using Microsoft.Extensions.Logging;

namespace ReadyM.SDK.TestHarness;

/// <summary>Keeps every error logged, for a test that expects one.</summary>
internal sealed class ErrorRecordingLogger : ILogger
{
    public List<string> Errors { get; } = [];

    /// <summary>What each error was logged with, beside <see cref="Errors"/>.</summary>
    public List<Exception?> Exceptions { get; } = [];

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
        Func<TState, Exception?, string> formatter)
    {
        if (logLevel < LogLevel.Error)
            return;

        Errors.Add(formatter(state, exception));
        Exceptions.Add(exception);
    }
}
