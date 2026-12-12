using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using ThixClip.Web.Business;
using ThixClip.Web.Data;
using ThixClip.Web.Hosting;

namespace ThixClip.Web.Presentation;

/// <summary>
/// What every page of ThixClip needs: the person (as the business layer knows them, from the host), the database context to hand to the business
/// layer (a page never queries it itself), the messages after a redirect (<c>TempData["Flash"]</c>, shown by the host's layout).
/// </summary>
public abstract class ClipPageModel : PageModel
{
    protected ClipDb Db
    {
        get
        {
            var db = HttpContext.RequestServices.GetRequiredService<ClipDb>();
            db.ActingUserId ??= Actor.UserId;
            return db;
        }
    }

    /// <summary>The person signed in in the browser (the host guards the pages: nobody else reaches them).</summary>
    protected ClipActor Actor => HttpContext.RequestServices.GetRequiredService<IClipHost>().Person(HttpContext)
                                 ?? throw new InvalidOperationException("No signed-in person.");

    protected void Flash(string message) => TempData["Flash"] = message;

    /// <summary>Back to where the person came from, only to an address of this host.</summary>
    protected IActionResult Back(string? returnUrl, string fallback)
        => !string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl) ? LocalRedirect(returnUrl) : LocalRedirect(fallback);

    /// <summary>Writes the error of an outcome at its field (or at the top of the form).</summary>
    protected void AddError(string? field, string? message) => ModelState.AddModelError(field ?? string.Empty, message ?? "Das hat nicht geklappt.");
}
