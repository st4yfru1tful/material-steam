using Microsoft.Extensions.Logging;
using Serilog;
using Serilog.Events;
using Serilog.Extensions.Logging;
using Serilog.Formatting.Json;
using MaterialSteam.Services.Paths;

namespace MaterialSteam.Services.Logging;

/// <summary>
/// Creates newline-delimited, structured JSON logs with bounded daily rotation.
/// The returned factory owns the underlying logger and must be disposed at exit.
/// </summary>
public static class MaterialSteamLogging
{
    public static ILoggerFactory CreateLoggerFactory(
        AppDataPaths paths,
        LogLevel minimumLevel = LogLevel.Information,
        int retainedDays = 14,
        long fileSizeLimitBytes = 10 * 1024 * 1024)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(retainedDays);
        ArgumentOutOfRangeException.ThrowIfLessThan(fileSizeLimitBytes, 1024);

        paths.EnsureCreated();

        var logger = new LoggerConfiguration()
            .MinimumLevel.Is(ToSerilogLevel(minimumLevel))
            .Enrich.FromLogContext()
            .Enrich.WithProperty("Application", "MaterialSteam")
            .Enrich.WithProperty("ProcessId", Environment.ProcessId)
            .WriteTo.File(
                formatter: new JsonFormatter(renderMessage: true),
                path: Path.Combine(paths.LogsDirectory, "material-steam-.jsonl"),
                rollingInterval: RollingInterval.Day,
                retainedFileCountLimit: retainedDays,
                fileSizeLimitBytes: fileSizeLimitBytes,
                rollOnFileSizeLimit: true,
                shared: true,
                flushToDiskInterval: TimeSpan.FromSeconds(2))
            .CreateLogger();

        return new SerilogLoggerFactory(logger, dispose: true);
    }

    private static LogEventLevel ToSerilogLevel(LogLevel level) => level switch
    {
        LogLevel.Trace => LogEventLevel.Verbose,
        LogLevel.Debug => LogEventLevel.Debug,
        LogLevel.Information => LogEventLevel.Information,
        LogLevel.Warning => LogEventLevel.Warning,
        LogLevel.Error => LogEventLevel.Error,
        LogLevel.Critical => LogEventLevel.Fatal,
        LogLevel.None => LogEventLevel.Fatal,
        _ => LogEventLevel.Information,
    };
}
