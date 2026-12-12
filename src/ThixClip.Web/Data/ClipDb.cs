using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace ThixClip.Web.Data;

/// <summary>
/// ThixClip's own database context (PostgreSQL): its tables in the schema <see cref="ClipModel.Schema"/> with their own migration history
/// (<c>clip."__EFMigrationsHistory"</c>), on the connection the host gives (<see cref="ClipDatabase.Use"/>). Tables are PascalCase and singular, the
/// key is always <c>Id</c> (BIGINT), every record has CreateDate, CreateUserId, UpdateDate and UpdateUserId (filled in
/// <see cref="SaveChangesAsync(bool, CancellationToken)"/> with <see cref="ActingUserId"/>), and a record with an <c>UpdateState</c> is deleted softly
/// (0 = deleted, 1 = created, 2 = updated). Only the business layer uses it.
/// </summary>
public sealed class ClipDb(DbContextOptions<ClipDb> options) : DbContext(options)
{
    public DbSet<ClipEntry> Clips => Set<ClipEntry>();

    public DbSet<ClipImage> ClipImages => Set<ClipImage>();

    public DbSet<ClipAccount> ClipAccounts => Set<ClipAccount>();

    /// <summary>Who changes something (the account of the request: the pages and the API set it); null outside a request (the housekeeping).</summary>
    public long? ActingUserId { get; set; }

    protected override void OnModelCreating(ModelBuilder modelBuilder) => ClipModel.Configure(modelBuilder);

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        Stamp();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        Stamp();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    /// <summary>Fills the audit columns, and turns the delete of a soft record into UpdateState 0.</summary>
    private void Stamp()
    {
        var now = DateTime.UtcNow;
        var actor = ActingUserId;
        foreach (var entry in ChangeTracker.Entries<Entity>().ToList())
        {
            var entity = entry.Entity;
            if (entry.State == EntityState.Deleted && entity is SoftEntity soft)
            {
                entry.State = EntityState.Modified;
                soft.UpdateState = SoftEntity.Deleted;
            }

            switch (entry.State)
            {
                case EntityState.Added:
                    if (entity.CreateDate == default)
                    {
                        entity.CreateDate = now;
                    }

                    entity.CreateUserId ??= actor;
                    entity.UpdateDate = now;
                    entity.UpdateUserId = actor ?? entity.CreateUserId;
                    break;
                case EntityState.Modified:
                    entity.UpdateDate = now;
                    entity.UpdateUserId = actor ?? entity.UpdateUserId;
                    if (entity is SoftEntity { UpdateState: not SoftEntity.Deleted } updated)
                    {
                        updated.UpdateState = SoftEntity.Updated;
                    }

                    break;
            }
        }
    }
}

/// <summary>How a host opens ThixClip's database: PostgreSQL on the host's connection, the migrations of this library, the history in the schema "clip".</summary>
public static class ClipDatabase
{
    /// <summary>The table of ThixClip's migration history (in <see cref="ClipModel.Schema"/>).</summary>
    public const string HistoryTable = "__EFMigrationsHistory";

    public static DbContextOptionsBuilder Use(DbContextOptionsBuilder options, string connection)
        => options.UseNpgsql(connection, npgsql => npgsql
            .MigrationsAssembly(typeof(ClipDb).Assembly.GetName().Name)
            .MigrationsHistoryTable(HistoryTable, ClipModel.Schema));

    /// <summary>A context on a connection (tests, tools); a host registers <see cref="ClipDb"/> with <c>ClipWeb.AddClipWeb</c>.</summary>
    public static ClipDb Open(string connection)
        => new((DbContextOptions<ClipDb>)Use(new DbContextOptionsBuilder<ClipDb>(), connection).Options);
}

/// <summary>For <c>dotnet ef migrations add</c> only: the model needs no server (the connection is never opened).</summary>
internal sealed class ClipDbDesignFactory : IDesignTimeDbContextFactory<ClipDb>
{
    public ClipDb CreateDbContext(string[] args) => ClipDatabase.Open("Host=localhost;Database=thixclip_design");
}
