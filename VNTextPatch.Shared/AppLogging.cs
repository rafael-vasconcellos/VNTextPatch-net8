using System;
using System.IO;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Logging.Console;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;


namespace VNTextPatch.Shared
{
    public static class AppLogging
    {
        private static readonly ILoggerFactory LoggerFactory =
            Microsoft.Extensions.Logging.LoggerFactory.Create(builder =>
            {
                //builder.AddProvider(new SynchronousConsoleLoggerProvider());
                builder.AddConsole(options => options.FormatterName = PlainConsoleFormatter.FormatterName);
                builder.Services.TryAddEnumerable(
                    ServiceDescriptor.Singleton<ConsoleFormatter, PlainConsoleFormatter>()
                );
            });

        static AppLogging()
        {
            AppDomain.CurrentDomain.ProcessExit += (_, _) => LoggerFactory.Dispose();
        }

        public static ILogger<T> CreateLogger<T>() => LoggerFactory.CreateLogger<T>();

        public static ILogger Default { get; } = LoggerFactory.CreateLogger("VNTextPatch");
    }

    /// <summary>
    /// Console logger provider that writes messages synchronously.
    /// </summary>
    internal sealed class SynchronousConsoleLoggerProvider : ILoggerProvider
    {
        private readonly object _writeLock = new();

        public ILogger CreateLogger(string categoryName) => new SynchronousConsoleLogger(_writeLock);

        public void Dispose() {}
    }

    internal sealed class SynchronousConsoleLogger : ILogger
    {
        private readonly object _writeLock;

        public SynchronousConsoleLogger(object writeLock)
        {
            _writeLock = writeLock;
        }

        public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None;

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull =>
            NoopDisposable.Instance;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel)) return;

            string? message = formatter(state, exception);

            if (message is null && exception is null) return;

            (string level, string color) = logLevel switch
            {
                LogLevel.Trace => ("trce", "\u001b[37m"),
                LogLevel.Debug => ("dbug", "\u001b[37m"),
                LogLevel.Information => ("info", "\u001b[32m"),
                LogLevel.Warning => ("warn", "\u001b[33m"),
                LogLevel.Error => ("fail", "\u001b[31m"),
                LogLevel.Critical => ("crit", "\u001b[37;41m"),
                _ => ("none", "\u001b[39m")
            };

            lock (_writeLock)
            {
                TextWriter writer = Console.Out;

                writer.Write(color);
                writer.Write(level);

                if (logLevel == LogLevel.Information)
                    writer.Write("\u001b[39m\u001b[49m");

                writer.Write(": ");
                writer.WriteLine(message);

                if (exception is not null) writer.WriteLine(exception);

                writer.Write("\u001b[39m\u001b[49m");
                writer.Flush();
            }
        }
    }

    internal sealed class NoopDisposable : IDisposable
    {
        public static readonly NoopDisposable Instance = new();

        private NoopDisposable() {}

        public void Dispose() {}
    }

    public sealed class PlainConsoleFormatter : ConsoleFormatter
    {
        public const string FormatterName = "MessageOnly";
        public PlainConsoleFormatter() : base(FormatterName) { }

        public override void Write<TState>(
            in LogEntry<TState> logEntry,
            IExternalScopeProvider? scopeProvider,
            TextWriter textWriter)
        {
            string? message = logEntry.Formatter?.Invoke(logEntry.State, logEntry.Exception);
            if (message is null && logEntry.Exception is null)
                return;

            (string level, string color) = logEntry.LogLevel switch
            {
                LogLevel.Trace => ("trce", "\u001b[37m"),
                LogLevel.Debug => ("dbug", "\u001b[37m"),
                LogLevel.Information => ("info", "\u001b[32m"),
                LogLevel.Warning => ("warn", "\u001b[33m"),
                LogLevel.Error => ("fail", "\u001b[31m"),
                LogLevel.Critical => ("crit", "\u001b[37;41m"),
                _ => ("none", "\u001b[39m")
            };

            textWriter.Write(color);
            textWriter.Write(level);
            if (logEntry.LogLevel is LogLevel.Information) textWriter.Write("\u001b[39m\u001b[49m");
            textWriter.Write(": ");
            textWriter.WriteLine(message);

            if (logEntry.Exception is not null)
                textWriter.WriteLine(logEntry.Exception);
            textWriter.Write("\u001b[39m\u001b[49m");
        }
    }

}
