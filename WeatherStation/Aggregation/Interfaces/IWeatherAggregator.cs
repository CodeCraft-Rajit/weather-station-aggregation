namespace WeatherStation.Aggregation.Interfaces
{
  /// <summary>
  /// Defines the contract for a weather aggregator that collects and calculates statistics for temperature measurements.
  /// </summary>
  public interface IWeatherAggregator
  {
    /// <summary>
    /// Gets the display name of the aggregator.
    /// </summary>
    string DisplayName { get; }

    /// <summary>
    /// Gets the minimum temperature measured (in tenths of a degree).
    /// </summary>
    int Min { get; }

    /// <summary>
    /// Gets the maximum temperature measured (in tenths of a degree).
    /// </summary>
    int Max { get; }

    /// <summary>
    /// Gets the mean temperature measured (in tenths of a degree).
    /// </summary>
    long MeanTenths { get; }

    /// <summary>
    /// Adds a new temperature measurement to the aggregator.
    /// </summary>
    /// <param name="tenths">The temperature measurement in tenths of a degree.</param>
    public void Add(int tenths);
  }
}
