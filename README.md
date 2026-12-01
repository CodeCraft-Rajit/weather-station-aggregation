# Weather Station Aggregation Service

This is an ASP.NET Core service that takes weather station measurements as a JSONL (JSON Lines) stream and sends back the minimum, mean and maximum temperature for each station. The repository also has a small console app that generates test data and sends it to the service.

## Build and run

### What you need

- The [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0). The runtime on its own isn't enough. You can check what you have with `dotnet --version`.
- A terminal. You don't need Visual Studio, everything below runs from the command line.
- If you want to use HTTPS on localhost, trust the development certificate once:

  ```
  dotnet dev-certs https --trust
  ```

### Layout

```
WeatherStation/            the aggregation service (ASP.NET Core Web API)
WeatherTestClient/         the console test client
```

Run all the commands below from the repository root, the folder that holds both project folders.

### Build

```
dotnet build -c Release
```

That builds both projects. To build just one, add its folder name, for example `dotnet build WeatherStation -c Release`.

### Run the service

```
dotnet run -c Release --project WeatherStation --launch-profile https
```

It prints the addresses it is listening on. By default they are:

- `https://localhost:7144`
- `http://localhost:5281`

The endpoint is `POST /WeatherAggregation` with the content type `application/x-ndjson`. The service won't start unless an API key is configured (see the next section). Press `Ctrl+C` to stop it.

Logs go to the console and to `logs/weatherstation-<timestamp>.log`. You get one new file each time the service starts, created in the folder you started it from.


#### Running a published build instead

```
dotnet publish WeatherStation -c Release -o publish
cd publish
dotnet WeatherStation.dll --urls "http://localhost:5281"
```

A published build doesn't read `launchSettings.json` and runs as Production, so you have to pass the address yourself with `--urls`. Plain `http` is the easiest choice for local testing.

### Run the test client

Open a second terminal, with the service already running, and run:

```
dotnet run -c Release --project WeatherTestClient -- --count 1000000
```

The client generates that many measurements as JSONL, streams them to the service with the API key, and prints the JSONL it gets back. The results go to stdout. Progress and the final summary (rows, MB, seconds, rows per second) go to stderr, so you can redirect the results to a file without them getting mixed in.

Anything you leave off the command line is read from `WeatherTestClient/appsettings.json`:

| Setting | Option | What it does | Default |
|---|---|---|---|
| `MeasurementCount` | `--count` | How many measurements to generate | `1000` |
| `Seed` | `--seed` | Random seed. The same seed gives the same data | `42` |
| `ServiceUrl` | `--url` | Full URL of the endpoint | `https://localhost:7144/WeatherAggregation` |
| `ApiKey` | `--key` | The API key to send | see below |
| `PreviewCount` | `--preview` | Print the first N generated lines before sending | `0` |
| `SaveGeneratedTo` | `--save` | Also write the generated input to this file | empty |
| `SaveResultsTo` | `--results` | Also write the returned results to this file | empty |
| `TrustLocalDevCertificate` | `--TrustLocalDevCertificate` | Accept the dev certificate when the URL is localhost | `true` |
| `PauseOnExit` | `--PauseOnExit` | Wait for a key press before the window closes | `true` |

Two examples:

```
# small run: show the first 5 lines, and save the input and the results
dotnet run -c Release --project WeatherTestClient -- --count 20 --preview 5 --save input.jsonl --results output.jsonl

# big run (leave out --save and --preview for counts this large)
dotnet run -c Release --project WeatherTestClient -- --count 1000000000
```

Every run is independent, so to try a different number of measurements just run the command again with a different `--count`. `--save` and `--results` overwrite their file each time.

---

## API key

The service is protected by one API key. Every request has to send it in the `X-API-Key` header. If the key is missing or wrong, the service answers `401 Unauthorized` before it reads any of the request body.

### Setting the key in the service

The key comes from the configuration setting `ApiKey:Value`, so it isn't hard-coded anywhere. `WeatherStation/appsettings.json` ships with a placeholder:

