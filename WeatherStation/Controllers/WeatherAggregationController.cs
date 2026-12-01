using Microsoft.AspNetCore.Mvc;
using System.Buffers;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.IO.Pipelines;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using WeatherStation.Aggregation;
using WeatherStation.Helpers;

namespace WeatherStation.Controllers
{
  /// <summary>
  /// Controller that provides an endpoint for aggregating weather temperature measurements from multiple stations.
  /// </summary>
  [ApiController]
  [Route("[controller]")]
  public class WeatherAggregationController : Controller
  {
    /// <summary>
    /// The maximum allowed length for a single line of input in bytes.
    /// </summary>
    private const int MaxLineBytes = 4096;

    /// <summary>
    /// JSON serialization options used for processing temperature measurements.
    /// </summary>
    private static readonly JsonSerializerOptions _options = new()
    {
      PropertyNameCaseInsensitive = true,
      Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
      PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    /// <summary>
    /// Logger for the controller.
    /// </summary>
    private readonly ILogger<WeatherAggregationController> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="WeatherAggregationController"/> class.
    /// </summary>
    /// <param name="logger">The logger for the controller.</param>
    public WeatherAggregationController(ILogger<WeatherAggregationController> logger)
    {
      _logger = logger;
    }

    /// <summary>
    /// Aggregates weather temperature measurements from the request body (JSONL format) and returns the statistics for each station.
    /// </summary>
    /// <param name="ct">A cancellation token to monitor for cancellation requests.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    [HttpPost(Name = "AggegrateWeatherTemperature")]
    [RequestSizeLimit(200_000_000_000)]
    [Consumes("application/x-ndjson", "application/jsonl")]
    [Produces("application/x-ndjson")]
    public async Task AggregateStationTemperature(CancellationToken ct)
    {
      string outcome = "Completed";
      var sw = Stopwatch.StartNew();
      var state = new AggregationState();

      try
      {
        _logger.LogInformation("Aggregation started. ContentLength={ContentLengthBytes}", Request.ContentLength?.ToString() ?? "unknown (chunked)");

        PipeReader reader = Request.BodyReader;

        while (true)
        {
          ReadResult result = await reader.ReadAsync(ct);
          ReadOnlySequence<byte> buffer = result.Buffer;

          // cut the buffer into lines, one at a time
          while (TryReadLine(ref buffer, out ReadOnlySequence<byte> line))
          {
            ProcessLine(line, state);
          }

          if (result.IsCompleted)
          {
            if (!buffer.IsEmpty) ProcessLine(buffer, state);   // last line without a trailing newline
            reader.AdvanceTo(buffer.End);
            break;
          }

          if (buffer.Length > MaxLineBytes)
            throw new InvalidDataException($"A line is longer than {MaxLineBytes} bytes.");

          // consumed up to buffer.Start (start of the unfinished line), examined everything
          reader.AdvanceTo(buffer.Start, buffer.End);
        }

        foreach (var s in state.Stations.Values.OrderBy(x => x.DisplayName, StringComparer.Ordinal))
        {
          var result = new StationMeasurementsResults(
              s.DisplayName,
              TemperatureScale.FromTenths(s.Min),
              TemperatureScale.FromTenths(s.MeanTenths),
              TemperatureScale.FromTenths(s.Max));
          await Response.WriteAsync(JsonSerializer.Serialize(result, _options) + "\n", ct);
        }
      }
      catch (OperationCanceledException)
      {
        outcome = "Cancelled";
        _logger.LogWarning("Client cancelled at line {LineNumber}", state.LineNumber);
      }
      catch (InvalidDataException ex)
      {
        outcome = "Rejected";
        _logger.LogWarning(ex, "Invalid input at line {LineNumber}", state.LineNumber);
        if (!Response.HasStarted) Response.StatusCode = StatusCodes.Status400BadRequest;
      }
      catch (BadHttpRequestException ex)
      {
        outcome = "BadRequest";
        _logger.LogWarning(ex, "Bad request at line {LineNumber}: {Message}", state.LineNumber, ex.Message);
        if (!Response.HasStarted) Response.StatusCode = ex.StatusCode;
      }
      catch (Exception ex)
      {
        outcome = "Failed";
        _logger.LogError(ex, "Aggregation failed at line {LineNumber}", state.LineNumber);
        if (!Response.HasStarted) Response.StatusCode = StatusCodes.Status500InternalServerError;
      }
      finally
      {
        _logger.LogInformation(
            "Aggregation {Outcome}. Rows={Rows} Bad={Bad} Elapsed={Elapsed}ms",
            outcome, state.Rows, state.BadLines, sw.ElapsedMilliseconds);
      }
    }

    /// <summary>
    /// Validates if the weather station measurement meets the required constraints.
    /// </summary>
    /// <param name="m">The measurement to validate.</param>
    /// <returns>True if the measurement is valid; otherwise, false.</returns>
    private static bool IsValid(StationMeasurement m)
    {
      // station name: present, and 1-100 bytes in UTF-8
      if (string.IsNullOrWhiteSpace(m.StationName)) return false;
      if (Encoding.UTF8.GetByteCount(m.StationName) > 100) return false;

      if (m.Temperature is null) return false;
      decimal t = m.Temperature.Value;

      // temperature: between -99.9 and 99.9, with at most one decimal digit
      if (m.Temperature < -99.9m || m.Temperature > 99.9m) return false;
      if (decimal.Round(t, 1) != m.Temperature) return false;// this is for rounding test

      return true;
    }

    /// <summary>
    /// Formats the station name to Camel case
    /// </summary>
    /// <param name="name">The station name to format.</param>
    /// <returns>The formatted station name.</returns>
    public static string FormatName(string name)
    {
      var chars = name.ToLowerInvariant().ToCharArray();
      bool startOfWord = true;

      for (int i = 0; i < chars.Length; i++)
      {
        if (startOfWord && char.IsLetter(chars[i]))
          chars[i] = char.ToUpperInvariant(chars[i]);

        startOfWord = char.IsWhiteSpace(chars[i]);
      }
      return new string(chars);
    }

    /// <summary>
    /// Attempts to read a single line from the provided <see cref="ReadOnlySequence{T}"/>.
    /// </summary>
    /// <param name="buffer">The current buffer of bytes. This is updated to move past the read line.</param>
    /// <param name="line">The sliced sequence containing the line content without the trailing newline character.</param>
    /// <returns>True if a newline was found and a line was extracted; otherwise, false.</returns>
    private static bool TryReadLine(ref ReadOnlySequence<byte> buffer, out ReadOnlySequence<byte> line)
    {
      SequencePosition? position = buffer.PositionOf((byte)'\n');
      if (position is null)
      {
        line = default;
        return false;
      }

      line = buffer.Slice(0, position.Value); // everything before new line
      buffer = buffer.Slice(buffer.GetPosition(1, position.Value)); // buffer starts after new line now
      return true;
    }

    /// <summary>
    /// Processes a single line of weather measurement data and updates the aggregation state.
    /// </summary>
    /// <param name="sequence">The byte sequence representing a single line of input.</param>
    /// <param name="state">The current aggregation state for the request.</param>
    private void ProcessLine(ReadOnlySequence<byte> sequence, AggregationState state)
    {
      state.LineNumber++;

      // Usually the line sits in one piece of memory. Only a line split across two pipe segments needs a copy.
      ReadOnlySpan<byte> line = sequence.IsSingleSegment ? sequence.FirstSpan : sequence.ToArray();

      if (!line.IsEmpty && line[^1] == (byte)'\r') line = line[..^1];   // CRLF files
      if (IsBlank(line)) return;

      StationMeasurement measurement;
      try
      {
        // Same serializer and options as before, but reading bytes: no line string is created.
        measurement = JsonSerializer.Deserialize<StationMeasurement>(line, _options);
      }
      catch (JsonException)
      {
        state.BadLines++;
        if (state.BadLines <= 10)
          _logger.LogWarning("Bad line encountered on Line {LineNumber}", state.LineNumber);
        return;
      }

      if (!IsValid(measurement))
      {
        state.BadLines++;
        if (state.BadLines <= 10)
          _logger.LogWarning("Invalid line encountered on Line {LineNumber}", state.LineNumber);
        return;
      }

      if (!state.Stations.TryGetValue(measurement.StationName!, out var station))
      {
        station = new WeatherAggregator(FormatName(measurement.StationName!));
        state.Stations[measurement.StationName!] = station;
      }

      station.Add(TemperatureScale.ToTenths(measurement.Temperature!.Value));
      state.Rows++;
    }

    /// <summary>
    /// Checks if a byte span is blank (contains only whitespace characters).
    /// </summary>
    /// <param name="line">The byte span to check.</param>
    /// <returns>True if the span is blank; otherwise, false.</returns>
    private static bool IsBlank(ReadOnlySpan<byte> line)
    {
      foreach (byte b in line)
        if (b > (byte)' ') return false;
      return true;
    }


  }
}
