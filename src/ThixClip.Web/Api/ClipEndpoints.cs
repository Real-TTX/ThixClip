using MatCloud.Contract;
using MatCloud.Contract.Clip;
using ThixClip.Web.Business;
using ThixClip.Web.Data;
using ThixClip.Web.Hosting;
using static ThixClip.Web.Api.ClipApi;

namespace ThixClip.Web.Api;

/// <summary>
/// The routes of ThixClip: the API of the ThixClip devices (<see cref="ClipContract"/>, on the group the host guards: only a device of ThixClip while
/// the app is on) and what the pages fetch with the cookie of the browser (<c>/live/clip</c>: the long poll of the live list and the pictures; 401
/// without a session, never the sign-in page).
/// </summary>
public static class ClipEndpoints
{
    public static void Map(IEndpointRouteBuilder devices, IEndpointRouteBuilder routes)
    {
        var device = devices.MapGroup(string.Empty).AddEndpointFilter(RefusedAsync);
        device.MapGet(ClipContract.Settings, async (HttpContext http, ClipDb db) => Json(await ClipSettingsService.GetAsync(db, DeviceOf(http, db), http.RequestAborted)));
        device.MapPut(ClipContract.Settings, async (HttpContext http, ClipDb db) =>
        {
            var (update, unreadable) = await BodyAsync<ClipSettings>(http.Request, http.RequestAborted);
            if (unreadable is not null)
            {
                return unreadable;
            }

            return update is null
                ? Error(StatusCodes.Status400BadRequest, "Die Anfrage enthält keine Einstellungen.")
                : Answer(await ClipSettingsService.SetRetentionAsync(db, DeviceOf(http, db), update.RetentionDays, http.RequestAborted));
        });
        device.MapGet(ClipContract.Changes, async (HttpContext http, ClipDb db, long? since, int? limit) =>
            Json(await ClipSyncService.ChangesAsync(db, DeviceOf(http, db), since ?? 0, limit ?? ClipSyncService.DefaultLimit, http.RequestAborted)));
        device.MapGet(ClipContract.Wait, (HttpContext http, ClipDb db, long? since, int? timeout) =>
            WaitAsync(http, () => ClipService.WaitAsync(db, DeviceOf(http, db), since ?? 0, WaitTime(timeout), http.RequestAborted)));
        device.MapPost(ClipContract.Push, async (HttpContext http, ClipDb db) =>
        {
            var (request, unreadable) = await BodyAsync<ClipPushRequest>(http.Request, http.RequestAborted);
            if (unreadable is not null)
            {
                return unreadable;
            }

            if (ClipSyncService.Validate(request) is { } problem)
            {
                return Error(StatusCodes.Status400BadRequest, problem.Message, problem.Field);
            }

            return Json(await ClipSyncService.PushAsync(db, DeviceOf(http, db), request!, http.RequestAborted));
        });
        device.MapPut("/api/v1/clip/{syncId:guid}/image", UploadImageAsync);
        device.MapGet("/api/v1/clip/{syncId:guid}/image", async (HttpContext http, ClipDb db, Guid syncId) =>
            Png(await ClipSyncService.ImageAsync(db, DeviceOf(http, db), syncId, false, http.RequestAborted)));
        device.MapGet("/api/v1/clip/{syncId:guid}/thumbnail", async (HttpContext http, ClipDb db, Guid syncId) =>
            Png(await ClipSyncService.ImageAsync(db, DeviceOf(http, db), syncId, true, http.RequestAborted)));

        var live = routes.MapGroup("/live/clip").RequireAuthorization();

        // The list in the browser waits here for the next change of the account (another PC, a phone, the retention) and reloads itself.
        live.MapGet("/revision", async (HttpContext http, ClipDb db, long? since, int? timeout) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            if (PersonOf(http) is not { } me)
            {
                return Results.Unauthorized();
            }

            try
            {
                var latest = await ClipService.WaitAsync(db, me, since ?? 0, WaitTime(timeout), http.RequestAborted);
                return Results.Json(new { latest });
            }
            catch (OperationCanceledException) when (http.RequestAborted.IsCancellationRequested)
            {
                return Results.Empty;
            }
        });

        live.MapGet("/{id:long}/image", async (HttpContext http, ClipDb db, long id, bool? download) =>
        {
            if (PersonOf(http) is not { } me)
            {
                return Results.Unauthorized();
            }

            var bytes = await ClipService.ImageAsync(db, me, id, thumbnail: false);
            if (bytes is null)
            {
                return Results.NotFound();
            }

            http.Response.Headers.CacheControl = "private, max-age=3600";
            return download == true
                ? Results.File(bytes, "image/png", $"ThixClip-{id}.png")
                : Results.File(bytes, "image/png");
        });

        live.MapGet("/{id:long}/thumbnail", async (HttpContext http, ClipDb db, long id) =>
        {
            if (PersonOf(http) is not { } me)
            {
                return Results.Unauthorized();
            }

            var bytes = await ClipService.ImageAsync(db, me, id, thumbnail: true);
            if (bytes is null)
            {
                return Results.NotFound();
            }

            // A picture of a clip never changes (a new picture is a new clip): the browser and the service worker may keep it.
            http.Response.Headers.CacheControl = "private, max-age=86400";
            return Results.File(bytes, "image/png");
        });
    }

    private static async Task<IResult> UploadImageAsync(HttpContext http, ClipDb db, Guid syncId)
    {
        var bytes = await ReadBodyAsync(http.Request, ClipContract.MaxImageBytes, http.RequestAborted);
        if (bytes is null)
        {
            return Error(StatusCodes.Status413PayloadTooLarge, $"Das Bild ist größer als {ClipContract.MaxImageBytes / 1024 / 1024} MB.", "image");
        }

        var outcome = await ClipSyncService.UploadImageAsync(db, DeviceOf(http, db), syncId, bytes, http.RequestAborted);
        if (outcome.NotFound)
        {
            return Error(StatusCodes.Status404NotFound, "Diesen Eintrag gibt es nicht (mehr).");
        }

        return outcome.Ok ? Json(new { revision = outcome.Value }) : Error(StatusCodes.Status400BadRequest, outcome.Error!, outcome.Field);
    }

    private static IResult Png(byte[]? bytes)
        => bytes is null
            ? Error(StatusCodes.Status404NotFound, "Dieses Bild gibt es nicht (mehr) oder es wurde noch nicht hochgeladen.")
            : Results.File(bytes, "image/png");

    /// <summary>The device of the request (from the host); the changes of the context are stamped with its account.</summary>
    private static ClipActor DeviceOf(HttpContext http, ClipDb db)
    {
        var device = http.RequestServices.GetRequiredService<IClipHost>().Device(http);
        db.ActingUserId ??= device.UserId;
        return device;
    }

    private static ClipActor? PersonOf(HttpContext http) => http.RequestServices.GetRequiredService<IClipHost>().Person(http);

    /// <summary>What the business layer refuses (a device of another app) is 403 with its message, as every refusal of the API.</summary>
    private static async ValueTask<object?> RefusedAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        try
        {
            return await next(context);
        }
        catch (NotAllowedException exception)
        {
            return Error(StatusCodes.Status403Forbidden, exception.Message);
        }
    }
}
