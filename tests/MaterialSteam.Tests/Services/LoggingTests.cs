using MaterialSteam.Services.Logging;
using MaterialSteam.Services.Paths;
using Microsoft.Extensions.Logging;

namespace MaterialSteam.Tests.Services;

public sealed class LoggingTests
{
    [Fact]
    public void Logger_WritesStructuredJsonWithProperties()
    {
        using var temporary = new TemporaryDirectory();
        var paths = new AppDataPaths(temporary.Path);
        using (var loggerFactory = MaterialSteamLogging.CreateLoggerFactory(paths))
        {
            var logger = loggerFactory.CreateLogger("Startup");
            logger.LogInformation("Discovered {GameCount} games", 17);
        }

        var logPath = Assert.Single(Directory.EnumerateFiles(paths.LogsDirectory, "material-steam-*.jsonl"));
        var text = File.ReadAllText(logPath);
        Assert.Contains("\"GameCount\":17", text, StringComparison.Ordinal);
        Assert.Contains("\"Application\":\"MaterialSteam\"", text, StringComparison.Ordinal);
    }
}
