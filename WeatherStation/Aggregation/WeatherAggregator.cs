using System;
using WeatherStation.Aggregation.Interfaces;

namespace WeatherStation.Aggregation
{
  /// <summary>
  /// Implements the <see cref="IWeatherAggregator"/> interface to track and calculate statistics for weather measurements.
  /// </summary>
  public sealed class WeatherAggregator: IWeatherAggregator
  {
    /// <summary>
    /// The sum of all temperature measurements added to the aggregator.
    /// </summary>
    private long Sum;

    /// <summary>
    /// The total number of temperature measurements added to the aggregator.
    /// </summary>
    private long Count;

    /// <summary>
    /// Gets the display name of the aggregator.
    /// </summary>
    public string DisplayName { get; }

    /// <summary>
    /// Gets the minimum temperature measured (in tenths of a degree).
    /// </summary>
    public int Min { get; private set; } = int.MaxValue;

    /// <summary>
    /// Gets the maximum temperature measured (in tenths of a degree).
    /// </summary>
    public int Max { get; private set; } = int.MinValue;


    /// <summary>
    /// Initializes a new instance of the <see cref="WeatherAggregator"/> class.
    /// </summary>
    /// <param name="displayName">The display name for this aggregator.</param>
    public WeatherAggregator(string displayName)
    {
      DisplayName = displayName;
    }

    /// <summary>
    /// Adds a new temperature measurement to the aggregator and updates the minimum, maximum, and running sum.
    /// </summary>
    /// <param name="tenths">The temperature measurement in tenths of a degree.</param>
    public void Add(int tenths)
    {
      if (tenths < Min) Min = tenths;
      if (tenths > Max) Max = tenths;
      Sum += tenths;
      Count++;
    }

    /// <summary>
    /// Gets the mean temperature measured (in tenths of a degree), rounded to the nearest whole number.
    /// </summary>
    /// <returns>The calculated mean temperature in tenths of a degree.</returns>
    public long MeanTenths
    {
      get
        {
        if (Count == 0) return 0;
        long q = Sum / Count;    // truncating toward zero
        long r = Sum % Count;     // remainder

        if (2 * Math.Abs(r) >= Count)    // if the fraction is half or more(r / _count >= 0.5), bump q by one.Multiplying both sides by 2 * _count avoids decimals: 2 * r >= _count.
        {
          q += Math.Sign(Sum);       //adds, 1 for positive no ,-1 for negative no and 0 for 0
        }

        return q;
      }
    }
  }
}
