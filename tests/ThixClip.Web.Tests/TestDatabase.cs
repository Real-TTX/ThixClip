using Npgsql;
using SkiaSharp;
using MatCloud.Contract.Clip;
using Microsoft.EntityFrameworkCore;
using ThixClip.Web.Business;
using ThixClip.Web.Data;

namespace ThixClip.Web.Tests;

/// <summary>A test that needs PostgreSQL: it runs when <c>THIXCLIP_TEST_DB</c> names a server (a connection string with the right to create databases), else it is skipped.</summary>
public sealed class DbFactAttribute : FactAttribute
{
    public DbFactAttribute()
    {
        if (TestDatabase.Admin is null)
        {
            Skip = "THIXCLIP_TEST_DB is not set (a PostgreSQL connection string with the right to create databases).";
        }
    }
}

/// <summary>An account of the host as ThixClip knows it: an id (ThixClip keeps no accounts).</summary>
public sealed record TestUser(long Id, string Name)
{
    public ClipActor Browser => new(Id);

    public ClipActor Device(string name = "PC-1") => new(Id, 1, name, MatCloud.Contract.CloudApps.Clip);
}

/// <summary>A database of its own for one test, migrated like a real one (so the migrations are tested too), dropped afterwards.</summary>
public sealed class TestDatabase : IAsyncDisposable
{
    private static long _nextUser = 1000;

    private readonly string _name = "thixclip_t_" + Guid.NewGuid().ToString("N")[..12];

    private TestDatabase()
    {
    }

    public static string? Admin => Environment.GetEnvironmentVariable("THIXCLIP_TEST_DB");

    public string ConnectionString { get; private set; } = string.Empty;

    public ClipDb Db { get; private set; } = null!;

    /// <summary>An empty database, not migrated (<see cref="CreateAsync"/> migrates).</summary>
    public static async Task<TestDatabase> CreateEmptyAsync()
    {
        var test = new TestDatabase();
        await using (var admin = new NpgsqlConnection(Admin))
        {
            await admin.OpenAsync();
            await using var create = new NpgsqlCommand($"CREATE DATABASE \"{test._name}\"", admin);
            await create.ExecuteNonQueryAsync();
        }

        test.ConnectionString = new NpgsqlConnectionStringBuilder(Admin) { Database = test._name, Timeout = 30 }.ConnectionString;
        test.Db = test.NewContext();
        return test;
    }

    public static async Task<TestDatabase> CreateAsync()
    {
        var test = await CreateEmptyAsync();
        await test.MigrateAsync();
        return test;
    }

    public async Task MigrateAsync()
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await Db.Database.MigrateAsync();
                return;
            }
            catch (NpgsqlException) when (attempt < 3)
            {
                // a server that has just created the database may refuse the first connection for a moment
                NpgsqlConnection.ClearAllPools();
                await Task.Delay(1000);
            }
        }
    }

    /// <summary>A second context on the same database (another request, another device).</summary>
    public ClipDb NewContext() => ClipDatabase.Open(ConnectionString);

    /// <summary>A new account id, unique in the test run (the signals of the long poll are per account id and in memory).</summary>
    public static TestUser User(string name) => new(Interlocked.Increment(ref _nextUser), name);

    public async Task ExecuteAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    public async Task<List<string>> RowsAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync();
        var rows = new List<string>();
        while (await reader.ReadAsync())
        {
            rows.Add(string.Join(" | ", Enumerable.Range(0, reader.FieldCount).Select(i => reader.IsDBNull(i) ? "NULL" : Convert.ToString(reader.GetValue(i), System.Globalization.CultureInfo.InvariantCulture))));
        }

        return rows;
    }

    public async ValueTask DisposeAsync()
    {
        await Db.DisposeAsync();
        NpgsqlConnection.ClearAllPools();
        await using var admin = new NpgsqlConnection(Admin);
        await admin.OpenAsync();
        await using var drop = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{_name}\" WITH (FORCE)", admin);
        await drop.ExecuteNonQueryAsync();
    }
}

/// <summary>Clips and pictures for the tests.</summary>
public static class Samples
{
    public static ClipDto Text(string text, DateTimeOffset? at = null, Guid? syncId = null, bool deleted = false, bool favorite = false)
    {
        var when = at ?? DateTimeOffset.UtcNow.AddMinutes(-1);
        return new ClipDto
        {
            SyncId = syncId ?? Guid.NewGuid(),
            Kind = ClipContent.KindOfText(text),
            Text = text,
            ContentHash = ClipContent.HashText(text),
            CreatedAt = when,
            CopiedAt = when,
            UpdatedAt = when,
            IsDeleted = deleted,
            IsFavorite = favorite,
            Source = "Test-PC",
        };
    }

    public static ClipDto Image(byte[] png, DateTimeOffset? at = null, Guid? syncId = null, string? ocr = null)
    {
        var when = at ?? DateTimeOffset.UtcNow.AddMinutes(-1);
        return new ClipDto
        {
            SyncId = syncId ?? Guid.NewGuid(),
            Kind = ClipKind.Image,
            OcrText = ocr,
            ContentHash = ClipContent.HashBytes(png),
            CreatedAt = when,
            CopiedAt = when,
            UpdatedAt = when,
            Source = "Test-PC",
        };
    }

    /// <summary>A picture in a format: a gradient with a square, so that it is not empty.</summary>
    public static byte[] Picture(int width, int height, SKEncodedImageFormat format = SKEncodedImageFormat.Png)
    {
        using var bitmap = new SKBitmap(width, height);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(new SKColor(0x2F, 0x6F, 0xED));
            using var paint = new SKPaint { Color = SKColors.White };
            canvas.DrawRect(width / 4f, height / 4f, width / 2f, height / 2f, paint);
        }

        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(format, 90);
        return data.ToArray();
    }
}
