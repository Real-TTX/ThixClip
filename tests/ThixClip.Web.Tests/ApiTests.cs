using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using MatCloud.Contract;
using MatCloud.Contract.Clip;

namespace ThixClip.Web.Tests;

/// <summary>The device API and the pages over HTTP, in the test host against a real PostgreSQL (THIXCLIP_TEST_DB).</summary>
public sealed partial class ApiTests
{
    [DbFact]
    public async Task ADeviceSyncsTextsAndImages()
    {
        await using var test = await TestDatabase.CreateAsync();
        await using var host = await TestHost.StartAsync(test.ConnectionString);
        var anna = TestDatabase.User("anna");

        var anonymous = host.Browser(null);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(ClipContract.Changes)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await host.Device(anna, "PC-1", CloudApps.Note).GetAsync(ClipContract.Changes)).StatusCode);

        var pc = host.Device(anna, "PC-1");
        var mac = host.Device(anna, "Mac");

        // the Mac waits; the PC pushes a text and a picture
        var waiting = mac.GetFromJsonAsync<WaitResult>($"{ClipContract.Wait}?since=0&timeout=20", CloudContract.Json);
        var png = Samples.Picture(300, 200);
        var text = Samples.Text("Release-Plan Q2: Features, Tests, Rollout");
        var image = Samples.Image(png, ocr: "Diagramm");
        var push = await pc.PostAsJsonAsync(ClipContract.Push, new ClipPushRequest([text, image]), CloudContract.Json);
        Assert.Equal(HttpStatusCode.OK, push.StatusCode);
        var pushed = (await push.Content.ReadFromJsonAsync<ClipPushResponse>(CloudContract.Json))!;
        Assert.True(pushed.Results[1].NeedsImage);
        Assert.True((await waiting.WaitAsync(TimeSpan.FromSeconds(10)))!.Latest > 0);

        var upload = await pc.PutAsync(ClipContract.Image(image.SyncId), new ByteArrayContent(png) { Headers = { ContentType = new MediaTypeHeaderValue("image/png") } });
        Assert.Equal(HttpStatusCode.OK, upload.StatusCode);

        var changes = (await mac.GetFromJsonAsync<ClipChangeSet>($"{ClipContract.Changes}?since=0", CloudContract.Json))!;
        Assert.Equal(2, changes.Clips.Count);
        Assert.Equal("PC-1", changes.Clips[0].Source);
        Assert.True(changes.Clips.Single(c => c.Kind == ClipKind.Image).HasImage);
        Assert.Equal(png, await mac.GetByteArrayAsync(ClipContract.Image(image.SyncId)));
        Assert.Equal("image/png", (await mac.GetAsync(ClipContract.Thumbnail(image.SyncId))).Content.Headers.ContentType!.MediaType);

        // a bad push is refused whole, with the field
        var bad = await pc.PostAsJsonAsync(ClipContract.Push, new ClipPushRequest([Samples.Text("x") with { ContentHash = "nope" }]), CloudContract.Json);
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        Assert.Equal("clips[0].contentHash", (await bad.Content.ReadFromJsonAsync<ApiError>(CloudContract.Json))!.Field);

        // a picture above the limit of the contract: 413 at "image"
        var huge = await pc.PutAsync(ClipContract.Image(image.SyncId), new ByteArrayContent(new byte[ClipContract.MaxImageBytes + 1]));
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, huge.StatusCode);
        Assert.Equal("image", (await huge.Content.ReadFromJsonAsync<ApiError>(CloudContract.Json))!.Field);
        Assert.Equal(HttpStatusCode.NotFound, (await pc.GetAsync(ClipContract.Image(Guid.NewGuid()))).StatusCode);

        // the settings of the clips: retention from a device
        var settings = await mac.PutAsJsonAsync(ClipContract.Settings, new ClipSettings(7), CloudContract.Json);
        Assert.Equal(7, (await settings.Content.ReadFromJsonAsync<ClipSettings>(CloudContract.Json))!.RetentionDays);
        Assert.Equal(7, (await mac.GetFromJsonAsync<ClipSettings>(ClipContract.Settings, CloudContract.Json))!.RetentionDays);
        var refused = await mac.PutAsJsonAsync(ClipContract.Settings, new ClipSettings(3), CloudContract.Json);
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Equal("retentionDays", (await refused.Content.ReadFromJsonAsync<ApiError>(CloudContract.Json))!.Field);

        // the changes of the device are stamped with its account
        Assert.Equal([$"{anna.Id} | {anna.Id}"], (await test.RowsAsync("""SELECT DISTINCT "CreateUserId", "UpdateUserId" FROM clip."ClipEntry" """)));
    }

    [DbFact]
    public async Task TheBrowserFetchesPicturesAndWaitsOnlyWithASignIn()
    {
        await using var test = await TestDatabase.CreateAsync();
        await using var host = await TestHost.StartAsync(test.ConnectionString);
        var anna = TestDatabase.User("anna");
        var ben = TestDatabase.User("ben");
        var png = Samples.Picture(40, 30);
        var image = Samples.Image(png);
        var pc = host.Device(anna, "PC-1");
        await pc.PostAsJsonAsync(ClipContract.Push, new ClipPushRequest([image]), CloudContract.Json);
        await pc.PutAsync(ClipContract.Image(image.SyncId), new ByteArrayContent(png));
        var id = long.Parse((await test.RowsAsync("""SELECT "Id" FROM clip."ClipEntry" """)).Single(), System.Globalization.CultureInfo.InvariantCulture);

        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Browser(null).GetAsync("/live/clip/revision?since=0&timeout=1")).StatusCode);
        var browser = host.Browser(anna);
        var answer = await browser.GetAsync("/live/clip/revision?since=0&timeout=1");
        Assert.Equal("no-store", answer.Headers.CacheControl!.ToString());
        Assert.Contains("\"latest\":", await answer.Content.ReadAsStringAsync());

        var picture = await browser.GetAsync($"/live/clip/{id}/image?download=true");
        Assert.Equal(png, await picture.Content.ReadAsByteArrayAsync());
        Assert.Equal($"ThixClip-{id}.png", picture.Content.Headers.ContentDisposition!.FileName);
        var cache = (await browser.GetAsync($"/live/clip/{id}/thumbnail")).Headers.CacheControl!;
        Assert.Equal((true, TimeSpan.FromDays(1)), (cache.Private, cache.MaxAge));
        Assert.Equal(HttpStatusCode.NotFound, (await host.Browser(ben).GetAsync($"/live/clip/{id}/image")).StatusCode);
    }

    [DbFact]
    public async Task ThePagesShowCreateAndChangeTheClipsOfTheAccount()
    {
        await using var test = await TestDatabase.CreateAsync();
        await using var host = await TestHost.StartAsync(test.ConnectionString);
        var anna = TestDatabase.User("anna");
        var browser = host.Browser(anna);

        var empty = await browser.GetStringAsync("/Clip");
        Assert.Contains("Noch nichts kopiert", empty);
        Assert.Contains("_content/ThixClip.Web/css/clip.css", empty);
        Assert.Contains("_content/ThixClip.Web/js/clip-live.js", empty);
        Assert.Contains("aria-label=\"Neuer Eintrag\"", empty);
        Assert.Contains("<h1>Verlauf</h1>", empty);
        Assert.Contains("data-nav-panel=\"clip\"", empty);
        Assert.Contains("href=\"/Clip?flag=pinned\"", empty);

        // a new text in the browser: the form with its antiforgery token, then the clip's own page
        var form = await browser.GetAsync("/Clip/Edit");
        var page = await form.Content.ReadAsStringAsync();
        Assert.Contains("name=\"Kind\"", page);
        var created = await PostAsync(browser, form, page, "/Clip/Edit", new() { ["Kind"] = "Text", ["Text"] = "https://example.com/produkt" });
        Assert.Equal(HttpStatusCode.Redirect, created.StatusCode);
        var clipUrl = created.Headers.Location!.OriginalString;
        Assert.StartsWith("/Clip/Edit?id=", clipUrl);

        // a picture without a file: only the business layer's message, no "required" of model binding for the text an image has not
        // (this host does not switch the implicit required off, as MatCloud does)
        var noImage = await PostAsync(browser, form, page, "/Clip/Edit", new() { ["Kind"] = "Image" });
        var refusal = await noImage.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, noImage.StatusCode);
        Assert.Contains("Bitte ein Bild ausw", refusal);
        Assert.Single(Regex.Matches(Regex.Match(refusal, "data-validation-summary.*?</ul>", RegexOptions.Singleline).Value, "<li>"));

        var clip = await browser.GetStringAsync(clipUrl);
        Assert.Contains("Link öffnen", clip);
        Assert.Contains($"data-confirm=\"{WebUtility.HtmlEncode("Diesen Eintrag löschen? Er verschwindet auch auf allen Geräten.")}\"", clip);
        Assert.Contains("mat-btn-row--form", clip);
        Assert.Contains("/_content/MatUi/css/matui-razor.css", clip);
        Assert.Contains("_content/ThixClip.Web/js/clip-image.js", clip);

        var list = await browser.GetStringAsync("/Clip?kind=link");
        Assert.Contains("https://example.com/produkt", list);
        Assert.Contains("data-live-revision=\"", list);
        Assert.DoesNotContain("https://example.com/produkt", await host.Browser(TestDatabase.User("ben")).GetStringAsync("/Clip"));

        // the device of the account gets it through the sync
        var changes = (await host.Device(anna, "PC-1").GetFromJsonAsync<ClipChangeSet>($"{ClipContract.Changes}?since=0", CloudContract.Json))!;
        Assert.Equal(("Web", ClipKind.Link), (changes.Clips.Single().Source, changes.Clips.Single().Kind));

        // the settings: a choice the contract does not know is refused at its field
        var settingsForm = await browser.GetAsync("/Clip/Settings");
        var settingsPage = await settingsForm.Content.ReadAsStringAsync();
        var wrong = await PostAsync(browser, settingsForm, settingsPage, "/Clip/Settings", new() { ["RetentionDays"] = "3" });
        Assert.Equal(HttpStatusCode.OK, wrong.StatusCode);
        Assert.Contains("Diese Speicherdauer gibt es nicht", await wrong.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.Redirect, (await PostAsync(browser, settingsForm, settingsPage, "/Clip/Settings", new() { ["RetentionDays"] = "7" })).StatusCode);
        Assert.Equal(7, (await host.Device(anna, "PC-1").GetFromJsonAsync<ClipSettings>(ClipContract.Settings, CloudContract.Json))!.RetentionDays);
    }

    [GeneratedRegex("name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"")]
    private static partial Regex TokenRegex();

    /// <summary>Posts a form of a page as a browser does: the antiforgery token of the page and its cookie.</summary>
    private static async Task<HttpResponseMessage> PostAsync(HttpClient browser, HttpResponseMessage form, string page, string url, Dictionary<string, string> fields)
    {
        fields["__RequestVerificationToken"] = WebUtility.HtmlDecode(TokenRegex().Match(page).Groups[1].Value);
        using var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = new FormUrlEncodedContent(fields) };
        var cookies = form.Headers.TryGetValues("Set-Cookie", out var set) ? set.Select(c => c.Split(';')[0]) : [];
        request.Headers.Add("Cookie", string.Join("; ", cookies));
        return await browser.SendAsync(request);
    }
}
