using FeeLedger.Core.Abstractions;
using FeeLedger.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace FeeLedger.Api.Health;

public static class HealthEndpoints
{
    public static void MapHealth(this IEndpointRouteBuilder app)
    {
        // liveness: the process is up
        app.MapGet("/health", () => Results.Ok(new { status = "ok" }))
           .WithTags("Health").WithSummary("Liveness probe");

        // readiness: PostgreSQL is mandatory (503 if down); Redis is a cache, so its outage only degrades.
        app.MapGet("/health/ready", async (FeeLedgerDbContext db, ICacheStore cache, CancellationToken ct) =>
        {
            bool pg;
            try { pg = await db.Database.CanConnectAsync(ct); } catch { pg = false; }
            var redis = await cache.PingAsync(ct);
            var body = new
            {
                status = !pg ? "unhealthy" : redis ? "ok" : "degraded",
                postgres = pg ? "up" : "down",
                redis = redis ? "up" : "down (cache disabled, service remains correct)"
            };
            return pg ? Results.Ok(body) : Results.Json(body, statusCode: StatusCodes.Status503ServiceUnavailable);
        }).WithTags("Health").WithSummary("Readiness probe");
    }
}
