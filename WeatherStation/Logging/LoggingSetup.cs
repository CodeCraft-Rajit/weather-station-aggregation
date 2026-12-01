namespace WeatherStation.Logging
{
  using Serilog;
  using Serilog.Events;

  /// <summary>
  /// Provides utility methods for configuring and initializing the Serilog logging system for the Weather Station application.
  /// </summary>
  public static class LoggingSetup
  {
    private const string OutputTemplate =
        "{Timestamp:yyyy-MM-dd HH:mm:ss.fff} [{Level:u3}] {SourceContext}: {Message:lj}{NewLine}{Exception}";

    /// <summary>
    /// Minimal logger used only while the app is starting, so startup errors
    /// (e.g. missing API key) are still captured before the real logger exists.
    /// </summary>
    public static void CreateBootstrapLogger()
    {
      Log.Logger = new LoggerConfiguration()
          .MinimumLevel.Information()
          .WriteTo.Console(outputTemplate: OutputTemplate)
          .CreateBootstrapLogger();
    }

    /// <summary>
    /// Configures Serilog: console + one file per application start.
    /// Directory and levels can be changed in appsettings.json.
    /// </summary>
    public static WebApplicationBuilder AddWeatherStationLogging(this WebApplicationBuilder builder)
    {
      // Folder is configurable: "Logging:Directory". Defaults to "logs".
      var directory = builder.Configuration["Logging:Directory"] ?? "logs";

      // Unique file per run: logs/weatherstation-20261129-143015.log
      var logFile = Path.Combine(directory, $"weatherstation-{DateTime.Now:yyyyMMdd-HHmmss}.log");

      builder.Host.UseSerilog((context, services, configuration) => configuration
          .MinimumLevel.Information()
          .MinimumLevel.Override("Microsoft.AspNetCore", LogEventLevel.Warning)
          .MinimumLevel.Override("System", LogEventLevel.Warning)
          .ReadFrom.Configuration(context.Configuration)   // lets appsettings override the levels above
          .ReadFrom.Services(services)
          .Enrich.FromLogContext()
          .WriteTo.Console(outputTemplate: OutputTemplate)
          .WriteTo.File(logFile, outputTemplate: OutputTemplate));

      return builder;
    }

    /// <summary>
    /// Logs one line per HTTP request
    /// </summary>
    public static WebApplication UseWeatherStationRequestLogging(this WebApplication app)
    {
      app.UseSerilogRequestLogging();
      return app;
    }
  }
}
