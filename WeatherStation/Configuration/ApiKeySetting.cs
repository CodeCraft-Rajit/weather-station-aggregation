namespace WeatherStation.Configuration
{
  /// <summary>
  /// Represents the configuration setting for the API key used for security authentication.
  /// </summary>
  public class ApiKeySetting
  {
    /// <summary>
    /// Gets or sets the API key value.
    /// </summary>
    public string Value { get; set; } = string.Empty;
  }
}
