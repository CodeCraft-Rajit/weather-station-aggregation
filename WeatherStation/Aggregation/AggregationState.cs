using WeatherStation.Aggregation.Interfaces;

namespace WeatherStation.Aggregation
{
  /// <summary>
  /// Maintains the state of a single aggregation request.
  /// </summary>
  public sealed class AggregationState
  {
    /// <summary>
    /// A dictionary of aggregators, keyed by the raw station name.
    /// </summary>
    public Dictionary<string, IWeatherAggregator> Stations = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The total number of valid rows processed.
    /// </summary>
    public long Rows;

    /// <summary>
    /// The total number of invalid or malformed lines encountered.
    /// </summary>
    public long BadLines;

    /// <summary>
    /// The current line number being processed.
    /// </summary>
    public long LineNumber;
  }
}
