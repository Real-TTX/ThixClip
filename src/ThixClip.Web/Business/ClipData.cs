using Microsoft.EntityFrameworkCore;
using ThixClip.Web.Data;

namespace ThixClip.Web.Business;

/// <summary>What an account keeps in ThixClip: how many clips, how many bytes (text and pictures), when it changed last.</summary>
public sealed record ClipUsage(long Items, long Bytes, DateTime? LastChange);

/// <summary>
/// What a host asks of ThixClip's data as a whole, never its content: the usage of an account and of all accounts (an administrator sees numbers,
/// never clips), and the erasure of an account's clips (the account is deleted, or the person deletes the app's data).
/// </summary>
public static class ClipData
{
    /// <summary>Removes everything the account keeps in ThixClip, for good: its clips with their pictures and its settings.</summary>
    public static async Task DeleteAsync(ClipDb db, long userId, CancellationToken ct = default)
    {
        await db.Clips.Where(c => c.UserId == userId).ExecuteDeleteAsync(ct);
        await db.ClipAccounts.Where(a => a.UserId == userId).ExecuteDeleteAsync(ct);
        RevisionSignals.Notify(Revisions.Stream(userId));
    }

    public static Task<ClipUsage> UsageAsync(ClipDb db, long userId, CancellationToken ct = default)
        => UsageOfAsync(db.Clips.AsNoTracking().Where(c => c.UserId == userId), ct);

    public static Task<ClipUsage> TotalUsageAsync(ClipDb db, CancellationToken ct = default)
        => UsageOfAsync(db.Clips.AsNoTracking(), ct);

    /// <summary>The hourly housekeeping: the retention of every account. Answers how many clips went.</summary>
    public static Task<int> MaintainAsync(ClipDb db, CancellationToken ct = default) => ClipService.ApplyRetentionForAllAsync(db, ct);

    private static async Task<ClipUsage> UsageOfAsync(IQueryable<ClipEntry> clips, CancellationToken ct)
    {
        var live = clips.Where(c => c.UpdateState != SoftEntity.Deleted);
        var count = await live.LongCountAsync(ct);
        var bytes = await live.SumAsync(c => (long)(c.Text == null ? 0 : c.Text.Length) + (c.ImageBytes ?? 0), ct);
        var last = await clips.MaxAsync(c => (DateTime?)c.UpdateDate, ct);
        return new ClipUsage(count, bytes, last);
    }
}
