using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace FeeLedger.Infrastructure.Persistence;

/// <summary>Applies migrations under a PostgreSQL advisory lock so several instances starting together don't race.</summary>
public sealed class DatabaseMigrator(FeeLedgerDbContext db, ILogger<DatabaseMigrator> log)
{
    private const long LockKey = 7_272_700_001;

    public async Task MigrateAsync(CancellationToken ct = default)
    {
        var conn = db.Database.GetDbConnection();
        await conn.OpenAsync(ct);
        try
        {
            await db.Database.ExecuteSqlRawAsync($"SELECT pg_advisory_lock({LockKey})", ct);
            try
            {
                var pending = (await db.Database.GetPendingMigrationsAsync(ct)).ToList();
                log.LogInformation("Applying {Count} pending migration(s)", pending.Count);
                await db.Database.MigrateAsync(ct);
            }
            finally { await db.Database.ExecuteSqlRawAsync($"SELECT pg_advisory_unlock({LockKey})", ct); }
        }
        finally { await conn.CloseAsync(); }
    }
}
