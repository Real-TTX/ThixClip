using Microsoft.EntityFrameworkCore;
using ThixClip.Web.Business;
using ThixClip.Web.Data;
using MatCloud.Contract;
using MatCloud.Contract.Clip;

namespace ThixClip.Web.Tests;

/// <summary>The sync rules of the business layer against a real PostgreSQL (THIXCLIP_TEST_DB).</summary>
public sealed class SyncTests
{

    [DbFact]
    public async Task APushCreatesClipsAndChangesReturnThemInRevisionOrder()
    {
        await using var test = await TestDatabase.CreateAsync();
        var anna = TestDatabase.User("anna");
        var pc = anna.Device();

        var first = Samples.Text("Produktmeeting morgen um 10 Uhr");
        var second = Samples.Text("https://www.example.com/produkt");
        var response = await ClipSyncService.PushAsync(test.Db, pc, new ClipPushRequest([first, second]));

        Assert.Equal(2, response.Results.Count);
        Assert.All(response.Results, r => Assert.True(r.Revision > 0));
        Assert.Equal(response.Results.Max(r => r.Revision), response.Latest);

        var changes = await ClipSyncService.ChangesAsync(test.NewContext(), pc, 0, 100);
        Assert.Equal([first.SyncId, second.SyncId], changes.Clips.Select(c => c.SyncId));
        Assert.Equal(ClipKind.Link, changes.Clips[1].Kind);
        Assert.Equal(changes.Clips[^1].Revision, changes.Latest);
        Assert.False(changes.HasMore);
        Assert.Equal(ClipContract.DefaultRetentionDays, changes.RetentionDays);

        var nothing = await ClipSyncService.ChangesAsync(test.NewContext(), pc, changes.Latest, 100);
        Assert.Empty(nothing.Clips);
        Assert.Equal(changes.Latest, nothing.Latest);
    }

    [DbFact]
    public async Task ChangesComeInPages()
    {
        await using var test = await TestDatabase.CreateAsync();
        var anna = TestDatabase.User("anna");
        var pc = anna.Device();
        await ClipSyncService.PushAsync(test.Db, pc, new ClipPushRequest(Enumerable.Range(0, 5).Select(i => Samples.Text("clip " + i)).ToList()));

        var page = await ClipSyncService.ChangesAsync(test.NewContext(), pc, 0, 2);
        Assert.Equal(2, page.Clips.Count);
        Assert.True(page.HasMore);
        var rest = await ClipSyncService.ChangesAsync(test.NewContext(), pc, page.Latest, 10);
        Assert.Equal(3, rest.Clips.Count);
        Assert.False(rest.HasMore);
    }

    [DbFact]
    public async Task TheSameContentUnderANewSyncIdMergesIntoTheExistingClip()
    {
        await using var test = await TestDatabase.CreateAsync();
        var anna = TestDatabase.User("anna");
        var original = Samples.Text("same text", DateTimeOffset.UtcNow.AddHours(-2));
        await ClipSyncService.PushAsync(test.Db, anna.Device("PC-1"), new ClipPushRequest([original]));

        var copiedElsewhere = Samples.Text("same text", DateTimeOffset.UtcNow.AddMinutes(-1), favorite: true);
        var response = await ClipSyncService.PushAsync(test.NewContext(), anna.Device("Mac"), new ClipPushRequest([copiedElsewhere]));

        var result = Assert.Single(response.Results);
        Assert.Equal(original.SyncId, result.MergedInto);
        var clips = await test.NewContext().Clips.Where(c => c.UserId == anna.Id).ToListAsync();
        var clip = Assert.Single(clips);
        Assert.True(clip.IsFavorite);
        Assert.True(clip.CopiedDate > DateTime.UtcNow.AddMinutes(-5), "the clip moved to the top");
    }

    [DbFact]
    public async Task TheNewerChangeWinsAndAnOlderOneIsIgnored()
    {
        await using var test = await TestDatabase.CreateAsync();
        var anna = TestDatabase.User("anna");
        var pc = anna.Device();
        var clip = Samples.Text("note", DateTimeOffset.UtcNow.AddMinutes(-10));
        await ClipSyncService.PushAsync(test.Db, pc, new ClipPushRequest([clip]));

        var newer = clip with { IsFavorite = true, UpdatedAt = DateTimeOffset.UtcNow.AddMinutes(-1) };
        await ClipSyncService.PushAsync(test.NewContext(), pc, new ClipPushRequest([newer]));
        var older = clip with { IsPinned = true, IsFavorite = false, UpdatedAt = DateTimeOffset.UtcNow.AddMinutes(-5) };
        await ClipSyncService.PushAsync(test.NewContext(), pc, new ClipPushRequest([older]));

        var stored = await test.NewContext().Clips.SingleAsync(c => c.SyncId == clip.SyncId);
        Assert.True(stored.IsFavorite);
        Assert.False(stored.IsPinned);
    }

