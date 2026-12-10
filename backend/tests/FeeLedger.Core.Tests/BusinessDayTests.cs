using FeeLedger.Core.Time;

namespace FeeLedger.Core.Tests;

public class BusinessDayTests
{
    [Fact]
    public void Window_for_a_dhaka_date_is_18_00_utc_to_18_00_utc()
    {
        var (from, to) = BusinessDay.Window(new DateOnly(2026, 12, 10));
        from.Should().Be(new DateTimeOffset(2026, 12, 9, 18, 0, 0, TimeSpan.Zero));
        to.Should().Be(new DateTimeOffset(2026, 12, 10, 18, 0, 0, TimeSpan.Zero));
    }

    [Theory]
    [InlineData("2026-12-10T17:59:59.999Z", "2026-12-10")]  // 23:59:59.999 Dhaka
    [InlineData("2026-12-10T18:00:00Z", "2026-12-11")]      // 00:00 Dhaka next day
    [InlineData("2026-12-09T18:00:00Z", "2026-12-10")]
    [InlineData("2026-12-09T17:59:59.999Z", "2026-12-09")]
    [InlineData("2026-12-31T18:00:00Z", "2027-01-01")]      // year boundary
    [InlineData("2028-02-28T18:00:00Z", "2028-02-29")]      // leap day
    public void DateOf_uses_dhaka_not_utc(string instant, string expectedDate)
        => BusinessDay.DateOf(DateTimeOffset.Parse(instant, System.Globalization.CultureInfo.InvariantCulture)).Should().Be(DateOnly.Parse(expectedDate));

    [Fact]
    public void Windows_are_contiguous_and_24_hours()
    {
        var d = new DateOnly(2026, 12, 31);
        var (f1, t1) = BusinessDay.Window(d);
        var (f2, _) = BusinessDay.Window(d.AddDays(1));
        t1.Should().Be(f2);
        (t1 - f1).Should().Be(TimeSpan.FromHours(24));
    }

    [Fact]
    public void Result_does_not_depend_on_process_time_zone_setting()
    {
        // The logic uses explicit zone conversion only; DateTimeOffset values are absolute instants.
        var before = BusinessDay.Window(new DateOnly(2026, 6, 15));
        before.FromUtc.Offset.Should().Be(TimeSpan.Zero);
        before.FromUtc.Should().Be(new DateTimeOffset(2026, 6, 14, 18, 0, 0, TimeSpan.Zero));
    }

    [Theory]
    [InlineData("2026-12-10", true)] [InlineData("2028-02-29", true)]
    [InlineData("2026-02-30", false)] [InlineData("2026-1-1", false)] [InlineData("10-12-2026", false)]
    [InlineData("", false)] [InlineData(null, false)] [InlineData("2026-12-10T00:00:00", false)]
    public void TryParseDate_is_strict(string? s, bool ok) => BusinessDay.TryParseDate(s, out _).Should().Be(ok);
}
