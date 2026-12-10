using FeeLedger.Core.Contracts;
using FeeLedger.Core.Entities;
using FeeLedger.Core.Errors;
using FeeLedger.Core.Money;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace FeeLedger.Infrastructure.Services;

internal static class Db
{
    public static readonly TimeSpan CatalogTtl = TimeSpan.FromSeconds(60);
    public static readonly TimeSpan ReportTtl = TimeSpan.FromSeconds(15);

    public static bool IsPg(this Exception e, string sqlState, string? constraint = null)
    {
        for (; e is not null; e = e.InnerException!)
            if (e is PostgresException p && p.SqlState == sqlState && (constraint is null || p.ConstraintName == constraint)) return true;
        return false;
    }

    /// <summary>Bounds every lock wait inside the current transaction (DECISIONS: 5 s -> 503 BUSY_RETRY).</summary>
    public static Task SetLockTimeout(this DbContext db, CancellationToken ct) =>
        db.Database.ExecuteSqlRawAsync("SET LOCAL lock_timeout = '5s'", ct);

    public static string? Clean(string? s) => s?.Trim();

    /// <summary>Whole-taka integer from a JSON number; null if missing, fractional or out of range.</summary>
    public static long? ToWhole(decimal? v) => v is { } d && d == decimal.Truncate(d) && d >= long.MinValue / 2 && d <= long.MaxValue / 2 ? (long)d : null;

    public static string NormalizeMobile(string? raw, out bool ok)
    {
        var s = new string((raw ?? "").Where(c => !char.IsWhiteSpace(c) && c != '-').ToArray());
        if (s.StartsWith("+880")) s = "0" + s[4..];
        else if (s.StartsWith("880") && s.Length == 13) s = "0" + s[3..];
        ok = s.Length == 11 && s.All(char.IsAsciiDigit) && s.StartsWith("01") && s[2] >= '3';
        return s;
    }
}
