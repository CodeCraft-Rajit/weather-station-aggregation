using Microsoft.Extensions.Options;
using System.Security.Cryptography;
using System.Text;
using WeatherStation.Configuration;

namespace WeatherStation.Security
{
  /// <summary>
  /// Middleware that validates requests based on a provided API key in the request headers.
  /// </summary>
  public sealed class ApiKeyMiddleware
  {
    /// <summary>
    /// The next middleware in the request pipeline.
    /// </summary>
    private readonly RequestDelegate _next;

    /// <summary>
    /// The expected API key stored as a byte array for constant-time comparison.
    /// </summary>
    private readonly byte[] _expected;

    /// <summary>
    /// Initializes a new instance of the <see cref="ApiKeyMiddleware"/> class.
    /// </summary>
    /// <param name="next">The next middleware in the pipeline.</param>
    /// <param name="options">The API key configuration settings.</param>
    public ApiKeyMiddleware(RequestDelegate next, IOptions<ApiKeySetting> options)
    {
      _next = next;
      _expected = Encoding.UTF8.GetBytes(options.Value.Value);
    }

    /// <summary>
    /// Invokes the middleware to validate the API key in the request headers.
    /// </summary>
    /// <param name="context">The HTTP context of the request.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    public async Task InvokeAsync(HttpContext context)
    {
      if (!context.Request.Headers.TryGetValue("X-API-Key", out var provided) || !IsValid(provided.ToString()))
      {
        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        return;
      }
      await _next(context);
    }

    /// <summary>
    /// Validates the provided API key against the expected key using a fixed-time comparison to prevent timing attacks.
    /// </summary>
    /// <param name="key">The API key provided in the request.</param>
    /// <returns>True if the provided key matches the expected key; otherwise, false.</returns>
    private bool IsValid(string key)
    {
      var bytes = Encoding.UTF8.GetBytes(key);
      return bytes.Length == _expected.Length &&
             CryptographicOperations.FixedTimeEquals(bytes, _expected);
    }
  }
}
