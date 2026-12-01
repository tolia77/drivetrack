using Microsoft.Extensions.Logging;

namespace DriveTrack.Integration.Tests.Support;

// Thread-safe: side effects log from a background loop while the test reads.
internal sealed class RecordingLogger : ILoggerProvider
{
    private readonly Lock _gate = new();
    private readonly List<Record> _records = [];

    internal sealed record Record(LogLevel Level, string Category, string Message);

    public IReadOnlyList<Record> Records
    {
        get
        {
            lock (_gate)
            {
                return [.. _records];
            }
        }
    }

    public IReadOnlyList<string> Messages(LogLevel level, string category) =>
        [.. Records
            .Where(record => record.Level == level
                && record.Category.Contains(category, StringComparison.Ordinal))
            .Select(record => record.Message)];

    public ILogger CreateLogger(string categoryName) => new Sink(this, categoryName);

    public void Dispose()
    {
        // Records stay in memory so assertions can read them after the host is disposed.
    }

    private void Add(Record record)
    {
        lock (_gate)
        {
            _records.Add(record);
        }
    }

    private sealed class Sink(RecordingLogger owner, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            ArgumentNullException.ThrowIfNull(formatter);

            owner.Add(new Record(logLevel, category, formatter(state, exception)));
        }
    }
}
