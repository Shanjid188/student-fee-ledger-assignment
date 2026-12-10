using System.Text.Json.Nodes;
using FeeLedger.Core.Abstractions;
using FeeLedger.Core.Time;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace FeeLedger.Integration.Tests;

[Collection("db")]
public class ReportTests(DbFixture fx)
{
    private Api A => new(fx.Factory.CreateClient());
    private static string Today => BusinessDay.DateOf(DateTimeOffset.UtcNow).ToString("yyyy-MM-dd");

    [Fact]
    public async Task Dhaka_day_boundaries_are_18_00_utc_and_inclusive_exclusive()
    {
        var (s, b) = await A.SimpleStudent(100000);
        // Dhaka 2026-01-15 = [2026-01-14T18:00:00Z, 2026-01-15T18:00:00Z)
        await A.Pay(s, b, 1, receivedAt: DateTimeOffset.Parse("2026-01-14T17:59:59Z"));   // Dhaka Jan 14 23:59:59
        await A.Pay(s, b, 2, receivedAt: DateTimeOffset.Parse("2026-01-14T18:00:00Z"));   // Dhaka Jan 15 00:00:00
        await A.Pay(s, b, 4, receivedAt: DateTimeOffset.Parse("2026-01-15T17:59:59Z"));   // Dhaka Jan 15 23:59:59
        await A.Pay(s, b, 8, receivedAt: DateTimeOffset.Parse("2026-01-15T18:00:00Z"));   // Dhaka Jan 16 00:00:00
        async Task<long> Gross(string d) => (await A.Get($"/branches/{b}/collections?date={d}")).B["summary"]!["grossCollected"]!.GetValue<long>();
        (await Gross("2026-01-14")).Should().Be(1);
        (await Gross("2026-01-15")).Should().Be(6);
        (await Gross("2026-01-16")).Should().Be(8);
        var r = await A.Get($"/branches/{b}/collections?date=2026-01-15");
        r.B["timeZone"]!.GetValue<string>().Should().Be("Asia/Dhaka");
        r.B["windowUtc"]!["from"]!.GetValue<DateTimeOffset>().Should().Be(DateTimeOffset.Parse("2026-01-14T18:00:00Z"));
        r.B["windowUtc"]!["to"]!.GetValue<DateTimeOffset>().Should().Be(DateTimeOffset.Parse("2026-01-15T18:00:00Z"));
    }

    [Fact]
    public async Task Report_groups_by_method_and_only_includes_the_requested_branch()
    {
        var (s, b) = await A.SimpleStudent(100000); var other = await A.NewBranch();
        var at = DateTimeOffset.Parse("2026-02-10T06:00:00Z");
        await A.Pay(s, b, 100, "CASH", at); await A.Pay(s, b, 50, "CASH", at); await A.Pay(s, b, 30, "BKASH", at);
        await A.Pay(s, other, 999, "CASH", at);
        var r = await A.Get($"/branches/{b}/collections?date=2026-02-10");
        r.B["summary"]!["paymentCount"]!.GetValue<int>().Should().Be(3);
        r.B["summary"]!["grossCollected"]!.GetValue<long>().Should().Be(180);
        r.B["summary"]!["byMethod"]!.AsArray().Select(m => (m!["method"]!.GetValue<string>(), m["amount"]!.GetValue<long>(), m["count"]!.GetValue<int>()))
            .Should().Equal(("BKASH", 30L, 1), ("CASH", 150L, 2));
    }

    [Fact]
    public async Task Later_reversal_does_not_change_the_original_days_report_but_shows_on_the_reversal_day_at_the_payments_branch()
    {
        var (s, b) = await A.SimpleStudent(100000); var other = await A.NewBranch();
        var past = DateTimeOffset.Parse("2026-01-15T05:00:00Z");
        var pay = await A.Pay(s, b, 500, "CASH", past);
        var before = (await A.Get($"/branches/{b}/collections?date=2026-01-15")).Body!.ToJsonString();

        (await A.Post($"/payments/{pay.Id}/reversal", new { reason = "Mistake" })).S.Should().Be(201);   // reversed "today"

        var after = (await A.Get($"/branches/{b}/collections?date=2026-01-15")).Body!.ToJsonString();
        after.Should().Be(before);                                                                         // history is stable

        var today = await A.Get($"/branches/{b}/collections?date={Today}");
        today.B["reversals"]!.AsArray().Should().ContainSingle();
        today.B["reversals"]![0]!["originalReceivedAt"]!.GetValue<DateTimeOffset>().Should().Be(past);
        today.B["summary"]!["reversedAmount"]!.GetValue<long>().Should().Be(500);
        today.B["summary"]!["grossCollected"]!.GetValue<long>().Should().Be(0);
        today.B["summary"]!["netCollection"]!.GetValue<long>().Should().Be(-500);
        (await A.Get($"/branches/{other}/collections?date={Today}")).B["reversals"]!.AsArray().Should().BeEmpty();
    }

    [Fact]
    public async Task Reversal_is_reported_against_the_original_payments_branch_not_the_students_branch()
    {
        var (s, admitBranch) = await A.SimpleStudent(1000); var receiving = await A.NewBranch();
        var pay = await A.Pay(s, receiving, 200);
        (await A.Post($"/payments/{pay.Id}/reversal", new { reason = "x" })).S.Should().Be(201);
        (await A.Get($"/branches/{receiving}/collections?date={Today}")).B["summary"]!["reversalCount"]!.GetValue<int>().Should().Be(1);
        (await A.Get($"/branches/{admitBranch}/collections?date={Today}")).B["summary"]!["reversalCount"]!.GetValue<int>().Should().Be(0);
    }

