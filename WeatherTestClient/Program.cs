using System.Diagnostics;
using System.Net;
using System.Text;
using Microsoft.Extensions.Configuration;
using WeatherTestClient;

var switchMappings = new Dictionary<string, string>
{
  ["--count"] = "MeasurementCount",
  ["--key"] = "ApiKey",
  ["--url"] = "ServiceUrl",
  ["--seed"] = "Seed",
  ["--save"] = "SaveGeneratedTo",
  ["--results"] = "SaveResultsTo",
  ["--preview"] = "PreviewCount",
};

var config = new ConfigurationBuilder()
    .SetBasePath(AppContext.BaseDirectory)
    .AddJsonFile("appsettings.json", optional: true)
    .AddEnvironmentVariables(prefix: "WEATHERCLIENT_")
    .AddCommandLine(args, switchMappings)
    .Build();

string serviceUrl = config["ServiceUrl"] ?? "";
string apiKey = config["ApiKey"] ?? "";
long count = config.GetValue<long>("MeasurementCount");
int seed = config.GetValue("Seed", 42);
bool trustLocalDevCert = config.GetValue("TrustLocalDevCertificate", true);
string? saveTo = config["SaveGeneratedTo"];
string? resultsFile = config["SaveResultsTo"];
long previewCount = config.GetValue<long>("PreviewCount", 0);
bool pauseOnExit = config.GetValue("PauseOnExit", true);

// ---- validate settings --------------------------------------------------------------
if (!Uri.TryCreate(serviceUrl, UriKind.Absolute, out var uri))
{
  Console.Error.WriteLine($"ServiceUrl is missing or not a valid absolute URL: '{serviceUrl}'");
  return 1;
}
if (string.IsNullOrWhiteSpace(apiKey))
{
  Console.Error.WriteLine("ApiKey is not configured. Set it in appsettings.json.");
  return 1;
}
if (count < 1)
{
  Console.Error.WriteLine("MeasurementCount must be at least 1 (use --count).");
  return 1;
}

Console.OutputEncoding = Encoding.UTF8;  

// ---- Ctrl+C cancels the upload cleanly ----------------------------------------------
using var cts = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
  e.Cancel = true;
  cts.Cancel();
};

// ---- HTTP client --------------------------------------------------------------------
var handler = new SocketsHttpHandler();
if (trustLocalDevCert && uri.IsLoopback)
{
  // Only for localhost: accept the ASP.NET Core development certificate.
  handler.SslOptions.RemoteCertificateValidationCallback = (_, _, _, _) => true;
}

using var http = new HttpClient(handler)
{
  Timeout = Timeout.InfiniteTimeSpan   // a 1B-row request can legitimately run for many minutes
};

var content = new JsonlMeasurmentSetup(count, seed, saveTo);

// Optional preview: show the first N lines that WILL be sent. Same seed => same random sequence,
// so these are exactly the first N lines of the real request. Printed to stderr, nothing is sent.
if (previewCount > 0)
{
  long shown = Math.Min(previewCount, count);
  Console.Error.WriteLine($"--- Preview of the first {shown:N0} measurement(s) ---");
  var preview = new JsonlMeasurmentSetup(shown, seed, saveTo: null);
  await using (var errStream = Console.OpenStandardError())
  {
    await preview.CopyToAsync(errStream);
    await errStream.FlushAsync();
  }
  Console.Error.WriteLine("--- End of preview ---");
}
using var request = new HttpRequestMessage(HttpMethod.Post, uri) { Content = content };
request.Headers.Add("X-API-Key", apiKey);

Console.Error.WriteLine($"Sending {count:N0} measurements to {uri} (seed {seed})...");

// ---- progress report on stderr every 5 seconds ---------------------------------------
var stopwatch = Stopwatch.StartNew();
var progress = Task.Run(async () =>
{
  using var timer = new PeriodicTimer(TimeSpan.FromSeconds(5));
  try
  {
    while (await timer.WaitForNextTickAsync(cts.Token))
    {
      long rows = content.RowsWritten;
      Console.Error.WriteLine(
          $"  ... {rows:N0} rows sent ({rows * 100.0 / count:F1}%), " +
          $"{rows / Math.Max(stopwatch.Elapsed.TotalSeconds, 0.001):N0} rows/s");
    }
  }
  catch (OperationCanceledException)
  {
    // normal: the request finished
  }
});

int exitCode = 0;
try
{
  // ResponseHeadersRead: do not buffer the response, start handling it as soon as it arrives.
  using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cts.Token);

  if (!response.IsSuccessStatusCode)
  {
    Console.Error.WriteLine($"Request failed: {(int)response.StatusCode} {response.ReasonPhrase}");
    if (response.StatusCode == HttpStatusCode.Unauthorized)
    {
      Console.Error.WriteLine("The service rejected the API key. Check ApiKey in appsettings.json / --key.");
    }
    else if (response.StatusCode == HttpStatusCode.UnsupportedMediaType)
    {
      Console.Error.WriteLine("The service rejected the Content-Type (expects application/x-ndjson).");
    }

    string body = await response.Content.ReadAsStringAsync(cts.Token);
    if (!string.IsNullOrWhiteSpace(body))
    {
      Console.Error.WriteLine(body);
    }
    exitCode = 1;
  }
  else
  {
    // Print the returned JSONL results (stdout, so they can be redirected to a file).
    await using var responseStream = await response.Content.ReadAsStreamAsync(cts.Token);
    using var reader = new StreamReader(responseStream, Encoding.UTF8);
    using StreamWriter? resultsWriter = string.IsNullOrWhiteSpace(resultsFile)
        ? null
        : new StreamWriter(resultsFile, append: false, new UTF8Encoding(false));

    long resultLines = 0;
    string? line;
    while ((line = await reader.ReadLineAsync(cts.Token)) != null)
    {
      Console.WriteLine(line);
      resultsWriter?.WriteLine(line);
      resultLines++;
    }

    Console.Error.WriteLine($"Received {resultLines:N0} station result line(s).");
    if (resultsWriter is not null)
    {
      Console.Error.WriteLine($"Results also saved to {Path.GetFullPath(resultsFile!)}");
    }
  }
}
catch (OperationCanceledException)
{
  Console.Error.WriteLine("Cancelled.");
  exitCode = 2;
}
catch (HttpRequestException ex)
{
  Console.Error.WriteLine($"Could not complete the request: {ex.Message}");
  if (ex.InnerException is not null)
  {
    Console.Error.WriteLine($"  Reason: {ex.InnerException.Message}");
  }
  Console.Error.WriteLine("Is the service running, and does ServiceUrl match its port and route?");
  exitCode = 1;
}
finally
{
  stopwatch.Stop();
  cts.Cancel();       
  await progress;
}

// ---- summary (stderr, so stdout stays pure JSONL) --------------------------------------
double seconds = Math.Max(stopwatch.Elapsed.TotalSeconds, 0.001);
Console.Error.WriteLine(
    $"Sent {content.RowsWritten:N0} rows ({content.BytesWritten / 1_000_000.0:N1} MB) " +
    $"in {seconds:N1} s end-to-end = {content.RowsWritten / seconds:N0} rows/s");

// Keep the window open so the results can be read (skipped when output is redirected or PauseOnExit=false).
if (pauseOnExit && !Console.IsInputRedirected && !Console.IsOutputRedirected)
{
  Console.Error.WriteLine();
  Console.Error.WriteLine("Press any key to exit...");
  Console.ReadKey(intercept: true);
}

return exitCode;
