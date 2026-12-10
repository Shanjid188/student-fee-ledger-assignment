using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace FeeLedger.Infrastructure.Persistence;

/// <summary>Used only by `dotnet ef` tooling. Reads ConnectionStrings__Postgres from the environment; no credentials in source.</summary>
internal sealed class DesignTimeFactory : IDesignTimeDbContextFactory<FeeLedgerDbContext>
{
    public FeeLedgerDbContext CreateDbContext(string[] args)
    {
        var cs = Environment.GetEnvironmentVariable("ConnectionStrings__Postgres")
                 ?? "Host=localhost;Database=design_time_only;Username=design;Password=design"; // never connected to when generating migrations
        var o = new DbContextOptionsBuilder<FeeLedgerDbContext>().UseNpgsql(cs).UseSnakeCaseNamingConvention().Options;
        return new FeeLedgerDbContext(o);
    }
}
