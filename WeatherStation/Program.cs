using Serilog;
using WeatherStation.Configuration;
using WeatherStation.Logging;
using WeatherStation.Security;

// Setting up serilog bootstrap 
LoggingSetup.CreateBootstrapLogger();

try
{
  var builder = WebApplication.CreateBuilder(args);

  builder.AddWeatherStationLogging();

  builder.Services.AddControllers();
  builder.Services.Configure<ApiKeySetting>(builder.Configuration.GetSection("ApiKey"));

  if (string.IsNullOrEmpty(builder.Configuration["ApiKey:Value"]))
  {
    throw new InvalidOperationException(
        "No ApiKey:Value is configured. Please configure it and restart the WeatherStation service.");
  }

  builder.Services.AddEndpointsApiExplorer();
  builder.Services.AddSwaggerGen();

  var app = builder.Build();

  if (app.Environment.IsDevelopment())
  {
    app.UseSwagger();
    app.UseSwaggerUI();
  }

  app.UseHttpsRedirection();
  app.UseWeatherStationRequestLogging();            
  app.UseMiddleware<ApiKeyMiddleware>();
  app.MapControllers();

  app.Run();
}
catch (Exception ex)
{
  Log.Fatal(ex, "WeatherStation service terminated unexpectedly");
}
finally
{
  Log.CloseAndFlush();                                 
}