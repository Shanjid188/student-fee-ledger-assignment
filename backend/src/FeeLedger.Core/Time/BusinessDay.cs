using System.Globalization;

namespace FeeLedger.Core.Time;

/// <summary>
/// Business-date logic for Bangladesh (Asia/Dhaka, UTC+6). Timestamps are stored/transported in UTC;
/// a business date maps to a half-open UTC window [from, to). Independent of the server's own time zone.
/// </summary>
public static class BusinessDay
{
    public const string TimeZoneId = "Asia/Dhaka";
    private static readonly TimeZoneInfo Zone = Resolve();

    private static TimeZoneInfo Resolve()
    {
        foreach (var id in new[] { TimeZoneId, "Bangladesh Standard Time" })
        {
            try { return TimeZoneInfo.FindSystemTimeZoneById(id); } catch (TimeZoneNotFoundException) { } catch (InvalidTimeZoneException) { }
        }
        // tzdata missing (minimal container): Bangladesh has been a fixed UTC+6 (no DST) since 2009.
        return TimeZoneInfo.CreateCustomTimeZone(TimeZoneId, TimeSpan.FromHours(6), "Asia/Dhaka (fixed +06:00)", "BST");
    }

    public static (DateTimeOffset FromUtc, DateTimeOffset ToUtc) Window(DateOnly date) => (StartOfDayUtc(date), StartOfDayUtc(date.AddDays(1)));

    private static DateTimeOffset StartOfDayUtc(DateOnly date)
    {
        var local = date.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        var offset = Zone.GetUtcOffset(local);
        return new DateTimeOffset(local, offset).ToUniversalTime();
    }

    /// <summary>The Dhaka business date an instant falls on.</summary>
    public static DateOnly DateOf(DateTimeOffset instant) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(instant, Zone).DateTime);

    /// <summary>Strict yyyy-MM-dd (real calendar date only).</summary>
    public static bool TryParseDate(string? s, out DateOnly date)
    {
        date = default;
        return s is { Length: 10 } &&
               DateOnly.TryParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date);
    }
}
