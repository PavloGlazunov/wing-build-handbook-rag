using Microsoft.Extensions.Logging;

namespace WingBuildHandbook.Tests.Fakes;

/// <summary>Records every log entry so tests can assert on level, message and exception.</summary>
public sealed class ListLogger : ILogger
{
    public sealed record Entry(LogLevel Level, string Message, Exception? Exception);

    public List<Entry> Entries { get; } = [];

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
        Entries.Add(new Entry(logLevel, formatter(state, exception), exception));
}
