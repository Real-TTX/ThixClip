using MatCloud.Modules;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using ThixClip.Web.Business;
using ThixClip.Web.Data;
using ThixClip.Web.Hosting;

namespace ThixClip.CloudModule.Tests;

/// <summary>The adapter: MatCloud's answers become ThixClip.Web's and back, nothing more (MatDesign docs/PRODUCT-MODULES.md, section 1a, layer 4).</summary>
public sealed class AdapterTests
{
    private static readonly ClipModule Module = new();

    [Fact]
    public void TheModuleIsThixClipsWebSideWithItsFacts()
    {
        Assert.Equal(("clip", "/Clip", "clipboard", "Zwischenablage", "_ClipMenu"), (Module.AppId, Module.Home, Module.Icon, Module.MenuTitle, Module.MenuPartial));
        Assert.Equal(MatCloud.Contract.Clip.ClipContract.MaxImageBytes + 2 * 1024 * 1024, Module.MaxRequestBodyBytes);
        Assert.Equal([typeof(ClipDb)], Module.DbContexts);
        Assert.Equal(["/_content/MatUi/css/matui-razor.css", "/_content/ThixClip.Web/css/clip.css"], Module.Stylesheets);
        Assert.Equal(["/_content/ThixClip.Web/js/clip-image.js"], Module.Scripts);
        ICloudModule contract = Module;
        Assert.False(contract.UsesGeneralSync);
        Assert.Empty(contract.SyncCollections);
        Assert.Empty(contract.GuestApps);
        Assert.Empty(contract.ReadingGuestApps);
    }

    [Fact]
    public void ItReferencesNothingOfMatCloudButTheSdkOfThisMajor()
    {
        // MatCloud's CloudModules.Install refuses a module from outside its repository that references any other assembly of MatCloud
        var references = typeof(ClipModule).Assembly.GetReferencedAssemblies();
        var matCloud = references.Where(r => r.Name == "MatCloud" || r.Name!.StartsWith("MatCloud.", StringComparison.Ordinal)).ToList();
        var sdk = Assert.Single(matCloud);
        Assert.Equal((ModuleSdk.AssemblyName, ModuleSdk.Major), (sdk.Name, sdk.Version!.Major));
        Assert.Contains(references, r => r.Name == "ThixClip.Web");
    }

    [Fact]
    public void MatCloudsActorBecomesAClipActorAtTheEdge()
    {
        var browser = new Actor(7, IsAdmin: true);
        var device = new Actor(7, false, 3, "ANNA-PC", "clip");
        var other = new Actor(7, false, 4, "ANNA-PC", "note");
        var accounts = new FakeAccounts();
        var host = new ClipCloudHost(accounts, new FakeDeviceRoutes(device), new FakeShell());
        var http = new DefaultHttpContext();

        accounts.Current = browser;
        Assert.Equal(new ClipActor(7), host.Person(http));
        accounts.Current = device;
        Assert.Null(host.Person(http));
        accounts.Current = null;
        Assert.Null(host.Person(http));

        var clipDevice = host.Device(http);
        Assert.Equal(new ClipActor(7, 3, "ANNA-PC", "clip"), clipDevice);
        Assert.True(clipDevice.MayUseClips);
        Assert.False(ClipCloudHost.ToClip(other).MayUseClips);
        Assert.Equal("_Layout", host.Layout);
    }

    [Fact]
    public void ItsServicesRunOnTheHostsDatabaseInTheSchemaClip()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IModuleDatabase>(new FakeDatabase("Host=db;Database=matcloud"));
        services.AddScoped<ICloudAccounts, FakeAccounts>();
        services.AddSingleton<IDeviceRoutes>(new FakeDeviceRoutes(new Actor(1, false)));
        services.AddSingleton<IModuleShell, FakeShell>();
        Module.AddServices(services);

        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        Assert.IsType<ClipCloudHost>(scope.ServiceProvider.GetRequiredService<IClipHost>());
        var db = scope.ServiceProvider.GetRequiredService<ClipDb>();
        Assert.Equal("Host=db;Database=matcloud", db.Database.GetConnectionString());

        // what MatCloud's ModuleHost.SchemaProblem demands: the tables and the history in a schema of its own
        var relational = db.GetService<IDbContextOptions>().Extensions.OfType<RelationalOptionsExtension>().Single();
        Assert.Equal(("clip", "clip"), (db.Model.GetDefaultSchema(), relational.MigrationsHistoryTableSchema));
    }

    [Fact]
    public void TheUsageIsHandedOverAsItIs()
    {
        var when = new DateTime(2026, 12, 12, 10, 0, 0, DateTimeKind.Utc);
        Assert.Equal(new AppUsage(3, 1234, when), ClipModule.ToUsage(new ClipUsage(3, 1234, when)));
        Assert.Equal(new AppUsage(0, 0, null), ClipModule.ToUsage(new ClipUsage(0, 0, null)));
    }

    private sealed class FakeAccounts : ICloudAccounts
    {
        public Actor? Current { get; set; }

        public Task<CloudAccount?> FindAsync(long id, CancellationToken ct = default) => Task.FromResult<CloudAccount?>(null);

        public Task<IReadOnlyDictionary<long, CloudAccount>> FindManyAsync(IEnumerable<long> ids, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyDictionary<long, CloudAccount>>(new Dictionary<long, CloudAccount>());

        public Task<CloudAccount?> FindBySignInNameAsync(string signInName, CancellationToken ct = default) => Task.FromResult<CloudAccount?>(null);

        public Task<CloudAccount?> FindToShareWithAsync(string typed, CancellationToken ct = default) => Task.FromResult<CloudAccount?>(null);
    }

    private sealed class FakeDeviceRoutes(Actor device) : IDeviceRoutes
    {
        public RouteGroupBuilder ForApp(IEndpointRouteBuilder routes, string appId, bool guests = false) => routes.MapGroup(string.Empty);

        public Actor ActorOf(HttpContext http) => device;
    }

    private sealed class FakeShell : IModuleShell
    {
        public string Layout => "_Layout";

        public string Language => "de";

        public TimeZoneInfo TimeZone => TimeZoneInfo.Utc;

        public Task<string?> PublicUrlAsync(HttpContext? http, CancellationToken ct = default) => Task.FromResult<string?>("https://cloud.example");
    }

    private sealed record FakeDatabase(string ConnectionString) : IModuleDatabase;
}
