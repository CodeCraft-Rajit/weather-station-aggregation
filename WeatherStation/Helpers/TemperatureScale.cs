namespace WeatherStation.Helpers
{
  /// <summary>
  /// Provides utility methods for converting temperatures between decimal degrees and tenths of a degree.
  /// </summary>
  public static class TemperatureScale
  {
    /// <summary>
    /// Converts a temperature in decimal degrees to tenths of a degree.
    /// </summary>
    /// <param name="degrees">The temperature in decimal degrees.</param>
    /// <returns>The temperature in tenths of a degree as an integer.</returns>
    public static int ToTenths(decimal? degrees) => (int)(degrees * 10m);

    /// <summary>
    /// Converts a temperature in tenths of a degree back to decimal degrees.
    /// </summary>
    /// <param name="tenths">The temperature in tenths of a degree.</param>
    /// <returns>The temperature in decimal degrees.</returns>
    public static decimal FromTenths(long tenths) => new decimal((int)Math.Abs(tenths), 0, 0, tenths < 0, 1);
  }
}
