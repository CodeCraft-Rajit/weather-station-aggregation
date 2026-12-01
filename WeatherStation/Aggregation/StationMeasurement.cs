namespace WeatherStation.Aggregation
{
  /// <summary>
  /// Represents a temperature measurement from a specific weather station.
  /// </summary>
  public struct StationMeasurement
  {
    /// <summary>
    /// Gets or sets the name of the weather station that took the measurement.
    /// </summary>
    public string StationName { get; set; }

    /// <summary>
    /// Gets or sets the measured temperature.
    /// </summary>
    public decimal? Temperature { get; set; }
  }
}