    [Fact]
    public async Task Same_day_payment_and_reversal_net_to_zero()
    {
        var (s, b) = await A.SimpleStudent(1000);
        var pay = await A.Pay(s, b, 300);
        await A.Post($"/payments/{pay.Id}/reversal", new { reason = "x" });
        var r = await A.Get($"/branches/{b}/collections?date={Today}");
        r.B["summary"]!["netCollection"]!.GetValue<long>().Should().Be(0);
        r.B["payments"]!.AsArray().Should().HaveCount(1);        // the payment itself is not hidden or marked
    }

    [Theory]
    [InlineData("")] [InlineData("2026-13-01")] [InlineData("2026-02-30")] [InlineData("10-12-2026")] [InlineData("2026-1-5")]
    public async Task Invalid_or_missing_date_is_400(string date)
    {
        var b = await A.NewBranch();
        var r = await A.Get(date == "" ? $"/branches/{b}/collections" : $"/branches/{b}/collections?date={date}");
        r.S.Should().Be(400); r.Code.Should().Be("INVALID_DATE");
    }

    [Fact]
    public async Task Unknown_branch_is_404_and_future_date_is_an_empty_report()
    {
        (await A.Get("/branches/99999999/collections?date=2026-01-01")).S.Should().Be(404);
        var b = await A.NewBranch();
        var r = await A.Get($"/branches/{b}/collections?date=2099-01-01");
        r.S.Should().Be(200); r.B["summary"]!["netCollection"]!.GetValue<long>().Should().Be(0);
    }

    [Fact]
    public async Task Branch_due_report_groups_admitted_students_per_program_with_reversals_excluded_from_paid()
    {
        var b = await A.NewBranch(); var (p, c) = await A.NewProgram(1000);
        var s1 = await A.NewStudent(b, p, c); var s2 = await A.NewStudent(b, p, c, 50);
        (await A.Pay(s1, b, 300)).S.Should().Be(201);
        var pay2 = await A.Pay(s2, b, 200); await A.Post($"/payments/{pay2.Id}/reversal", new { reason = "x" });
        var r = await A.Get($"/branches/{b}/due-report");
        r.S.Should().Be(200);
        var row = r.B["programs"]!.AsArray().Single()!;
        row["studentCount"]!.GetValue<long>().Should().Be(2);
        row["totalPayable"]!.GetValue<long>().Should().Be(1500);
        row["totalPaid"]!.GetValue<long>().Should().Be(300);
        row["totalDue"]!.GetValue<long>().Should().Be(1200);
        r.B["grandTotal"]!["totalDue"]!.GetValue<long>().Should().Be(1200);
    }
}

/// <summary>Redis is only a cache: with a working cache, reports must still be fresh right after a money change.</summary>
[Collection("db")]
public class CacheInvalidationTests(DbFixture fx)
{
    private sealed class MemoryCache : ICacheStore
    {
        public readonly Dictionary<string, object> Store = new();
        public Task<T?> GetAsync<T>(string key, CancellationToken ct = default) where T : class { lock (Store) return Task.FromResult(Store.TryGetValue(key, out var v) ? (T?)v : null); }
        public Task SetAsync<T>(string key, T value, TimeSpan ttl, CancellationToken ct = default) where T : class { lock (Store) Store[key] = value; return Task.CompletedTask; }
        public Task RemoveAsync(IEnumerable<string> keys, CancellationToken ct = default) { lock (Store) foreach (var k in keys) Store.Remove(k); return Task.CompletedTask; }
        public Task<bool> PingAsync(CancellationToken ct = default) => Task.FromResult(true);
    }

    [Fact]
    public async Task Payment_and_reversal_invalidate_cached_reports_and_catalog_changes_invalidate_lists()
    {
        var cache = new MemoryCache();
        using var f = fx.Factory.WithWebHostBuilder(b => b.ConfigureServices(s => { s.RemoveAll<ICacheStore>(); s.AddSingleton<ICacheStore>(cache); }));
        var a = new Api(f.CreateClient());
        var (st, br) = await a.SimpleStudent(1000);
        var today = BusinessDay.DateOf(DateTimeOffset.UtcNow).ToString("yyyy-MM-dd");

        (await a.Get($"/branches/{br}/collections?date={today}")).B["summary"]!["grossCollected"]!.GetValue<long>().Should().Be(0);
        cache.Store.Should().ContainKey(FeeLedger.Core.Abstractions.CacheKeys.Collection(br, BusinessDay.DateOf(DateTimeOffset.UtcNow)));   // it really was cached
        var pay = await a.Pay(st, br, 400);
        (await a.Get($"/branches/{br}/collections?date={today}")).B["summary"]!["grossCollected"]!.GetValue<long>().Should().Be(400);
        (await a.Get($"/branches/{br}/due-report")).B["grandTotal"]!["totalPaid"]!.GetValue<long>().Should().Be(400);
        await a.Post($"/payments/{pay.Id}/reversal", new { reason = "x" });
        (await a.Get($"/branches/{br}/collections?date={today}")).B["summary"]!["netCollection"]!.GetValue<long>().Should().Be(0);
        (await a.Get($"/branches/{br}/due-report")).B["grandTotal"]!["totalPaid"]!.GetValue<long>().Should().Be(0);

        // catalog lists
        await a.Get("/branches"); var nb = await a.NewBranch();
        (await a.Get("/branches")).B.AsArray().Should().Contain(x => x!["id"]!.GetValue<long>() == nb);
        var (pid, cids) = await a.NewProgram(100);
        await a.Get("/programs"); await a.Patch($"/courses/{cids[0]}", new { fee = 777 });
        (await a.Get("/programs")).B.AsArray().Single(x => x!["id"]!.GetValue<long>() == pid)!["courses"]![0]!["fee"]!.GetValue<long>().Should().Be(777);
    }
}
