namespace WeatherStation.Aggregation
{
  /// <summary>
  /// Represents the aggregated temperature statistics for a specific weather station.
  /// </summary>
  /// <param name="StationName">The name of the weather station.</param>
  /// <param name="Min">The minimum temperature measured.</param>
  /// <param name="Mean">The mean temperature measured.</param>
  /// <param name="Max">The maximum temperature measured.</param>
  public record StationMeasurementsResults(string StationName, decimal Min, decimal Mean, decimal Max);
}
