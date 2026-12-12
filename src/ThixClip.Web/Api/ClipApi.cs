using MatCloud.Contract;
using ThixClip.Web.Business;

namespace ThixClip.Web.Api;

/// <summary>
/// How the device API of ThixClip answers, exactly as the contract says (<see cref="CloudContract.Json"/>: camelCase, enums as text): a value, or an
/// <see cref="ApiError"/> with a German message and its field.
/// </summary>
public static class ClipApi
{
    public static IResult Error(int status, string message, string? field = null) => Results.Json(new ApiError(message, field), CloudContract.Json, statusCode: status);

    public static IResult Json<T>(T value) => Results.Json(value, CloudContract.Json);

    /// <summary>The answer of an outcome: the value, 404, or 400 with the message at its field.</summary>
    public static IResult Answer<T>(Outcome<T> outcome)
    {
        if (outcome.NotFound)
        {
            return Error(StatusCodes.Status404NotFound, "Nicht gefunden.");
        }

        return outcome.Ok ? Json(outcome.Value) : Error(StatusCodes.Status400BadRequest, outcome.Error!, outcome.Field);
    }

    /// <summary>The wait of a long poll: the asked one, between 1 and <see cref="CloudContract.MaxWaitSeconds"/> seconds (25 without one).</summary>
    public static TimeSpan WaitTime(int? timeout) => TimeSpan.FromSeconds(Math.Clamp(timeout ?? 25, 1, CloudContract.MaxWaitSeconds));

    /// <summary>A long poll: <c>{ latest }</c>, or nothing when the device went away.</summary>
    public static async Task<IResult> WaitAsync(HttpContext http, Func<Task<long>> wait)
    {
        http.Response.Headers.CacheControl = "no-store";
        try
        {
            return Json(new WaitResult(await wait()));
        }
        catch (OperationCanceledException) when (http.RequestAborted.IsCancellationRequested)
        {
            return Results.Empty;
        }
    }

    /// <summary>
    /// The JSON body of a request read with the contract's settings (<see cref="CloudContract.Json"/>), whatever JSON settings the host has: the value,
    /// or null for an empty body; 415 for a body that is not JSON and 400 for JSON that does not read (as ASP.NET Core answers a bound body).
    /// </summary>
    public static async Task<(T? Value, IResult? Problem)> BodyAsync<T>(HttpRequest request, CancellationToken ct)
    {
        if (request.ContentLength == 0)
        {
            return (default, null);
        }

        if (!request.HasJsonContentType())
        {
            return (default, Results.StatusCode(StatusCodes.Status415UnsupportedMediaType));
        }

        try
        {
            return (await request.ReadFromJsonAsync<T>(CloudContract.Json, ct), null);
        }
        catch (System.Text.Json.JsonException)
        {
            return (default, Results.BadRequest());
        }
    }

    /// <summary>The body of a request, at most <paramref name="limit"/> bytes; null when it is longer.</summary>
    public static async Task<byte[]?> ReadBodyAsync(HttpRequest request, long limit, CancellationToken ct)
    {
        if (request.ContentLength > limit)
        {
            return null;
        }

        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = await request.Body.ReadAsync(chunk, ct)) > 0)
        {
            if (buffer.Length + read > limit)
            {
                return null;
            }

            buffer.Write(chunk, 0, read);
        }

        return buffer.ToArray();
    }
}
