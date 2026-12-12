using System.Globalization;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text.Encodings.Web;
using MatCloud.Contract;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ThixClip.Web.Api;
using ThixClip.Web.Business;
using ThixClip.Web.Hosting;

namespace ThixClip.Web.Tests;

/// <summary>
/// The smallest host of ThixClip.Web, in memory: what a host has to give (a guard for the device routes, a sign-in for the browser, an
/// <see cref="IClipHost"/>) played by the test. A device is <c>Authorization: Bearer device:&lt;account&gt;:&lt;name&gt;:&lt;app&gt;</c>, a person
/// in the browser the header <c>X-Test-Person: &lt;account&gt;</c>. The pages render in <c>Pages/Shared/_TestLayout</c>.
/// </summary>
public sealed class TestHost : IAsyncDisposable
{
    public const string PersonHeader = "X-Test-Person";
    private const string DeviceItem = "test.device";

    private readonly WebApplication _app;

    private TestHost(WebApplication app) => _app = app;

    public static async Task<TestHost> StartAsync(string connection)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Testing" });
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        builder.Services.AddClipWeb<FakeHost>(_ => connection);
        builder.Services.AddRazorPages()
            .AddApplicationPart(typeof(ClipWeb).Assembly)
            .AddApplicationPart(typeof(MatUi.Razor.UiHtml).Assembly)
            .AddApplicationPart(typeof(TestHost).Assembly);
        builder.Services.AddAuthentication(TestSignIn.Scheme).AddScheme<AuthenticationSchemeOptions, TestSignIn>(TestSignIn.Scheme, null);
        builder.Services.AddAuthorization();

        var app = builder.Build();
        app.UseRouting();
        app.UseAuthentication();
        app.UseAuthorization();
        app.UseAntiforgery();
        var devices = app.MapGroup(string.Empty).AddEndpointFilter(DeviceGuardAsync);
        ClipWeb.MapClipEndpoints(devices, app);
        app.MapRazorPages();
        await app.StartAsync();
        return new TestHost(app);
    }

    /// <summary>A client of a device of <paramref name="app"/> for an account.</summary>
    public HttpClient Device(TestUser user, string name, string app = CloudApps.Clip)
    {
        var client = _app.GetTestClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", $"device:{user.Id}:{name}:{app}");
        return client;
    }

    /// <summary>A browser signed in as the account (null: nobody signed in).</summary>
    public HttpClient Browser(TestUser? user)
    {
        var client = _app.GetTestClient();
        if (user is not null)
        {
            client.DefaultRequestHeaders.Add(PersonHeader, user.Id.ToString(CultureInfo.InvariantCulture));
        }

        return client;
    }

    public async ValueTask DisposeAsync() => await _app.DisposeAsync();

    /// <summary>What a host's guard of the device routes does: a device token, else 401; a device of another app, 403 (both as the contract's error JSON).</summary>
    private static async ValueTask<object?> DeviceGuardAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var http = context.HttpContext;
        var header = http.Request.Headers.Authorization.ToString();
        var parts = header.StartsWith("Bearer device:", StringComparison.Ordinal) ? header["Bearer device:".Length..].Split(':') : [];
        if (parts.Length != 3 || !long.TryParse(parts[0], CultureInfo.InvariantCulture, out var userId))
        {
            return ClipApi.Error(StatusCodes.Status401Unauthorized, "Dieses Gerät ist nicht (mehr) angemeldet.");
        }

        if (parts[2] != CloudApps.Clip)
        {
            return ClipApi.Error(StatusCodes.Status403Forbidden, "Diese Daten gehören zu ThixClip.");
        }

        http.Items[DeviceItem] = new ClipActor(userId, 1, parts[1], parts[2]);
        return await next(context);
    }

    private sealed class FakeHost : IClipHost
    {
        public string Layout => "_TestLayout";

        public ClipActor? Person(HttpContext http)
            => http.User.FindFirst(ClaimTypes.NameIdentifier)?.Value is { } id ? new ClipActor(long.Parse(id, CultureInfo.InvariantCulture)) : null;

        public ClipActor Device(HttpContext http) => (ClipActor)http.Items[DeviceItem]!;
    }

    /// <summary>The sign-in of the browser: the header names the account; without it nobody is signed in (401 on <c>/live/clip</c>).</summary>
    private sealed class TestSignIn(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        public new const string Scheme = "Test";

        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var id = Request.Headers[PersonHeader].ToString();
            if (id.Length == 0)
            {
                return Task.FromResult(AuthenticateResult.NoResult());
            }

            var identity = new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, id)], Scheme);
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme)));
        }
    }
}
