using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http.Headers;
using System.Net;
using System.Text;
using System.Threading.Tasks;

namespace WeatherTestClient
{
  /// <summary>
  /// An HTTP request body that GENERATES the JSONL measurements while it is being sent.
  /// Nothing is held in memory or written to disk (unless SaveGeneratedTo is set), so the
  /// client can stream 1,000,000,000 rows using only a small fixed buffer.
  /// </summary>
  public sealed class JsonlMeasurmentSetup : HttpContent
  {
    /// <summary>
    /// The size of the buffer used for streaming the generated measurements.
    /// </summary>
    private const int BufferSize = 256 * 1024;

    /// <summary>
    /// A list of real-looking station names used to generate measurements.
    /// </summary>
    private static readonly string[] StationNames =
    {
        "Hamburg", "Bulawayo", "Palembang", "St. John's", "New York", "Rio de Janeiro",
        "Zürich", "Abidjan", "Accra", "Addis Ababa", "Adelaide", "Albuquerque", "Almaty",
        "Amsterdam", "Anchorage", "Ankara", "Antananarivo", "Athens", "Auckland", "Baghdad",
        "Bangkok", "Barcelona", "Beijing", "Beirut", "Belgrade", "Berlin", "Bogotá",
        "Boston", "Brisbane", "Brussels", "Bucharest", "Budapest", "Buenos Aires", "Cairo",
        "Calgary", "Cape Town", "Casablanca", "Chicago", "Colombo", "Copenhagen", "Dakar",
        "Dallas", "Damascus", "Dar es Salaam", "Denver", "Dhaka", "Dublin", "Edinburgh",
        "Fairbanks", "Fiji", "Florence", "Frankfurt", "Geneva", "Gold Coast", "Halifax",
        "Hanoi", "Helsinki", "Ho Chi Minh City", "Hong Kong", "Honolulu", "Houston",
        "Istanbul", "Jakarta", "Johannesburg", "Kabul", "Kampala", "Karachi", "Kathmandu",
        "Khartoum", "Kingston", "Kolkata", "Kuala Lumpur", "Lagos", "Las Vegas", "Lima",
        "Lisbon", "London", "Los Angeles", "Luanda", "Madrid", "Manila", "Marseille",
        "Mecca", "Melbourne", "Mexico City", "Miami", "Milan", "Minsk", "Montreal",
        "Moscow", "Mumbai", "Nairobi", "Nashville", "Oslo", "Ottawa", "Paris", "Perth",
        "Prague", "Reykjavík", "Riga", "Rome", "San Francisco", "Santiago", "São Paulo",
        "Seattle", "Seoul", "Shanghai", "Singapore", "Stockholm", "Sydney", "Taipei",
        "Tashkent", "Tehran", "Tokyo", "Toronto", "Tunis", "Vienna", "Warsaw", "Wellington",
        "Winnipeg", "Yakutsk", "Yangon", "Zagreb", "Port-au-Prince", "Saint-Denis"
    };

    /// <summary>
    /// The total number of measurements to generate.
    /// </summary>
    private readonly long _count;

    /// <summary>
    /// The seed for the random number generator to ensure repeatable runs.
    /// </summary>
    private readonly int _seed;

    /// <summary>
    /// Optional path to a file where the generated measurements should be saved.
    /// </summary>
    private readonly string? _saveTo;

    /// <summary>
    /// Pre-encoded byte arrays for the JSON line prefixes.
    /// </summary>
    private readonly byte[][] _linePrefixes;

    /// <summary>
    /// The number of rows written so far.
    /// </summary>
    private long _rowsWritten;

    /// <summary>
    /// The total number of bytes written so far.
    /// </summary>
    private long _bytesWritten;

    /// <summary>
    /// Gets the total number of rows written.
    /// </summary>
    public long RowsWritten => Interlocked.Read(ref _rowsWritten);

    /// <summary>
    /// Gets the total number of bytes written.
    /// </summary>
    public long BytesWritten => Interlocked.Read(ref _bytesWritten);

    /// <summary>
    /// Initializes a new instance of the <see cref="JsonlMeasurmentSetup"/> class.
    /// </summary>
    /// <param name="count">The number of measurements to generate.</param>
    /// <param name="seed">The seed for the random number generator.</param>
    /// <param name="saveTo">The optional path to save the generated measurements to a file.</param>
    public JsonlMeasurmentSetup(long count, int seed, string? saveTo)
    {
      _count = count;
      _seed = seed;
      _saveTo = string.IsNullOrWhiteSpace(saveTo) ? null : saveTo;

      Headers.ContentType = new MediaTypeHeaderValue("application/x-ndjson");

      // Pre-encode {"stationName":"<name>","temperature":  once per name and casing variant.
      // Mixed casing lets the service prove that names are aggregated case-insensitively.
      var prefixes = new List<byte[]>(StationNames.Length * 3);
      foreach (var name in StationNames)
      {
        foreach (var variant in new[] { name, name.ToLowerInvariant(), name.ToUpperInvariant() })
        {
          prefixes.Add(Encoding.UTF8.GetBytes($"{{\"stationName\":\"{variant}\",\"temperature\":"));
        }
      }
      _linePrefixes = prefixes.ToArray();
    }