```json
"ApiKey": {
  "Value": "Put-api-key-here"
}
```

If the value is empty or missing, the service logs an error and refuses to start. To set your own key, edit that value in `WeatherStation/appsettings.json`.

### Setting the key in the test client

The client has to send the same key. It looks in two places, and the second one wins:

1. `ApiKey` in `WeatherTestClient/appsettings.json`
2. `--key` on the command line

```
dotnet run -c Release --project WeatherTestClient -- --count 1000 --key my-secret-key
```

### Why it works this way

- The spec asks for a single key set in the application configuration, so a plain API key fits. JWT or OAuth would mean a token issuer, signing keys and expiry, which nothing here needs. They would make sense if there were several clients, or if keys had to be revoked one by one.
- The check is done in middleware, ahead of the controller. A request with a bad key is turned away without the service touching a body that could be 10 GB or more.
- The key is compared with `CryptographicOperations.FixedTimeEquals`, so the response time doesn't give away how much of a guess was right.
- It goes in a header and not in the query string, because URLs tend to end up in logs.
- Outside local testing the key should only ever be sent over HTTPS.

---

## Example input and output

### Example 1: the one from the spec

Request body (`input.jsonl`):

```json
{"stationName":"Hamburg","temperature":12.0}
{"stationName":"Bulawayo","temperature":8.9}
{"stationName":"Hamburg","temperature":34.2}
```

Response (`200 OK`, `application/x-ndjson`), one line per station, sorted by name:

```json
{"stationName":"Bulawayo","min":8.9,"mean":8.9,"max":8.9}
{"stationName":"Hamburg","min":12.0,"mean":23.1,"max":34.2}
```

### Example 2: mixed case, Camel Case names and rounding

Request body:

```json
{"stationName":"st. john's","temperature":10.0}
{"stationName":"ST. JOHN'S","temperature":20.0}
{"stationName":"St. John's","temperature":30.0}
{"stationName":"NEW YORK","temperature":-5.5}
{"stationName":"new york","temperature":-5.6}
{"stationName":"rio de janeiro","temperature":99.9}
```

Response:

```json
{"stationName":"New York","min":-5.6,"mean":-5.6,"max":-5.5}
{"stationName":"Rio De Janeiro","min":99.9,"mean":99.9,"max":99.9}
{"stationName":"St. John's","min":10.0,"mean":20.0,"max":30.0}
```

The three spellings of `st. john's` count as one station. The mean for New York is exactly -5.55, which is a tie, so it gets rounded away from zero to -5.6.

---

## Assumptions

**Input**

- The body is JSON Lines: one JSON object per line, ending in `\n` or `\r\n`. The accepted content types are `application/x-ndjson` and `application/jsonl`. Anything else gets a `415`.
- The properties are `stationName` and `temperature`. Their names are matched without regard to case, and any extra properties are ignored.
- A bad line is skipped, and the request carries on. A line is bad if it isn't valid JSON, if the station name is empty or longer than 100 UTF-8 bytes, or if the temperature is outside -99.9 to 99.9 or has more than one digit after the decimal point Or if `temperature` is missing .I chose this because with 10 GB or more of input, I don't want one broken line to throw away all the work done so far. Skipped lines are counted, and each one is logged with its line number.
- A temperature written without a fraction, like `12`, is accepted and treated as `12.0`.
-A line has to be shorter than 4,096 bytes. If more than that arrives without a newline, the service stops and answers 400 Bad Request, so a broken file can’t make it buffer without limit.

**Station names**

