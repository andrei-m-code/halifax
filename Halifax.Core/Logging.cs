using Destructurama;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Serilog;
using Serilog.Events;
using Serilog.Sinks.SystemConsole.Themes;
using ILogger = Serilog.ILogger;

/// <summary>
/// Serilog-based logging facade with pre-configured console output.
/// </summary>
// ReSharper disable once CheckNamespace
public static class L
{
    private static readonly Lock configureLock = new();

    // Serilog builds a LoggerConfiguration only once, so changes made after the first log are replayed on a new one.
    private static readonly List<Action<LoggerConfiguration>> changes = [];
    private static bool isReplaced;

    private static LoggerConfiguration configuration = CreateDefaultConfiguration();
    private static Lazy<ILogger> loggerLazy = new(configuration.CreateLogger);

    private static LoggerConfiguration CreateDefaultConfiguration() => new LoggerConfiguration()
        .MinimumLevel.Debug()
        //.Destructure.ToMaximumStringLength(1000)
        .Destructure.ToMaximumDepth(5)
        .Destructure.UsingAttributes()
        .MinimumLevel.Override("Microsoft", LogEventLevel.Warning)
        .MinimumLevel.Override("System", LogEventLevel.Error)
        .Enrich.FromLogContext()
        .WriteTo.Console(
            outputTemplate: "[{Timestamp:M/d, HH:mm:ss} {Level:u3}] {Message:lj}{NewLine}{Exception}",
            theme: AnsiConsoleTheme.Literate);

    private static ILogger Log => loggerLazy.Value;

    /// <summary>
    /// Configures the logger by modifying the existing <see cref="LoggerConfiguration"/>.
    /// </summary>
    /// <remarks>
    /// Can be called at any time. After the first log the logger is rebuilt: the action, and the ones passed
    /// earlier, run again on a new configuration.
    /// </remarks>
    /// <param name="configure">Action to modify the logger configuration.</param>
    /// <exception cref="InvalidOperationException">
    /// The configuration was replaced with <see cref="Configure(LoggerConfiguration)"/> and has already been used.
    /// </exception>
    public static void Configure(Action<LoggerConfiguration> configure)
    {
        lock (configureLock)
        {
            if (!loggerLazy.IsValueCreated)
            {
                configure(configuration);
                changes.Add(configure);
                return;
            }

            if (isReplaced)
            {
                throw new InvalidOperationException(
                    "The logger configuration was replaced and is already in use. Pass a new LoggerConfiguration instead");
            }

            var updated = CreateDefaultConfiguration();
            changes.ForEach(change => change(updated));
            configure(updated);
            changes.Add(configure);

            // Disposed before the new logger is built: it may open the same file.
            (loggerLazy.Value as IDisposable)?.Dispose();
            configuration = updated;
            loggerLazy = new(updated.CreateLogger);
        }
    }
    
    /// <summary>
    /// Replaces the logger configuration entirely.
    /// </summary>
    /// <param name="loggerConfiguration">The new logger configuration.</param>
    public static void Configure(LoggerConfiguration loggerConfiguration)
    {
        lock (configureLock)
        {
            // The previous logger is not disposed: its sinks may be shared with the new configuration.
            configuration = loggerConfiguration;
            isReplaced = true;
            loggerLazy = new(loggerConfiguration.CreateLogger);
        }
    }
    
    /// <summary>Logs an information message with a single property value.</summary>
    /// <typeparam name="TPropertyValue">The type of the property value.</typeparam>
    /// <param name="messageTemplate">The message template with a single placeholder.</param>
    /// <param name="propertyValue">The value to substitute into the template.</param>
    public static void Info<TPropertyValue>(string messageTemplate, TPropertyValue propertyValue) =>
        Log.Information(messageTemplate, propertyValue);

    /// <summary>Logs an information message.</summary>
    /// <param name="messageTemplate">The message template.</param>
    /// <param name="propertyValues">The values to substitute into the template placeholders.</param>
    public static void Info(string messageTemplate, params object[] propertyValues) =>
        Log.Information(messageTemplate, propertyValues);

    /// <summary>Logs a warning message.</summary>
    /// <param name="messageTemplate">The message template.</param>
    /// <param name="propertyValues">The values to substitute into the template placeholders.</param>
    public static void Warning(string messageTemplate, params object[] propertyValues) =>
        Log.Warning(messageTemplate, propertyValues);

    /// <summary>Logs a warning message with an exception.</summary>
    /// <param name="exception">The exception associated with the warning.</param>
    /// <param name="messageTemplate">The message template.</param>
    /// <param name="propertyValues">The values to substitute into the template placeholders.</param>
    public static void Warning(Exception exception, string messageTemplate, params object[] propertyValues) =>
        Log.Warning(exception, messageTemplate, propertyValues);

    /// <summary>Logs an error message.</summary>
    /// <param name="messageTemplate">The message template.</param>
    /// <param name="propertyValues">The values to substitute into the template placeholders.</param>
    public static void Error(string messageTemplate, params object[] propertyValues) =>
        Log.Error(messageTemplate, propertyValues);

    /// <summary>Logs an error message with an exception.</summary>
    /// <param name="exception">The exception associated with the error.</param>
    /// <param name="messageTemplate">The message template.</param>
    /// <param name="propertyValues">The values to substitute into the template placeholders.</param>
    public static void Error(Exception exception, string messageTemplate, params object[] propertyValues) =>
        Log.Error(exception, messageTemplate, propertyValues);

    /// <summary>Logs a fatal error message.</summary>
    /// <param name="messageTemplate">The message template.</param>
    /// <param name="propertyValues">The values to substitute into the template placeholders.</param>
    /// <remarks>Currently writes at the <c>Error</c> level.</remarks>
    public static void Fatal(string messageTemplate, params object[] propertyValues) =>
        Log.Error(messageTemplate, propertyValues);

    /// <summary>Logs a fatal error message with an exception.</summary>
    /// <param name="exception">The exception associated with the fatal error.</param>
    /// <param name="messageTemplate">The message template.</param>
    /// <param name="propertyValues">The values to substitute into the template placeholders.</param>
    /// <remarks>Currently writes at the <c>Error</c> level.</remarks>
    public static void Fatal(Exception exception, string messageTemplate, params object[] propertyValues) =>
        Log.Error(exception, messageTemplate, propertyValues);
}

/// <summary>
/// Extension methods for <see cref="IServiceCollection"/> logging configuration.
/// </summary>
public static class ServicesExtensions
{
    /// <summary>
    /// Raises the minimum log level for the <c>Microsoft</c> and <c>System</c> categories to
    /// <see cref="LogLevel.Critical"/>, silencing their noisy framework logs.
    /// </summary>
    /// <param name="services">The service collection to configure.</param>
    public static void CleanupDefaultLogging(this IServiceCollection services) =>
        services.CleanupDefaultLogging(LogLevel.Critical);

    /// <summary>
    /// Sets the minimum level of the <c>Microsoft</c> and <c>System</c> log categories.
    /// </summary>
    /// <param name="services">The service collection to configure.</param>
    /// <param name="minimumLevel">The lowest level written for those categories; <see cref="LogLevel.Critical"/> silences them.</param>
    public static void CleanupDefaultLogging(this IServiceCollection services, LogLevel minimumLevel)
    {
        services.AddLogging(logging => logging
            .AddFilter("Microsoft", minimumLevel)
            .AddFilter("System", minimumLevel));
    }
}

/// <summary>
/// Marks a property to be excluded from structured log output.
/// </summary>
public class NotLoggedAttribute : Destructurama.Attributed.NotLoggedAttribute {}