    /// <summary>
    /// Determines whether the length of the content can be computed.
    /// For this generator, the length is unknown upfront.
    /// </summary>
    /// <param name="length">The computed length, or -1 if unknown.</param>
    /// <returns>False, as the length is not known beforehand.</returns>
    protected override bool TryComputeLength(out long length)
    {
      length = -1;
      return false;
    }

    /// <summary>
    /// Serializes the generated measurements to the provided stream.
    /// </summary>
    /// <param name="stream">The stream to write the measurements to.</param>
    /// <param name="context">The transport context.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
        SerializeToStreamAsync(stream, context, CancellationToken.None);

    /// <summary>
    /// Serializes the generated measurements to the provided stream asynchronously.
    /// </summary>
    /// <param name="stream">The stream to write the measurements to.</param>
    /// <param name="context">The transport context.</param>
    /// <param name="cancellationToken">A token to monitor for cancellation requests.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    protected override async Task SerializeToStreamAsync(
        Stream stream, TransportContext? context, CancellationToken cancellationToken)
    {
      var random = new Random(_seed);                 // fixed seed -> repeatable runs
      var buffer = new byte[BufferSize];
      int position = 0;
      long rowsInBuffer = 0;

      FileStream? copy = _saveTo is null
          ? null
          : new FileStream(_saveTo, FileMode.Create, FileAccess.Write, FileShare.Read, 81920, useAsync: true);

      try
      {
        for (long i = 0; i < _count; i++)
        {
          byte[] prefix = _linePrefixes[random.Next(_linePrefixes.Length)];

          // Longest possible tail is "-99.9}\n" = 7 bytes; keep a little spare room.
          if (position + prefix.Length + 16 > buffer.Length)
          {
            await FlushAsync(stream, copy, buffer, position, rowsInBuffer, cancellationToken);
            position = 0;
            rowsInBuffer = 0;
          }

          prefix.CopyTo(buffer.AsSpan(position));
          position += prefix.Length;

          // Temperature in tenths: -999 .. 999  ->  -99.9 .. 99.9
          position += WriteTenths(buffer.AsSpan(position), random.Next(-999, 1000));

          buffer[position++] = (byte)'}';
          buffer[position++] = (byte)'\n';
          rowsInBuffer++;
        }

        if (position > 0)
        {
          await FlushAsync(stream, copy, buffer, position, rowsInBuffer, cancellationToken);
        }
      }
      finally
      {
        if (copy is not null)
        {
          await copy.DisposeAsync();
        }
      }
    }

    /// <summary>
    /// Flushes the buffered data to the network stream and optionally to a file.
    /// </summary>
    /// <param name="stream">The network stream to write to.</param>
    /// <param name="copy">The optional file stream to write to.</param>
    /// <param name="buffer">The buffer containing the data to be written.</param>
    /// <param name="length">The number of bytes to write from the buffer.</param>
    /// <param name="rows">The number of rows written in this flush.</param>
    /// <param name="ct">A cancellation token to monitor for cancellation requests.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    private async Task FlushAsync(
        Stream stream, FileStream? copy, byte[] buffer, int length, long rows, CancellationToken ct)
    {
      await stream.WriteAsync(buffer.AsMemory(0, length), ct);
      if (copy is not null)
      {
        await copy.WriteAsync(buffer.AsMemory(0, length), ct);
      }

      Interlocked.Add(ref _rowsWritten, rows);
      Interlocked.Add(ref _bytesWritten, length);
    }

    /// <summary>
    /// Writes tenths as text with exactly one fractional digit: 344 -> "34.4", -89 -> "-8.9", 0 -> "0.0".
    /// Done by hand (no double/decimal formatting), so it is fast and independent of the machine's culture.
    /// </summary>
    /// <param name="destination">The span to write the formatted temperature into.</param>
    /// <param name="tenths">The temperature in tenths of a degree.</param>
    /// <returns>The number of bytes written to the destination span.</returns>
    private static int WriteTenths(Span<byte> destination, int tenths)
    {
      int n = 0;
      if (tenths < 0)
      {
        destination[n++] = (byte)'-';
        tenths = -tenths;
      }

      int whole = tenths / 10;
      int fraction = tenths % 10;

      if (whole >= 10)
      {
        destination[n++] = (byte)('0' + whole / 10);
      }
      destination[n++] = (byte)('0' + whole % 10);
      destination[n++] = (byte)'.';
      destination[n++] = (byte)('0' + fraction);
      return n;
    }
  }
}