using FeeLedger.Core.Abstractions;
using FeeLedger.Infrastructure.Caching;
using FeeLedger.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using StackExchange.Redis;

namespace FeeLedger.Infrastructure;

public static class DependencyInjection
{
    public const string PostgresKey = "ConnectionStrings:Postgres";   // env: ConnectionStrings__Postgres
    public const string RedisKey = "ConnectionStrings:Redis";         // env: ConnectionStrings__Redis

    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration config)
    {
        var pg = config[PostgresKey]
                 ?? throw new InvalidOperationException($"Missing configuration '{PostgresKey}' (env var ConnectionStrings__Postgres).");
        var redisConn = config[RedisKey]
                 ?? throw new InvalidOperationException($"Missing configuration '{RedisKey}' (env var ConnectionStrings__Redis).");

        // Keep each instance well below PostgreSQL's max_connections (default 100) so several instances, health checks
        // and admin tools can coexist. Explicit values in the connection string win.
        var csb = new Npgsql.NpgsqlConnectionStringBuilder(pg);
        if (!pg.Contains("Maximum Pool Size", StringComparison.OrdinalIgnoreCase) && !pg.Contains("MaxPoolSize", StringComparison.OrdinalIgnoreCase))
            csb.MaxPoolSize = 40;
        if (!pg.Contains("Idle Lifetime", StringComparison.OrdinalIgnoreCase) && !pg.Contains("ConnectionIdleLifetime", StringComparison.OrdinalIgnoreCase))
            csb.ConnectionIdleLifetime = 20;
        pg = csb.ConnectionString;

        services.AddSingleton<IClock, SystemClock>();

        services.AddDbContext<FeeLedgerDbContext>(o => o
            .UseNpgsql(pg, npg => npg.MigrationsAssembly(typeof(FeeLedgerDbContext).Assembly.FullName))
            .UseSnakeCaseNamingConvention());

        // abortConnect=false: the app must start (and stay correct) even when Redis is down.
        var redisOpts = ConfigurationOptions.Parse(redisConn);
        redisOpts.AbortOnConnectFail = false;
        redisOpts.ConnectTimeout = 2000;
        redisOpts.SyncTimeout = 1000;
        redisOpts.AsyncTimeout = 1000;
        services.AddSingleton<IConnectionMultiplexer>(_ => ConnectionMultiplexer.Connect(redisOpts));
        services.AddSingleton<ICacheStore, RedisCacheStore>();

        services.AddScoped<Services.CatalogService>();
        services.AddScoped<Services.StudentService>();
        services.AddScoped<Services.PaymentService>();
        services.AddScoped<Services.ReportService>();
        services.AddScoped<DatabaseMigrator>();
        return services;
    }
}
