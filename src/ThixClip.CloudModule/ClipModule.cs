using MatCloud.Modules;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using ThixClip.Web.Business;
using ThixClip.Web.Data;
using ThixClip.Web.Hosting;

namespace ThixClip.CloudModule;

/// <summary>
/// ThixClip in MatCloud: the clipboard history of an account, the same on every PC and Mac with ThixClip and in the browser. Everything it does is
/// ThixClip.Web's (its tables in the schema "clip", the device API <c>/api/v1/clip</c>, <c>/live/clip</c>, the pages <c>/Clip</c>); this class only
/// hands MatCloud's answers to it and its answers to MatCloud.
/// </summary>
public sealed class ClipModule : ICloudModule
{
    public string AppId => ClipWeb.AppId;

    public string Home => ClipWeb.Home;

    public string Icon => ClipWeb.Icon;

    public string MenuTitle => ClipWeb.MenuTitle;

    public string MenuPartial => ClipWeb.MenuPartial;

    public long? MaxRequestBodyBytes => ClipWeb.MaxRequestBodyBytes;

    /// <summary>MatUi's Razor styles and ThixClip's own, in the head of every page under <see cref="Home"/> (since MatCloud.Modules 1.2).</summary>
    public IReadOnlyList<string> Stylesheets => ClipWeb.Stylesheets;

    /// <summary>ThixClip's own scripts on its pages (the picture into the clipboard).</summary>
    public IReadOnlyList<string> Scripts => ClipWeb.Scripts;

    /// <summary>ThixClip's own context; MatCloud runs its migrations (history in <c>clip."__EFMigrationsHistory"</c>) after its own.</summary>
    public IReadOnlyList<Type> DbContexts => [typeof(ClipDb)];

    public void AddServices(IServiceCollection services)
        => services.AddClipWeb<ClipCloudHost>(provider => provider.GetRequiredService<IModuleDatabase>().ConnectionString);

    public void MapEndpoints(IEndpointRouteBuilder routes)
    {
        var devices = routes.ServiceProvider.GetRequiredService<IDeviceRoutes>();
        ClipWeb.MapClipEndpoints(devices.ForApp(routes, AppId), routes);
    }

    public Task<int> MaintainAsync(IServiceProvider services, CancellationToken ct)
        => ClipData.MaintainAsync(services.GetRequiredService<ClipDb>(), ct);

    public Task DeleteDataAsync(IServiceProvider services, long userId, CancellationToken ct)
        => ClipData.DeleteAsync(services.GetRequiredService<ClipDb>(), userId, ct);

    public async Task<AppUsage> UsageAsync(IServiceProvider services, long userId, CancellationToken ct)
        => ToUsage(await ClipData.UsageAsync(services.GetRequiredService<ClipDb>(), userId, ct));

    public async Task<AppUsage> TotalUsageAsync(IServiceProvider services, CancellationToken ct)
        => ToUsage(await ClipData.TotalUsageAsync(services.GetRequiredService<ClipDb>(), ct));

    internal static AppUsage ToUsage(ClipUsage usage) => new(usage.Items, usage.Bytes, usage.LastChange);
}

/// <summary>
/// ThixClip.Web's seam answered from MatCloud: the account of the browser and the device of a device route become a <see cref="ClipActor"/> at the
/// edge (MatCloud's <see cref="Actor"/> never reaches ThixClip's business layer); the layout is MatCloud's.
/// </summary>
internal sealed class ClipCloudHost(ICloudAccounts accounts, IDeviceRoutes devices, IModuleShell shell) : IClipHost
{
    public string Layout => shell.Layout;

    /// <summary>The person signed in in the browser; a device (a bearer token on a page route) is no person.</summary>
    public ClipActor? Person(HttpContext http) => accounts.Current is { DeviceId: null } person ? ToClip(person) : null;

    public ClipActor Device(HttpContext http) => ToClip(devices.ActorOf(http));

    internal static ClipActor ToClip(Actor actor) => new(actor.UserId, actor.DeviceId, actor.DeviceName, actor.App);
}
