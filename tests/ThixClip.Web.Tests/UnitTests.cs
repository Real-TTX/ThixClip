using System.Text.Json;
using SkiaSharp;
using ThixClip.Web.Business;
using ThixClip.Web.Presentation;
using MatCloud.Contract;
using MatCloud.Contract.Clip;

namespace ThixClip.Web.Tests;

/// <summary>What needs no database: content, images, validation, the contract's JSON, the texts of the pages.</summary>
public sealed class UnitTests
{
    [Fact]
    public void HashOfTextIsSha256OfUtf8InUpperCase()
    {
        // SHA-256("abc") is well known
        Assert.Equal("BA7816BF8F01CFEA414140DE5DAE2223B00361A396177A9CB410FF61F20015AD", ClipContent.HashText("abc"));
        Assert.NotEqual(ClipContent.HashText("abc"), ClipContent.HashText("abc "));
        Assert.Equal(ClipContent.HashText("Grüße"), ClipContent.HashBytes(System.Text.Encoding.UTF8.GetBytes("Grüße")));
    }

    [Theory]
    [InlineData("https://www.example.com/produkt", true)]
    [InlineData("  http://example.com  ", true)]
    [InlineData("https://example.com/a b", false)]
    [InlineData("ftp://example.com", false)]
    [InlineData("Produktmeeting morgen um 10 Uhr", false)]
    [InlineData("see https://example.com", false)]
    public void ALinkIsExactlyOneHttpAddress(string text, bool isLink)
    {
        Assert.Equal(isLink, ClipContent.IsLink(text));
        Assert.Equal(isLink ? ClipKind.Link : ClipKind.Text, ClipContent.KindOfText(text));
    }

    [Fact]
    public void PreviewIsOneLineAndShort()
    {
        Assert.Equal("To-do: Konzept finalisieren, Feedback", ClipContent.Preview("To-do:\r\nKonzept finalisieren,\n\tFeedback"));
        var preview = ClipContent.Preview(new string('x', 500), 100);
        Assert.Equal(101, preview.Length);
        Assert.EndsWith("…", preview);
    }

    [Fact]
    public void NormalizeHashAcceptsOnlySha256()
    {
        var hash = ClipContent.HashText("x");
        Assert.Equal(hash, ClipContent.NormalizeHash(hash.ToLowerInvariant()));
        Assert.Null(ClipContent.NormalizeHash("abc"));
        Assert.Null(ClipContent.NormalizeHash(null));
    }

    [Fact]
    public void APngIsKeptAsItCameWithAThumbnail()
    {
        var png = Samples.Picture(1920, 1080);
        var outcome = ImageTools.Prepare(png);
        Assert.True(outcome.Ok, outcome.Error);
        var image = outcome.Value!;
        Assert.Equal(png, image.Png);
        Assert.Equal(1920, image.Width);
        Assert.Equal(1080, image.Height);
        Assert.Equal(ClipContent.HashBytes(png), image.ContentHash);

        using var thumbnail = SKBitmap.Decode(image.Thumbnail);
        Assert.Equal(ClipContract.ThumbnailSize, thumbnail.Width);
        Assert.Equal(180, thumbnail.Height);
    }

    [Fact]
    public void AJpegBecomesAPng()
    {
        var jpeg = Samples.Picture(200, 100, SKEncodedImageFormat.Jpeg);
        var outcome = ImageTools.Prepare(jpeg);
        Assert.True(outcome.Ok, outcome.Error);
        using var codec = SKCodec.Create(new SKMemoryStream(outcome.Value!.Png));
        Assert.Equal(SKEncodedImageFormat.Png, codec.EncodedFormat);
        Assert.Equal(200, outcome.Value.Width);
    }

    [Fact]
    public void SomethingThatIsNoImageIsRefused()
    {
        Assert.False(ImageTools.Prepare("not an image"u8.ToArray()).Ok);
        Assert.False(ImageTools.Prepare([]).Ok);
    }

    [Fact]
    public void PushValidationNamesTheField()
    {
        Assert.Null(ClipSyncService.Validate(new ClipPushRequest([Samples.Text("hello")])));

        var wrongHash = Samples.Text("hello") with { ContentHash = ClipContent.HashText("other") };
        Assert.Equal("clips[0].contentHash", ClipSyncService.Validate(new ClipPushRequest([wrongHash]))!.Value.Field);

        var empty = Samples.Text("hello") with { Text = "  " };
        Assert.Equal("clips[0].text", ClipSyncService.Validate(new ClipPushRequest([empty]))!.Value.Field);

        var noId = Samples.Text("hello") with { SyncId = Guid.Empty };
        Assert.Equal("clips[0].syncId", ClipSyncService.Validate(new ClipPushRequest([noId]))!.Value.Field);

        // a tombstone needs no content
        var tombstone = Samples.Text("hello") with { IsDeleted = true, Text = null, ContentHash = string.Empty };
        Assert.Null(ClipSyncService.Validate(new ClipPushRequest([tombstone])));

        var tooMany = Enumerable.Range(0, ClipContract.MaxBatchSize + 1).Select(i => Samples.Text("t" + i)).ToList();
        Assert.Equal("clips", ClipSyncService.Validate(new ClipPushRequest(tooMany))!.Value.Field);
    }

    [Fact]
    public void TheContractSpeaksCamelCaseWithEnumsAsText()
    {
        var dto = Samples.Text("https://example.com");
        var json = JsonSerializer.Serialize(dto, CloudContract.Json);
        Assert.Contains("\"syncId\"", json);
        Assert.Contains("\"kind\":\"Link\"", json);
        Assert.DoesNotContain("\"ocrText\"", json); // nulls are left out

        var back = JsonSerializer.Deserialize<ClipDto>(json, CloudContract.Json)!;
        Assert.Equal(dto, back);
    }

    [Fact]
    public void RetentionChoicesHaveNames()
    {
        foreach (var days in ClipContract.RetentionChoices)
        {
            Assert.False(string.IsNullOrEmpty(ClipSettingsService.RetentionName(days)));
        }

        Assert.Equal("Unbegrenzt", ClipSettingsService.RetentionName(0));
    }

    [Fact]
    public void NumbersAndSizesAreGerman()
    {
        Assert.Equal("12.345", MatUi.Razor.UiHtml.Number(12345));
        Assert.Equal("1,5 MB", ClipText.Bytes(1536 * 1024));
        Assert.Equal("2,0 GB", ClipText.Bytes(2L * 1024 * 1024 * 1024));
        Assert.Equal("512 B", ClipText.Bytes(512));
    }

    [Fact]
    public void AnActorOfAnotherAppMayNotUseTheClips()
    {
        Assert.True(new ClipActor(1).MayUseClips);
        Assert.True(new ClipActor(1, 7, "PC", CloudApps.Clip).MayUseClips);
        Assert.False(new ClipActor(1, 7, "PC", CloudApps.Note).MayUseClips);
        Assert.Equal("Web", new ClipActor(1).Source);
        Assert.Equal("PC", new ClipActor(1, 7, "PC", CloudApps.Clip).Source);
    }

    [Fact]
    public void ALikePatternMatchesItsWildcardsLiterally() => Assert.Equal("50\\% \\_a\\\\b", ClipContent.EscapeLike("50% _a\\b"));
}
