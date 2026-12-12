using MatUi.Razor;
using ThixClip.Web.Business;
using ThixClip.Web.Data;
using ThixClip.Web.Hosting;

namespace ThixClip.Web.Presentation;

/// <summary>
/// What every page of ThixClip needs beside MatUi's page base (<see cref="UiPageModel"/>: Flash, Back, AddError): the person (as the business layer
/// knows them, from the host) and the database context to hand to the business layer (a page never queries it itself).
/// </summary>
public abstract class ClipPageModel : UiPageModel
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
}
