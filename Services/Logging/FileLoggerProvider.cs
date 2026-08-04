using System.Text;
using Microsoft.Extensions.Logging;

namespace AnimeShazam.Services.Logging;

public sealed class FileLoggerProvider(LogFileManager logFiles) : ILoggerProvider
{
    private readonly SemaphoreSlim _lock = new(1, 1);

    public ILogger CreateLogger(string categoryName) => new FileLogger(categoryName, logFiles, _lock);

    public void Dispose() => _lock.Dispose();

    private sealed class FileLogger(string categoryName, LogFileManager logFiles, SemaphoreSlim @lock) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel))
                return;

            var line = new StringBuilder()
                .Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff"))
                .Append(" [").Append(logLevel).Append("] ")
                .Append(categoryName).Append(": ")
                .Append(formatter(state, exception));

            if (exception is not null)
                line.Append(Environment.NewLine).Append(exception);

            @lock.Wait();
            try
            {
                File.AppendAllText(logFiles.GetTodayLogPath(), line.ToString() + Environment.NewLine);
            }
            finally
            {
                @lock.Release();
            }
        }
    }
}