    [DbFact]
    public async Task DeletingWinsAndIsSyncedAsATombstone()
    {
        await using var test = await TestDatabase.CreateAsync();
        var anna = TestDatabase.User("anna");
        var pc = anna.Device();
        var clip = Samples.Text("secret", DateTimeOffset.UtcNow.AddMinutes(-10));
        await ClipSyncService.PushAsync(test.Db, pc, new ClipPushRequest([clip]));
        var before = await ClipSyncService.ChangesAsync(test.NewContext(), pc, 0, 100);

        // deleted in the browser
        var id = await test.NewContext().Clips.Where(c => c.SyncId == clip.SyncId).Select(c => c.Id).SingleAsync();
        Assert.True((await ClipService.DeleteAsync(test.NewContext(), anna.Browser, id)).Ok);

        var changes = await ClipSyncService.ChangesAsync(test.NewContext(), pc, before.Latest, 100);
        var tombstone = Assert.Single(changes.Clips);
        Assert.True(tombstone.IsDeleted);
        Assert.Null(tombstone.Text);
        Assert.Equal(clip.SyncId, tombstone.SyncId);

        // a later change from a device does not bring it back
        var late = clip with { IsFavorite = true, UpdatedAt = DateTimeOffset.UtcNow };
        var response = await ClipSyncService.PushAsync(test.NewContext(), pc, new ClipPushRequest([late]));
        Assert.True(Assert.Single(response.Results).IsDeleted);
        Assert.Empty((await ClipService.ListAsync(test.NewContext(), anna.Browser, new ClipQuery(null, null, null, "copied", true, 1, 50))).Items);
    }

    [DbFact]
    public async Task AnImageClipAsksForItsPngAndServesItAfterTheUpload()
    {
        await using var test = await TestDatabase.CreateAsync();
        var anna = TestDatabase.User("anna");
        var pc = anna.Device();
        var png = Samples.Picture(640, 480);
        var clip = Samples.Image(png, ocr: "To-do: Konzept finalisieren");

        var pushed = await ClipSyncService.PushAsync(test.Db, pc, new ClipPushRequest([clip]));
        Assert.True(Assert.Single(pushed.Results).NeedsImage);
        Assert.Null(await ClipSyncService.ImageAsync(test.NewContext(), pc, clip.SyncId, thumbnail: false));

        var upload = await ClipSyncService.UploadImageAsync(test.NewContext(), pc, clip.SyncId, png);
        Assert.True(upload.Ok, upload.Error);
        Assert.True(upload.Value > pushed.Latest, "the upload is a change of its own");

        Assert.Equal(png, await ClipSyncService.ImageAsync(test.NewContext(), pc, clip.SyncId, thumbnail: false));
        Assert.NotNull(await ClipSyncService.ImageAsync(test.NewContext(), pc, clip.SyncId, thumbnail: true));
        var changes = await ClipSyncService.ChangesAsync(test.NewContext(), pc, pushed.Latest, 10);
        var dto = Assert.Single(changes.Clips);
        Assert.True(dto.HasImage);
        Assert.Equal(640, dto.ImageWidth);

        // the search finds the text recognised in the picture
        var found = await ClipService.ListAsync(test.NewContext(), anna.Browser, new ClipQuery("konzept", null, null, "copied", true, 1, 50));
        Assert.Single(found.Items);
    }

    [DbFact]
    public async Task AnotherAccountSeesNothing()
    {
        await using var test = await TestDatabase.CreateAsync();
        var anna = TestDatabase.User("anna");
        var ben = TestDatabase.User("ben");
        var png = Samples.Picture(10, 10);
        var clip = Samples.Image(png);
        await ClipSyncService.PushAsync(test.Db, anna.Device(), new ClipPushRequest([clip]));
        await ClipSyncService.UploadImageAsync(test.NewContext(), anna.Device(), clip.SyncId, png);

        var benPc = ben.Device();
        Assert.Empty((await ClipSyncService.ChangesAsync(test.NewContext(), benPc, 0, 100)).Clips);
        Assert.Null(await ClipSyncService.ImageAsync(test.NewContext(), benPc, clip.SyncId, false));
        Assert.False((await ClipSyncService.UploadImageAsync(test.NewContext(), benPc, clip.SyncId, png)).Ok);
        var annaClipId = await test.NewContext().Clips.Select(c => c.Id).SingleAsync();
        Assert.True((await ClipService.GetAsync(test.NewContext(), ben.Browser, annaClipId)).NotFound, "an administrator has no access to the clips of others");
    }

