using Serilog;
using Serilog.Formatting.Compact;

namespace Lynk.PC.Infrastructure;

public static class LoggingSetup
{
    /// <summary>
    /// Creates the application logger: structured compact JSON, one file per day, 14 days kept.
    /// Files are opened with sharing enabled so diagnostics export can read them while logging.
    /// </summary>
    public static Serilog.Core.Logger CreateLogger(AppPaths paths, Serilog.Events.LogEventLevel minimumLevel = Serilog.Events.LogEventLevel.Information)
    {
        Directory.CreateDirectory(paths.LogDirectory);
        return new LoggerConfiguration()
            .MinimumLevel.Is(minimumLevel)
            .MinimumLevel.Override("Microsoft", Serilog.Events.LogEventLevel.Warning)
            .Enrich.WithProperty("App", "pc-app")
            .WriteTo.File(
                new CompactJsonFormatter(),
                Path.Combine(paths.LogDirectory, "pc-app-.log"),
                rollingInterval: RollingInterval.Day,
                retainedFileCountLimit: 14,
                shared: true,
                flushToDiskInterval: TimeSpan.FromSeconds(1))
            .CreateLogger();
    }
}