- Names are compared ignoring case, using ordinal rules (character codes, not the machine's culture). That way the result doesn't depend on the server's locale.
- Camel Case here means: the first letter of every word is upper case and the rest are lower case. A word starts at the beginning of the name or after white space. Punctuation doesn't start a new word, so `st. john's` becomes `St. John's` and `stratford-upon-avon` becomes `Stratford-upon-avon`.
- The output is sorted by the Camel Case name using an ordinal comparison. Ordinal puts upper case before lower case, and compares characters by code. So `St. John's` comes before `Stockholm`, because after the `St` the next character is `.` (code 46), which is lower than `o` (code 111). It's the same order you'd get reading it alphabetically, and the spec doesn't say which rules to use, so this is my assumption.

**Calculation and output**

- The mean is rounded to one decimal place, half away from zero. 23.15 becomes 23.2 and -5.55 becomes -5.6.
- Numbers are always written with exactly one decimal digit and a `.` as the separator, whatever the server's culture is.
- Results are written after the whole body has been read, not as it arrives.

**Operation**

- Each request is aggregated on its own. Nothing is shared between requests, so concurrent requests can't affect each other.
- The request size limit is 200 GB. The worst legal input is 1,000,000,000 lines of messurements up to about 150 bytes each(including temperature and station name), which is about 150 GB, so 200 GB leaves some room.

---

## Design decisions

**Streaming.** The service never loads the request body as a whole, and I don't use `[FromBody]` model binding, because that would buffer everything first. The controller reads `Request.BodyReader`  a PipeReader which hands the bytes as they arrive. The code cuts them into lines at newline and process each line at a time,and an unfinished line at the end of a chunk is kept until rest arrives .
Memory use depends on how many different stations there are, not on how many measurements. A billion measurements for a few hundred stations still need only a few hundred small accumulators.

**What is kept per station.** Only the minimum, maximum, sum and count. The individual measurements are never stored, and the mean is worked out once at the end as sum divided by count.

**Integer tenths instead of decimal or double.** I started with `decimal` because it is simple and exact, measured it, and then moved to integer tenths. Every temperature has exactly one digit after the decimal point, so I store it as a whole number of tenths: `34.4` becomes `344`. The minimum and maximum are `int`s and the sum is a `long`. The biggest possible sum is 1,000,000,000 x 999, which is 999 billion, and a `long` goes up to about 9.2 x 10^18, so there is plenty of room. This is exact and faster than `decimal`. I didn't use `double`, because adding a billion values with binary fractions builds up rounding error. The mean is rounded with integer arithmetic only (quotient, remainder, half away from zero), so ties are decided exactly. The values only become one-decimal numbers again when the output is written.

**Case-insensitive dictionary.** The stations live in a `Dictionary` that uses `StringComparer.OrdinalIgnoreCase`, so `Hamburg`, `HAMBURG` and `hamburg` all land on the same entry. The Camel Case name is worked out once, when a station is first seen, and not for every row.

**Request size limit.** The limit is 200 GB and it only applies to this one action. See the assumptions above for how I got to that number.

**Cancellation token.** The input is a very long stream, so the action takes a `CancellationToken`. If the client disconnects, closes its window or times out, the service stops reading and doesn't carry on processing data for nobody.

**Controller and classes.** The controller only deals with HTTP. The aggregator, the Camel Case formatter, the temperature conversion helper, the API key middleware and the logging setup are separate classes. That keeps each one small and easy to test.

**API key middleware.** The key check runs before routing and before anything reads the body, so a request with a wrong key is rejected straight away.

**Error handling.** The action catches client cancellation (logged as a warning), request errors from Kestrel such as a body that is too large, and any other exception (logged as an error, and a `500` if the response hasn't started yet). A `finally` block always writes one summary line to the log with the outcome, the row count, the bad line count and the time taken.

**Logging.** I use Serilog, writing to the console and to one file per start. Valid rows are never logged. The service logs one summary per request, plus the invalid lines.

**The test client streams too.** It generates the measurements while it sends them, through a custom `HttpContent` that writes into a fixed 256 KB buffer. A billion-row test therefore doesn't need a 45 GB file on disk, and the client uses almost no memory. The seed is fixed, so a run can be repeated exactly, and the client writes the digits of each temperature itself, so the output doesn't depend on the machine's culture. The station names come from a hard-coded list of 125 names. The number of measurements is configurable, either in the config file or on the command line.

---

## Performance

### What I measured

I ran the service and the test client on the same machine: [CPU model], 8 physical cores (16 logical processors), 32 GB RAM, Windows 11, .NET 8, a Release build started from the command line.

I did a runs of 1,000,000,000 measurements, which is about 46 GB of JSONL on different reader types and buffer size.

Reader Type | Run | Buffer size | Time | Rows per second |
|---||---|---|---|---|
StreamReader| First | 64 KB | 1,218 s (about 20 minutes) | about 821,000 |
StreamReader| Second | 256 KB, in the service and in the client | 1,032 s (about 17 minutes) | about 969,000 |
PipeReader | Third | deserialising from bytes| 5,47108 s (about 9.1 minutes) | about 1,625,309 |


I started with StreamReader first to read the incoming data line by line and then storing them in a string object , but then i moved to using PipeReader as its good for  Low-Level Tokens because StreamReader.ReadLineAsync() decodes incoming UTF-8 bytes into a string (UTF-16) on the heap for every single line ,whereas PipeReader keeps data as raw UTF-8 bytes, allowing JsonSerializer to parse directly from the buffer without creating intermediate string objects.


All the runs processed every row, with no invalid lines and 125 result lines. In the first run the service reported 1,218.3 s and the client 1,218.9 s, so the two agree and the service is the bottleneck. The second run was about 15% faster. I only ran each setting once, so I can't say how much of that comes from the bigger buffer and how much is ordinary variation between runs.
The third run was done using Pipereader and the perfomance was really good . Its 35% - 45% faster then previous runs.

I watched Task Manager for all the above runs:

- **Service CPU:** 7-8% of the total. On 16 logical processors, one fully busy processor is 6.25%, so the service was using about one core. The request is handled by a single thread.
- **Service memory:** a working set of about 270 MB [still to check that it stayed flat during the run]. It didn't grow with the 46 GB of input.
- **Test client:** 1-3% CPU and about 56 MB, so it spent most of its time waiting for the service.


### What I did about performance

- Streamed the input, so memory depends on the number of stations and not on the input size.
- Kept only min, max, sum and count per station.
- Used integer arithmetic for everything.
- Used PipeReader to parse the incoming data from buffer without creating intermediate string objects to hold them.
- Read each incoming line into a `struct` and not a `class`, so there's no separate heap object for every line. Over a billion lines that is a billion fewer short-lived allocations. The station name inside it is still a string on the heap, so this takes away one allocation per row, not all of them.
- Did the name lookup once per row, and the Camel Case conversion only for new stations.
- Lifted the request size limit only on this one action.
- Logged nothing for valid rows.
- Relied on back-pressure: the client awaits every write, so it can never run ahead of the service and no unsent data builds up on either side.

### What I would do next (not implemented)

These are in the order I'd try them. The gains are my own estimates, and I haven't measured any of them.


1. **Parse in parallel.** A request is currently processed sequentially: the lines are parsed one after another, so only one thread is working on a request at any moment and only about one of the 16 logical processors is busy.So only about one of the 16 logical processors was busy. The input batches of whole lines can be handed to several worker threads, each with its own dictionary, and the dictionaries merged at the end. The merge is cheap because there are only a few hundred stations.
2.1. **Parse with `Utf8JsonReader` instead of `JsonSerializer`.** The body is already read as bytes with `PipeReader`, but `JsonSerializer.Deserialize` still allocates a name string for every row. Reading the tokens directly with `Utf8JsonReader` would put the temperature in an `int` and the name in a small stack buffer, so a string would only be created when a station is seen for the first time. On .NET 9, `Dictionary.GetAlternateLookup<ReadOnlySpan<char>>` makes the name lookup allocation-free too.
3. **Smaller things.** A source-generated JSON context, and GC settings such as turning off concurrent GC.
4. **Limits for production.** A finite request size limit, request timeouts and a minimum data rate, and a cap on how many aggregation requests run at once, since each one keeps a core busy for minutes.