    [DbFact]
    public async Task ClearingTheHistoryKeepsFavouritesAndPinned()
    {
        await using var test = await TestDatabase.CreateAsync();
        var anna = TestDatabase.User("anna");
        var pc = anna.Device();
        await ClipSyncService.PushAsync(test.Db, pc, new ClipPushRequest([
            Samples.Text("one"), Samples.Text("two", favorite: true), Samples.Text("three") with { IsPinned = true }, Samples.Text("four")]));

        var removed = await ClipService.ClearHistoryAsync(test.NewContext(), anna.Browser, ClearRange.All);
        Assert.Equal(2, removed);
        var left = await ClipService.ListAsync(test.NewContext(), anna.Browser, new ClipQuery(null, null, null, "copied", true, 1, 50));
        Assert.Equal(2, left.Items.Count);
        var tombstones = (await ClipSyncService.ChangesAsync(test.NewContext(), pc, 0, 100)).Clips.Count(c => c.IsDeleted);
        Assert.Equal(2, tombstones);
    }

    [DbFact]
    public async Task ClearingARangeTakesOnlyWhatWasCopiedWithinIt()
    {
        await using var test = await TestDatabase.CreateAsync();
        var anna = TestDatabase.User("anna");
        var pc = anna.Device();
        var now = DateTimeOffset.UtcNow;
        await ClipSyncService.PushAsync(test.Db, pc, new ClipPushRequest([
            Samples.Text("just now", now.AddMinutes(-5)), Samples.Text("favourite just now", now.AddMinutes(-5), favorite: true),
            Samples.Text("this morning", now.AddHours(-5)), Samples.Text("last week", now.AddDays(-6)), Samples.Text("last month", now.AddDays(-29))]));
        var actor = anna.Browser;

        Assert.Equal(1, await ClipService.ClearHistoryAsync(test.NewContext(), actor, ClearRange.LastHour));
        Assert.Equal(1, await ClipService.ClearHistoryAsync(test.NewContext(), actor, ClearRange.Last24Hours));
        Assert.Equal(0, await ClipService.ClearHistoryAsync(test.NewContext(), actor, (ClearRange)42));
        Assert.Equal(1, await ClipService.ClearHistoryAsync(test.NewContext(), actor, ClearRange.Last4Weeks));
        var left = await ClipService.ListAsync(test.NewContext(), actor, new ClipQuery(null, null, null, "copied", true, 1, 50));
        Assert.Equal(["favourite just now", "last month"], left.Items.Select(i => i.Preview));
    }

    [DbFact]
    public async Task RetentionRemovesOldClipsButNotMarkedOnes()
    {
        await using var test = await TestDatabase.CreateAsync();
        var anna = TestDatabase.User("anna");
        var pc = anna.Device();
        var old = DateTimeOffset.UtcNow.AddDays(-40);
        await ClipSyncService.PushAsync(test.Db, pc, new ClipPushRequest([
            Samples.Text("old", old), Samples.Text("old favourite", old, favorite: true), Samples.Text("new")]));

        Assert.Equal(1, await ClipService.ApplyRetentionForAllAsync(test.NewContext()));
        var left = await ClipService.ListAsync(test.NewContext(), anna.Browser, new ClipQuery(null, null, null, "copied", true, 1, 50));
        Assert.Equal(["new", "old favourite"], left.Items.Select(i => i.Preview));

        // keeping forever: nothing more goes
        Assert.True((await ClipSettingsService.SetRetentionAsync(test.NewContext(), anna.Browser, 0)).Ok);
        Assert.Equal(0, await ClipService.ApplyRetentionForAllAsync(test.NewContext()));
    }

    [DbFact]
    public async Task TheLongPollWakesUpOnAChangeOfTheAccount()
    {
        await using var test = await TestDatabase.CreateAsync();
        var anna = TestDatabase.User("anna");
        var pc = anna.Device();
        var latest = await ClipService.LatestRevisionAsync(test.Db, anna.Id);

        var waiting = ClipService.WaitAsync(test.NewContext(), pc, latest, TimeSpan.FromSeconds(20), CancellationToken.None);
        await Task.Delay(300);
        Assert.False(waiting.IsCompleted);

        await ClipSyncService.PushAsync(test.NewContext(), anna.Device("Mac"), new ClipPushRequest([Samples.Text("from the Mac")]));
        var woke = await waiting.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(woke > latest);

        // nothing new: the poll ends after its time with the same revision
        var idle = await ClipService.WaitAsync(test.NewContext(), pc, woke, TimeSpan.FromMilliseconds(500), CancellationToken.None);
        Assert.Equal(woke, idle);
    }
}
