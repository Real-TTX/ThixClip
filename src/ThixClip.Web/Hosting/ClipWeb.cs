using MatCloud.Contract;
using MatCloud.Contract.Clip;
using Microsoft.EntityFrameworkCore;
using ThixClip.Web.Api;
using ThixClip.Web.Business;
using ThixClip.Web.Data;

namespace ThixClip.Web.Hosting;

/// <summary>
/// The seam between ThixClip's web side and whoever hosts it, implemented once by each host (MatCloud: ThixClip.CloudModule). The library asks only
/// this: who acts, and the layout to put around its pages. Everything else (the sign-in, the device tokens, the switch of the app, the shell) is the host's.
/// </summary>
public interface IClipHost
{
    /// <summary>
    /// The layout of the pages (a view name the host's view engine finds). It reads the <c>ViewData</c> keys Title, PageSub, Crumbs
    /// (<c>IReadOnlyList&lt;(string Text, string? Url)&gt;</c>) and Width ("narrow"), shows <c>TempData["Flash"]</c>, and renders the sections
    /// TopActions and Scripts; it draws MatUi's icon sprite (<c>#mat-i-…</c>) and loads matui.js.
    /// </summary>
    string Layout { get; }

    /// <summary>The person signed in in the browser of this request (the pages, <c>/live/clip</c>); null when nobody is.</summary>
    ClipActor? Person(HttpContext http);

    /// <summary>The device of a request on a device route (the host's guard checked its token, its app and that the app is on).</summary>
    ClipActor Device(HttpContext http);
}

/// <summary>What a host needs to carry ThixClip's web side: its facts, its services, its routes. Its pages come with the assembly (Razor class library).</summary>
public static class ClipWeb
{
    /// <summary>The app of the contract.</summary>
    public const string AppId = CloudApps.Clip;

    /// <summary>The address of the pages in the browser.</summary>
    public const string Home = "/Clip";

    /// <summary>An icon of the toolkit's sprite for the menu and the tile.</summary>
    public const string Icon = "clipboard";

    /// <summary>The title of the menu.</summary>
    public const string MenuTitle = "Zwischenablage";

    /// <summary>The partial (in <c>Pages/Shared</c>) that draws the entries of the menu; its model is whether it is the menu shown.</summary>
    public const string MenuPartial = "_ClipMenu";

    /// <summary>
    /// The stylesheets the host links in the head of every page under <see cref="Home"/>, after its own (MatUi): the few styles of MatUi's Razor
    /// helpers (MatUi.Razor, from the package MatUi) and ThixClip's own.
    /// </summary>
    public static readonly IReadOnlyList<string> Stylesheets = ["/_content/MatUi/css/matui-razor.css", "/_content/ThixClip.Web/css/clip.css"];

    /// <summary>The scripts the host adds (deferred, in order) to every page under <see cref="Home"/>: copying a picture into the clipboard.</summary>
    public static readonly IReadOnlyList<string> Scripts = ["/_content/ThixClip.Web/js/clip-image.js"];

    /// <summary>The largest body of a request: a picture up to the limit of the contract, plus room for a form around it.</summary>
    public const long MaxRequestBodyBytes = ClipContract.MaxImageBytes + 2 * 1024 * 1024;

    /// <summary>The services: <see cref="ClipDb"/> on the host's PostgreSQL (<paramref name="connection"/> names it), and the host's <see cref="IClipHost"/>.</summary>
    public static IServiceCollection AddClipWeb<THost>(this IServiceCollection services, Func<IServiceProvider, string> connection)
        where THost : class, IClipHost
    {
        services.AddDbContext<ClipDb>((provider, options) => ClipDatabase.Use(options, connection(provider)));
        services.AddScoped<IClipHost, THost>();
        return services;
    }

    /// <summary>
    /// The routes: the device API on <paramref name="devices"/> (a group the host guards: a valid device token of ThixClip, the app on, the
    /// protocol header) and what the pages fetch on <paramref name="routes"/> (<c>/live/clip</c>, behind the host's sign-in of the browser).
    /// </summary>
    public static void MapClipEndpoints(IEndpointRouteBuilder devices, IEndpointRouteBuilder routes) => ClipEndpoints.Map(devices, routes);

    /// <summary>Brings ThixClip's tables to the newest migration (its own history in the schema "clip").</summary>
    public static Task MigrateAsync(ClipDb db, CancellationToken ct = default) => db.Database.MigrateAsync(ct);
}
