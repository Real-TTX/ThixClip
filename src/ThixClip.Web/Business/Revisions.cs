using System.Collections.Concurrent;
using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using ThixClip.Web.Data;

namespace ThixClip.Web.Business;

/// <summary>
/// The revisions of the clips of one account (a stream). Every change takes the next number of the sequence <c>clip."ClipRevision"</c> inside a
/// transaction that holds the lock of the account's stream (<c>pg_advisory_xact_lock</c>). So the changes of an account are numbered in the order they
/// are committed: once a device has seen revision N, nothing below N can still appear, and "everything above N" never misses a change. After the commit
/// the waiting long polls of the account are woken (<see cref="RevisionSignals"/>).
/// </summary>
public static class Revisions
{
    /// <summary>The app of the streams (the name of the lock and of the signals): the clips.</summary>
    public const string App = "clip";

    /// <summary>The name of the stream of an account ("clip/12").</summary>
    public static string Stream(long userId) => App + "/" + userId.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Runs <paramref name="change"/> in a transaction that holds the lock of the account's stream, then wakes the waiters of the stream.</summary>
    public static async Task<T> ChangeAsync<T>(ClipDb db, long userId, Func<Task<T>> change, CancellationToken ct = default)
    {
        T result;
        await using (var transaction = await db.Database.BeginTransactionAsync(ct))
        {
            await ExecuteAsync(db, "SELECT pg_advisory_xact_lock(@p0)", ct, LockKey(App, userId));
            result = await change();
            await transaction.CommitAsync(ct);
        }

        RevisionSignals.Notify(Stream(userId));
        return result;
    }

    /// <summary>The next revision (only call it inside <see cref="ChangeAsync{T}"/>).</summary>
    public static async Task<long> NextAsync(ClipDb db, CancellationToken ct = default)
        => await ScalarAsync(db, $"SELECT nextval('{ClipModel.RevisionSequenceSql}')", ct);

    /// <summary>
    /// The key of the advisory lock of a stream: the account in the low bits, a hash of the app above, in a range of its own (the same key MatCloud
    /// took for the clips while the module lived there, so a host that still runs both never lets two writers of one account in at once).
    /// </summary>
    private static long LockKey(string app, long userId)
    {
        uint hash = 2166136261;
        foreach (var c in app)
        {
            hash = (hash ^ c) * 16777619;
        }

        return 0x4D43_0000_0000_0000L | ((long)(hash & 0xFFFF) << 32) | (userId & 0xFFFF_FFFFL);
    }

    public static async Task<long> ScalarAsync(ClipDb db, string sql, CancellationToken ct, params object[] parameters)
    {
        await using var command = await CommandAsync(db, sql, parameters, ct);
        var value = await command.ExecuteScalarAsync(ct);
        return Convert.ToInt64(value, System.Globalization.CultureInfo.InvariantCulture);
    }

    public static async Task<List<long>> ColumnAsync(ClipDb db, string sql, CancellationToken ct, params object[] parameters)
    {
        await using var command = await CommandAsync(db, sql, parameters, ct);
        await using var reader = await command.ExecuteReaderAsync(ct);
        var values = new List<long>();
        while (await reader.ReadAsync(ct))
        {
            values.Add(reader.GetInt64(0));
        }

        return values;
    }

    public static async Task ExecuteAsync(ClipDb db, string sql, CancellationToken ct, params object[] parameters)
    {
        await using var command = await CommandAsync(db, sql, parameters, ct);
        await command.ExecuteNonQueryAsync(ct);
    }

    /// <summary>A command on the connection of the context, in its transaction; the parameters are @p0, @p1 ...</summary>
    private static async Task<DbCommand> CommandAsync(ClipDb db, string sql, object[] parameters, CancellationToken ct)
    {
        var connection = db.Database.GetDbConnection();
        if (connection.State != System.Data.ConnectionState.Open)
        {
            await db.Database.OpenConnectionAsync(ct);
        }

        var command = connection.CreateCommand();
        command.CommandText = sql;
        command.Transaction = db.Database.CurrentTransaction?.GetDbTransaction();
        for (var i = 0; i < parameters.Length; i++)
        {
            var parameter = command.CreateParameter();
            parameter.ParameterName = "p" + i;
            parameter.Value = parameters[i];
            command.Parameters.Add(parameter);
        }

        return command;
    }
}

/// <summary>
/// The long polls of the accounts, in memory: a waiter takes the signal of its stream BEFORE it reads the latest revision, and every committed
/// change completes the signal and replaces it, so no change between the read and the wait is lost. One instance of the server.
/// </summary>
public static class RevisionSignals
{
    private static readonly ConcurrentDictionary<string, TaskCompletionSource> Signals = new();

    /// <summary>The signal the next change of the stream completes.</summary>
    public static Task Next(string stream)
        => Signals.GetOrAdd(stream, _ => new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously)).Task;

    public static void Notify(string stream)
    {
        if (Signals.TryRemove(stream, out var signal))
        {
            signal.TrySetResult();
        }
    }
}
